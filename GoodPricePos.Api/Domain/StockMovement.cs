namespace GoodPricePos.Api.Domain;

public class StockMovement
{
    public int Id { get; set; }
    public int StockItemId { get; set; }
    public StockItem StockItem { get; set; } = default!;
    public int Delta { get; set; }
    public string Reason { get; set; } = default!;   // RECEIVE_SCAN, RECEIVE_MANUAL, SALE
    public string? SourceDevice { get; set; }
    public Guid? CaptureId { get; set; }             // idempotency key
    public DateTime OccurredUtc { get; set; } = DateTime.UtcNow;
}