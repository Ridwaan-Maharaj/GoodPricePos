using System.Data;
using System.Net.Sockets;
using System.Text.Json;
using GoodPricePos.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GoodPricePos.Api.Sync;

public sealed class CloudSyncWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _config;
    private readonly CloudSyncOptions _options;
    private readonly SyncStatusService _status;
    private readonly ILogger<CloudSyncWorker> _logger;

    public CloudSyncWorker(
        IServiceScopeFactory scopeFactory,
        IConfiguration config,
        IOptions<CloudSyncOptions> options,
        SyncStatusService status,
        ILogger<CloudSyncWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _config = config;
        _options = options.Value;
        _status = status;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("CloudSyncWorker is disabled.");
            return;
        }

        var delay = TimeSpan.FromSeconds(Math.Clamp(_options.PollIntervalSeconds, 3, 300));
        var step = TimeSpan.FromMilliseconds(500);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Cloud sync cycle encountered an error.");
            }

            var elapsed = TimeSpan.Zero;
            while (!stoppingToken.IsCancellationRequested && elapsed < delay)
            {
                if (_status.ConsumeSyncRequested())
                    break;

                await Task.Delay(step, stoppingToken);
                elapsed += step;
            }
        }
    }

    private async Task<bool> HasInternetConnectionAsync(CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(Math.Clamp(_options.ProbeTimeoutMs, 500, 10000));

            await client.ConnectAsync(_options.ProbeHost, _options.ProbePort, timeoutCts.Token);
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }

    private async Task ProcessBatchAsync(CancellationToken ct)
    {
        var cloudConnString = _config.GetConnectionString("CloudConnection");
        if (string.IsNullOrWhiteSpace(cloudConnString))
            return;

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var pendingCount = await db.SyncOutbox.CountAsync(x => x.SyncedUtc == null && x.RetryCount < 25, ct);
        var online = await HasInternetConnectionAsync(ct);

        if (!online)
        {
            _status.UpdateState(
                isOnline: false,
                pendingCount: pendingCount,
                lastError: $"Probe failed ({_options.ProbeHost}:{_options.ProbePort})");
            return;
        }

        if (pendingCount == 0)
        {
            _status.UpdateState(isOnline: true, pendingCount: 0, lastError: null);
            return;
        }

        var pending = await db.SyncOutbox
            .Where(x => x.SyncedUtc == null && x.RetryCount < 25)
            .OrderBy(x => x.Id)
            .Take(Math.Clamp(_options.BatchSize, 1, 200))
            .ToListAsync(ct);

        await using var cloudConn = new SqlConnection(cloudConnString);
        await cloudConn.OpenAsync(ct);

        var syncedAny = false;
        string? lastErr = null;

        foreach (var item in pending)
        {
            try
            {
                if (item.EntityType == "StockItem")
                {
                    await UpsertStockItemAsync(cloudConn, item.PayloadJson, ct);
                }
                else if (item.EntityType == "Sale")
                {
                    await UpsertSaleAsync(cloudConn, item.PayloadJson, ct);
                }

                item.SyncedUtc = DateTime.UtcNow;
                item.LastError = null;
                syncedAny = true;
            }
            catch (Exception ex)
            {
                item.RetryCount += 1;
                item.LastError = ex.Message.Length > 900 ? ex.Message[..900] : ex.Message;
                lastErr = item.LastError;
                _logger.LogError(ex, "Failed to sync {EntityType} #{EntityId} (attempt {RetryCount}).",
                    item.EntityType, item.EntityId, item.RetryCount);
            }
        }

        await db.SaveChangesAsync(ct);

        var remaining = await db.SyncOutbox.CountAsync(x => x.SyncedUtc == null && x.RetryCount < 25, ct);
        _status.UpdateState(
            isOnline: true,
            pendingCount: remaining,
            lastSyncedUtc: syncedAny ? DateTime.UtcNow : null,
            lastError: lastErr);
    }

    private static async Task UpsertStockItemAsync(SqlConnection conn, string json, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        const string sql = """
            MERGE pos.StockItems AS target
            USING (SELECT @Id AS Id) AS src
            ON target.Id = src.Id
            WHEN MATCHED THEN
                UPDATE SET
                    Barcode = @Barcode,
                    InternalSku = @InternalSku,
                    Name = @Name,
                    Category = @Category,
                    SellPrice = @SellPrice,
                    QuantityOnHand = @QuantityOnHand,
                    LastMovementUtc = @LastMovementUtc
            WHEN NOT MATCHED THEN
                INSERT (Id, Barcode, InternalSku, Name, Category, SellPrice, QuantityOnHand, LastMovementUtc)
                VALUES (@Id, @Barcode, @InternalSku, @Name, @Category, @SellPrice, @QuantityOnHand, @LastMovementUtc);
            """;

        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.Add("@Id", SqlDbType.Int).Value = root.GetProperty("Id").GetInt32();
        cmd.Parameters.Add("@Barcode", SqlDbType.NVarChar, 100).Value =
            root.TryGetProperty("Barcode", out var b) && b.ValueKind != JsonValueKind.Null ? b.GetString()! : DBNull.Value;
        cmd.Parameters.Add("@InternalSku", SqlDbType.NVarChar, 100).Value = root.GetProperty("InternalSku").GetString() ?? "";
        cmd.Parameters.Add("@Name", SqlDbType.NVarChar, 250).Value = root.GetProperty("Name").GetString() ?? "";
        cmd.Parameters.Add("@Category", SqlDbType.NVarChar, 100).Value =
            root.TryGetProperty("Category", out var c) && c.ValueKind != JsonValueKind.Null ? c.GetString()! : DBNull.Value;
        cmd.Parameters.Add("@SellPrice", SqlDbType.Decimal).Value =
            root.TryGetProperty("SellPrice", out var p) && p.ValueKind != JsonValueKind.Null ? p.GetDecimal() : DBNull.Value;
        cmd.Parameters.Add("@QuantityOnHand", SqlDbType.Int).Value = root.GetProperty("QuantityOnHand").GetInt32();
        cmd.Parameters.Add("@LastMovementUtc", SqlDbType.DateTime2).Value = root.GetProperty("LastMovementUtc").GetDateTime();

        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task UpsertSaleAsync(SqlConnection conn, string json, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);

        const string saleSql = @"
            MERGE pos.Sales AS target
            USING (SELECT @Id AS Id) AS src
            ON target.Id = src.Id
            WHEN MATCHED THEN
                UPDATE SET OccurredUtc = @OccurredUtc, Total = @Total
            WHEN NOT MATCHED THEN
                INSERT (Id, OccurredUtc, Total)
                VALUES (@Id, @OccurredUtc, @Total);
            ";

        var saleId = root.GetProperty("Id").GetInt32();

        await using (var cmd = new SqlCommand(saleSql, conn, tx))
        {
            cmd.Parameters.Add("@Id", SqlDbType.Int).Value = saleId;
            cmd.Parameters.Add("@OccurredUtc", SqlDbType.DateTime2).Value = root.GetProperty("OccurredUtc").GetDateTime();
            cmd.Parameters.Add("@Total", SqlDbType.Decimal).Value = root.GetProperty("Total").GetDecimal();
            await cmd.ExecuteNonQueryAsync(ct);
        }

        const string deleteLinesSql = "DELETE FROM pos.SaleLines WHERE SaleId = @SaleId";
        await using (var delCmd = new SqlCommand(deleteLinesSql, conn, tx))
        {
            delCmd.Parameters.Add("@SaleId", SqlDbType.Int).Value = saleId;
            await delCmd.ExecuteNonQueryAsync(ct);
        }

        if (root.TryGetProperty("Lines", out var lines) && lines.ValueKind == JsonValueKind.Array)
        {
            const string insertLineSql = """
                INSERT INTO pos.SaleLines (Id, SaleId, StockItemId, Name, Quantity, UnitPrice, LineTotal)
                VALUES (@Id, @SaleId, @StockItemId, @Name, @Quantity, @UnitPrice, @LineTotal);
                """;

            foreach (var line in lines.EnumerateArray())
            {
                await using var lineCmd = new SqlCommand(insertLineSql, conn, tx);
                lineCmd.Parameters.Add("@Id", SqlDbType.Int).Value = line.GetProperty("Id").GetInt32();
                lineCmd.Parameters.Add("@SaleId", SqlDbType.Int).Value = saleId;
                lineCmd.Parameters.Add("@StockItemId", SqlDbType.Int).Value = line.GetProperty("StockItemId").GetInt32();
                lineCmd.Parameters.Add("@Name", SqlDbType.NVarChar, 250).Value = line.GetProperty("Name").GetString() ?? "";
                lineCmd.Parameters.Add("@Quantity", SqlDbType.Int).Value = line.GetProperty("Quantity").GetInt32();
                lineCmd.Parameters.Add("@UnitPrice", SqlDbType.Decimal).Value = line.GetProperty("UnitPrice").GetDecimal();
                lineCmd.Parameters.Add("@LineTotal", SqlDbType.Decimal).Value = line.GetProperty("LineTotal").GetDecimal();
                await lineCmd.ExecuteNonQueryAsync(ct);
            }
        }

        await tx.CommitAsync(ct);
    }
}