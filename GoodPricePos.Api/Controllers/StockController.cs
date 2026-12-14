using GoodPricePos.Api.Data;
using GoodPricePos.Api.Domain;
using GoodPricePos.Api.Sync;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GoodPricePos.Api.Controllers;

[ApiController]
[Route("api/stock")]
public sealed class StockController : ControllerBase
{
    private readonly AppDbContext _db;

    public StockController(AppDbContext db)
    {
        _db = db;
    }

    public sealed record StockItemDto(
        int Id,
        string? Barcode,
        string InternalSku,
        string Name,
        string? Category,
        decimal? SellPrice,
        int QuantityOnHand,
        int Sold,
        DateTime LastMovementUtc);

    public sealed record UpdateSellPriceRequest(decimal? SellPrice);

    public sealed record ReceiveStockRequest(
        string? Barcode,
        string? InternalSku,
        string Name,
        string? Category,
        decimal? SellPrice,
        int QuantityAdded);

    [HttpGet]
    public async Task<ActionResult<List<StockItemDto>>> GetAll(CancellationToken ct = default)
    {
        var soldByStockId = await GetSoldQuantitiesByStockIdAsync(ct);

        var items = await _db.StockItems
            .AsNoTracking()
            .OrderBy(x => x.Name)
            .ToListAsync(ct);

        return Ok(items.Select(x => ToDto(x, soldByStockId)).ToList());
    }

    [HttpGet("search")]
    public async Task<ActionResult<List<StockItemDto>>> Search(
        [FromQuery] string? q,
        CancellationToken ct = default)
    {
        var soldByStockId = await GetSoldQuantitiesByStockIdAsync(ct);
        var query = _db.StockItems.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLowerInvariant();
            query = query.Where(x =>
                x.Name.ToLower().Contains(term) ||
                x.InternalSku.ToLower().Contains(term) ||
                (x.Barcode != null && x.Barcode.ToLower().Contains(term)) ||
                (x.Category != null && x.Category.ToLower().Contains(term)));
        }

        var items = await query
            .OrderBy(x => x.Name)
            .Take(50)
            .ToListAsync(ct);

        return Ok(items.Select(x => ToDto(x, soldByStockId)).ToList());
    }

    [HttpGet("report")]
    public async Task<IActionResult> GetReport(CancellationToken ct = default)
    {
        var soldByStockId = await GetSoldQuantitiesByStockIdAsync(ct);

        var rows = await _db.StockItems
            .AsNoTracking()
            .OrderBy(x => x.Category)
            .ThenBy(x => x.Name)
            .ToListAsync(ct);

        var report = rows.Select(x =>
        {
            var unitPrice = x.SellPrice ?? 0m;
            var stockValue = unitPrice * x.QuantityOnHand;
            var soldQty = soldByStockId.TryGetValue(x.Id, out var qty) ? qty : 0;

            return new
            {
                x.Id,
                x.Barcode,
                x.InternalSku,
                x.Name,
                Category = string.IsNullOrWhiteSpace(x.Category) ? "General" : x.Category,
                SellPrice = x.SellPrice,
                x.QuantityOnHand,
                Sold = soldQty,
                StockValue = stockValue,
                x.LastMovementUtc
            };
        }).ToList();

        return Ok(new
        {
            GeneratedUtc = DateTime.UtcNow,
            TotalItems = report.Count,
            TotalUnits = report.Sum(r => r.QuantityOnHand),
            TotalSold = report.Sum(r => r.Sold),
            TotalStockValue = report.Sum(r => r.StockValue),
            Items = report
        });
    }

    [HttpPut("{id:int}/price")]
    public async Task<ActionResult<StockItemDto>> UpdateSellPrice(
        int id,
        [FromBody] UpdateSellPriceRequest request,
        CancellationToken ct = default)
    {
        if (request.SellPrice is < 0)
            return BadRequest("Sell price cannot be negative.");

        var item = await _db.StockItems.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (item is null)
            return NotFound();

        item.SellPrice = request.SellPrice;
        item.LastMovementUtc = DateTime.UtcNow;

        EnqueueStockItem(item);
        await _db.SaveChangesAsync(ct);

        var soldByStockId = await GetSoldQuantitiesByStockIdAsync(ct);
        return Ok(ToDto(item, soldByStockId));
    }

    [HttpPost("receive")]
    public async Task<ActionResult<StockItemDto>> ReceiveStock(
        [FromBody] ReceiveStockRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest("Item name is required.");

        if (request.QuantityAdded == 0)
            return BadRequest("QuantityAdded must not be zero.");

        if (request.SellPrice is < 0)
            return BadRequest("Sell price cannot be negative.");

        var barcode = string.IsNullOrWhiteSpace(request.Barcode) ? null : request.Barcode.Trim();
        var sku = string.IsNullOrWhiteSpace(request.InternalSku)
            ? (barcode ?? $"SKU-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}")
            : request.InternalSku.Trim();

        StockItem? item = null;
        if (barcode is not null)
        {
            item = await _db.StockItems.FirstOrDefaultAsync(x => x.Barcode == barcode, ct);
        }
        item ??= await _db.StockItems.FirstOrDefaultAsync(x => x.InternalSku == sku, ct);

        var now = DateTime.UtcNow;

        if (item is null)
        {
            item = new StockItem
            {
                Barcode = barcode,
                InternalSku = sku,
                Name = request.Name.Trim(),
                Category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim(),
                SellPrice = request.SellPrice,
                QuantityOnHand = Math.Max(0, request.QuantityAdded),
                LastMovementUtc = now
            };
            _db.StockItems.Add(item);
        }
        else
        {
            if (barcode is not null) item.Barcode = barcode;
            item.Name = request.Name.Trim();
            if (!string.IsNullOrWhiteSpace(request.Category))
                item.Category = request.Category.Trim();
            if (request.SellPrice.HasValue)
                item.SellPrice = request.SellPrice.Value;

            item.QuantityOnHand += request.QuantityAdded;
            item.LastMovementUtc = now;
        }

        await _db.SaveChangesAsync(ct);

        EnqueueStockItem(item);
        await _db.SaveChangesAsync(ct);

        var soldByStockId = await GetSoldQuantitiesByStockIdAsync(ct);
        return Ok(ToDto(item, soldByStockId));
    }

    private async Task<Dictionary<int, int>> GetSoldQuantitiesByStockIdAsync(CancellationToken ct)
    {
        return await _db.SaleLines
            .AsNoTracking()
            .GroupBy(l => l.StockItemId)
            .Select(g => new { StockItemId = g.Key, TotalSold = g.Sum(x => x.Quantity) })
            .ToDictionaryAsync(x => x.StockItemId, x => x.TotalSold, ct);
    }

    private void EnqueueStockItem(StockItem item)
    {
        _db.EnqueueUpsert("StockItem", item.Id.ToString(), new
        {
            item.Id,
            item.Barcode,
            item.InternalSku,
            item.Name,
            item.Category,
            item.SellPrice,
            item.QuantityOnHand,
            item.LastMovementUtc
        });
    }

    private static StockItemDto ToDto(StockItem x, IReadOnlyDictionary<int, int> soldByStockId) => new(
        x.Id,
        x.Barcode,
        x.InternalSku,
        x.Name,
        x.Category,
        x.SellPrice,
        x.QuantityOnHand,
        soldByStockId.TryGetValue(x.Id, out var sold) ? sold : 0,
        x.LastMovementUtc);
}