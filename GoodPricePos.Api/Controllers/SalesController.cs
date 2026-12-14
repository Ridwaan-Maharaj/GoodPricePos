using GoodPricePos.Api.Data;
using GoodPricePos.Api.Domain;
using GoodPricePos.Api.Printing;
using GoodPricePos.Api.Sync;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GoodPricePos.Api.Controllers;

[ApiController]
[Route("api/sales")]
public sealed class SalesController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IReceiptPrinter _printer;
    private readonly ILogger<SalesController> _logger;

    public SalesController(
        AppDbContext db,
        IReceiptPrinter printer,
        ILogger<SalesController> logger)
    {
        _db = db;
        _printer = printer;
        _logger = logger;
    }

    public sealed record CreateSaleLineRequest(
        string? BarcodeOrSku,
        int? StockItemId,
        int Quantity);

    public sealed record CreateSaleRequest(
        List<CreateSaleLineRequest> Lines,
        bool PrintReceipt = true);

    public sealed record SaleLineResponse(
        int Id,
        int StockItemId,
        string Name,
        int Quantity,
        decimal UnitPrice,
        decimal LineTotal);

    public sealed record SaleResponse(
        bool Ok,
        int? SaleId,
        int Id,
        DateTime OccurredUtc,
        decimal Total,
        bool ReceiptPrinted,
        string? PrintWarning,
        string? Error,
        List<SaleLineResponse> Lines);

    public sealed record SoldReportItemDto(
        int? StockItemId,
        string Name,
        int QuantitySold,
        decimal Revenue);

    public sealed record SalesReportReceiptDto(
        int Id,
        DateTime OccurredLocal,
        int ItemCount,
        decimal Total);

    public sealed record SoldReportResponse(
        DateOnly From,
        DateOnly To,
        int SalesCount,
        int UnitsSold,
        decimal TotalRevenue,
        List<SoldReportItemDto> Items,
        List<SalesReportReceiptDto> Receipts);

    [HttpGet]
    public async Task<ActionResult<List<SaleResponse>>> GetRecent(
        [FromQuery] int take = 25,
        CancellationToken ct = default)
    {
        var sales = await _db.Sales
            .AsNoTracking()
            .Include(s => s.Lines)
            .OrderByDescending(s => s.Id)
            .Take(Math.Clamp(take, 1, 200))
            .ToListAsync(ct);

        return Ok(sales.Select(s => new SaleResponse(
            true,
            s.Id,
            s.Id,
            s.OccurredUtc,
            s.Total,
            true,
            null,
            null,
            s.Lines.Select(l => new SaleLineResponse(
                l.Id,
                l.StockItemId,
                l.Name,
                l.Quantity,
                l.UnitPrice,
                l.LineTotal)).ToList())).ToList());
    }

    [HttpGet("report")]
    public async Task<ActionResult<SoldReportResponse>> GetReport(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string? q = null,
        CancellationToken ct = default)
    {
        var endDate = to ?? DateOnly.FromDateTime(DateTime.Now);
        var startDate = from ?? endDate.AddDays(-30);

        var startUtc = startDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
        var endExclusiveUtc = endDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();

        var salesInRange = await _db.Sales
            .AsNoTracking()
            .Include(s => s.Lines)
            .Where(s => s.OccurredUtc >= startUtc && s.OccurredUtc < endExclusiveUtc)
            .OrderByDescending(s => s.Id)
            .ToListAsync(ct);

        var filterTerm = string.IsNullOrWhiteSpace(q) ? null : q.Trim();

        var matchingLines = salesInRange
            .SelectMany(s => s.Lines, (sale, line) => new { sale, line })
            .Where(x => filterTerm is null ||
                        (!string.IsNullOrWhiteSpace(x.line.Name) &&
                         x.line.Name.Contains(filterTerm, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var items = matchingLines
            .GroupBy(x => new { x.line.StockItemId, Name = x.line.Name.Trim() })
            .Select(g => new SoldReportItemDto(
                g.Key.StockItemId,
                g.Key.Name,
                g.Sum(x => x.line.Quantity),
                g.Sum(x => x.line.LineTotal != 0m ? x.line.LineTotal : x.line.UnitPrice * x.line.Quantity)))
            .OrderByDescending(x => x.QuantitySold)
            .ThenBy(x => x.Name)
            .ToList();

        var receipts = salesInRange
            .Where(s => filterTerm is null ||
                       s.Lines.Any(l => !string.IsNullOrWhiteSpace(l.Name) &&
                                        l.Name.Contains(filterTerm, StringComparison.OrdinalIgnoreCase)))
            .Select(s =>
            {
                var filteredSaleLines = filterTerm is null
                    ? s.Lines
                    : s.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Name) &&
                                         l.Name.Contains(filterTerm, StringComparison.OrdinalIgnoreCase)).ToList();

                var receiptTotal = filterTerm is null
                    ? (s.Total != 0m ? s.Total : filteredSaleLines.Sum(l => l.LineTotal != 0m ? l.LineTotal : l.UnitPrice * l.Quantity))
                    : filteredSaleLines.Sum(l => l.LineTotal != 0m ? l.LineTotal : l.UnitPrice * l.Quantity);

                return new SalesReportReceiptDto(
                    s.Id,
                    DateTime.SpecifyKind(s.OccurredUtc, DateTimeKind.Utc).ToLocalTime(),
                    filteredSaleLines.Sum(l => l.Quantity),
                    receiptTotal);
            })
            .ToList();

        var unitsSold = items.Sum(i => i.QuantitySold);
        var totalRevenue = receipts.Sum(r => r.Total);

        return Ok(new SoldReportResponse(
            startDate,
            endDate,
            receipts.Count,
            unitsSold,
            totalRevenue,
            items,
            receipts));
    }

    [HttpPost]
    public async Task<ActionResult<SaleResponse>> Create(
        [FromBody] CreateSaleRequest request,
        CancellationToken ct = default)
    {
        if (request.Lines is null || request.Lines.Count == 0)
            return BadRequest(Fail("At least one sale line is required."));

        if (request.Lines.Any(l => l.Quantity <= 0))
            return BadRequest(Fail("Line quantity must be greater than zero."));

        var allStock = await _db.StockItems.ToListAsync(ct);

        var resolvedLines = new List<(StockItem Stock, int Quantity)>(request.Lines.Count);
        var missingCodes = new List<string>();

        foreach (var reqLine in request.Lines)
        {
            StockItem? match = null;

            if (!string.IsNullOrWhiteSpace(reqLine.BarcodeOrSku))
            {
                var code = reqLine.BarcodeOrSku.Trim();
                match = allStock.FirstOrDefault(s =>
                    (!string.IsNullOrWhiteSpace(s.Barcode) && string.Equals(s.Barcode, code, StringComparison.OrdinalIgnoreCase)) ||
                    string.Equals(s.InternalSku, code, StringComparison.OrdinalIgnoreCase));

                if (match is null && int.TryParse(code, out var parsedId))
                {
                    match = allStock.FirstOrDefault(s => s.Id == parsedId);
                }

                if (match is null)
                {
                    missingCodes.Add(code);
                    continue;
                }
            }
            else if (reqLine.StockItemId.HasValue)
            {
                match = allStock.FirstOrDefault(s => s.Id == reqLine.StockItemId.Value);
                if (match is null)
                {
                    missingCodes.Add($"#{reqLine.StockItemId.Value}");
                    continue;
                }
            }
            else
            {
                return BadRequest(Fail("Each sale line requires a barcode/SKU or stock item ID."));
            }

            resolvedLines.Add((match, reqLine.Quantity));
        }

        if (missingCodes.Count > 0)
            return BadRequest(Fail($"One or more selected stock items were not found: {string.Join(", ", missingCodes)}"));

        var groupedQty = resolvedLines
            .GroupBy(x => x.Stock.Id)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

        var stockItems = resolvedLines
            .Select(x => x.Stock)
            .DistinctBy(s => s.Id)
            .ToDictionary(s => s.Id);

        foreach (var (stockItemId, qtyNeeded) in groupedQty)
        {
            if (stockItems[stockItemId].QuantityOnHand < qtyNeeded)
            {
                return BadRequest(Fail($"Insufficient stock for '{stockItems[stockItemId].Name}' (available: {stockItems[stockItemId].QuantityOnHand})."));
            }
        }

        var now = DateTime.UtcNow;
        var sale = new Sale
        {
            OccurredUtc = now,
            Lines = new List<SaleLine>()
        };

        foreach (var (stock, qty) in resolvedLines)
        {
            var unitPrice = stock.SellPrice ?? 0m;

            stock.QuantityOnHand -= qty;
            stock.LastMovementUtc = now;

            sale.Lines.Add(new SaleLine
            {
                StockItemId = stock.Id,
                Name = stock.Name,
                Quantity = qty,
                UnitPrice = unitPrice
            });
        }

        sale.Total = sale.Lines.Sum(l => l.UnitPrice * l.Quantity);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        _db.Sales.Add(sale);
        await _db.SaveChangesAsync(ct);

        foreach (var stock in stockItems.Values)
        {
            _db.EnqueueUpsert("StockItem", stock.Id.ToString(), new
            {
                stock.Id,
                stock.Barcode,
                stock.InternalSku,
                stock.Name,
                stock.Category,
                stock.SellPrice,
                stock.QuantityOnHand,
                stock.LastMovementUtc
            });
        }

        _db.EnqueueUpsert("Sale", sale.Id.ToString(), new
        {
            sale.Id,
            sale.OccurredUtc,
            sale.Total,
            Lines = sale.Lines.Select(l => new
            {
                l.Id,
                l.SaleId,
                l.StockItemId,
                l.Name,
                l.Quantity,
                l.UnitPrice,
                l.LineTotal
            }).ToList()
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var receiptPrinted = false;
        string? printWarning = null;

        if (request.PrintReceipt)
        {
            try
            {
                await _printer.PrintSaleAsync(sale, ct);
                receiptPrinted = true;
            }
            catch (Exception ex)
            {
                printWarning = $"Sale saved (#{sale.Id}), but receipt printing failed: {ex.Message}";
                _logger.LogWarning(ex, "Receipt print failed for Sale #{SaleId}.", sale.Id);
            }
        }

        var response = new SaleResponse(
            true,
            sale.Id,
            sale.Id,
            sale.OccurredUtc,
            sale.Total,
            receiptPrinted,
            printWarning,
            null,
            sale.Lines.Select(l => new SaleLineResponse(
                l.Id,
                l.StockItemId,
                l.Name,
                l.Quantity,
                l.UnitPrice,
                l.LineTotal)).ToList());

        return CreatedAtAction(nameof(GetRecent), new { id = sale.Id }, response);
    }

    private static SaleResponse Fail(string error) => new(
        false,
        null,
        0,
        DateTime.UtcNow,
        0m,
        false,
        null,
        error,
        new List<SaleLineResponse>());
}