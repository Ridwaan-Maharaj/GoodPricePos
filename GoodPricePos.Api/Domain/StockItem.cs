using System.ComponentModel.DataAnnotations;

namespace GoodPricePos.Api.Domain;

public class StockItem
{
    public int Id { get; set; }
    public string? Barcode { get; set; }            // null for non-barcoded items
    public string InternalSku { get; set; } = default!;  // always present
    public string Name { get; set; } = default!;
    public string? Category { get; set; }
    public decimal? CostPrice { get; set; }
    public decimal? SellPrice { get; set; }
    public int QuantityOnHand { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastMovementUtc { get; set; } = DateTime.UtcNow;

    [Timestamp] public byte[] RowVersion { get; set; } = default!;
}