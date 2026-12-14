using GoodPricePos.Api.Contracts;
using GoodPricePos.Api.Data;
using GoodPricePos.Api.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GoodPricePos.Api.Controllers;

[ApiController]
[Route("api/receiving")]
public class ReceivingController : ControllerBase
{
    private readonly AppDbContext _db;
    public ReceivingController(AppDbContext db) => _db = db;

    [HttpPost("scan")]
    public async Task<ActionResult<ReceiveResult>> Scan(ScanReceiveRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Barcode))
            return BadRequest(new ReceiveResult(false, "Barcode required", null, null, null));
        if (req.Quantity <= 0)
            return BadRequest(new ReceiveResult(false, "Quantity must be > 0", null, null, null));

        // Idempotency: if this CaptureId already happened, return the prior result
        var prior = await _db.StockMovements.FirstOrDefaultAsync(m => m.CaptureId == req.CaptureId, ct);
        if (prior is not null)
        {
            var p = await _db.StockItems.FindAsync(new object[] { prior.StockItemId }, ct);
            return Ok(new ReceiveResult(true, null, p!.Id, p.Name, p.QuantityOnHand));
        }

        var barcode = req.Barcode.Trim();
        var item = await FindByBarcodeAsync(barcode, ct);

        if (item is null)
        {
            if (string.IsNullOrWhiteSpace(req.Name))
                return NotFound(new ReceiveResult(false, "Unknown barcode — enter product name to create", null, null, null));

            var sku = await GenerateNextSkuAsync(ct);
            item = new StockItem
            {
                Barcode = barcode,
                InternalSku = sku,
                Name = req.Name.Trim(),
                Category = string.IsNullOrWhiteSpace(req.Category) ? null : req.Category.Trim(),
                CostPrice = req.CostPrice,
                SellPrice = req.SellPrice,
                QuantityOnHand = 0,
            };
            _db.StockItems.Add(item);
            await _db.SaveChangesAsync(ct);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(req.Name))
                item.Name = req.Name.Trim();
            if (!string.IsNullOrWhiteSpace(req.Category))
                item.Category = req.Category.Trim();
            if (req.CostPrice.HasValue)
                item.CostPrice = req.CostPrice.Value;
            if (req.SellPrice.HasValue)
                item.SellPrice = req.SellPrice.Value;
        }

        var updated = await ApplyDeltaAsync(item.Id, req.Quantity, "RECEIVE_SCAN",
                                            req.CaptureId, req.Device, ct);
        return Ok(new ReceiveResult(true, null, updated.Id, updated.Name, updated.QuantityOnHand));
    }

    [HttpPost("manual")]
    public async Task<ActionResult<ReceiveResult>> Manual(ManualReceiveRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name) || req.Quantity <= 0)
            return BadRequest(new ReceiveResult(false, "Name and Quantity required", null, null, null));

        // Idempotency check
        var prior = await _db.StockMovements.FirstOrDefaultAsync(m => m.CaptureId == req.CaptureId, ct);
        if (prior is not null)
        {
            var p = await _db.StockItems.FindAsync(new object[] { prior.StockItemId }, ct);
            return Ok(new ReceiveResult(true, null, p!.Id, p.Name, p.QuantityOnHand));
        }

        var sku = await GenerateNextSkuAsync(ct);

        var item = new StockItem
        {
            Barcode = null,
            InternalSku = sku,
            Name = req.Name.Trim(),
            Category = req.Category,
            CostPrice = req.CostPrice,
            SellPrice = req.SellPrice,
            QuantityOnHand = 0,
        };
        _db.StockItems.Add(item);
        await _db.SaveChangesAsync(ct);

        var updated = await ApplyDeltaAsync(item.Id, req.Quantity, "RECEIVE_MANUAL",
                                            req.CaptureId, req.Device, ct);
        return Ok(new ReceiveResult(true, null, updated.Id, updated.Name, updated.QuantityOnHand));
    }

    private async Task<string> GenerateNextSkuAsync(CancellationToken ct)
    {
        var next = (await _db.StockItems.CountAsync(ct)) + 1;
        string sku;
        do { sku = $"INT-{next:D5}"; next++; }
        while (await _db.StockItems.AnyAsync(x => x.InternalSku == sku, ct));
        return sku;
    }

    private async Task<StockItem?> FindByBarcodeAsync(string barcode, CancellationToken ct)
    {
        var bc = barcode.Trim();
        return await _db.StockItems.FirstOrDefaultAsync(
            x => x.Barcode == bc || x.InternalSku == bc, ct);
    }

    // Read-modify-write with optimistic concurrency retry
    private async Task<StockItem> ApplyDeltaAsync(int stockItemId, int delta, string reason,
                                                  Guid captureId, string? device, CancellationToken ct)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var item = await _db.StockItems.FirstAsync(x => x.Id == stockItemId, ct);
            if (item.QuantityOnHand + delta < 0)
                throw new InvalidOperationException("INSUFFICIENT_STOCK");

            item.QuantityOnHand += delta;
            item.LastMovementUtc = DateTime.UtcNow;

            _db.StockMovements.Add(new StockMovement
            {
                StockItemId = item.Id,
                Delta = delta,
                Reason = reason,
                SourceDevice = device,
                CaptureId = captureId,
            });

            try
            {
                await _db.SaveChangesAsync(ct);
                return item;
            }
            catch (DbUpdateConcurrencyException ex)
            {
                foreach (var entry in ex.Entries) await entry.ReloadAsync(ct);
                // clear pending movement so we don't double-add
                _db.ChangeTracker.Clear();
            }
        }
        throw new InvalidOperationException("CONCURRENCY_FAILED");
    }
    public record ScanReceiveRequest(
    string Barcode,
    string? Name,
    int Quantity,
    Guid CaptureId,
    string? Device,
    string? Category = null,
    decimal? CostPrice = null,
    decimal? SellPrice = null
);
}