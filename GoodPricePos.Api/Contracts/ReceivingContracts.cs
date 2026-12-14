namespace GoodPricePos.Api.Contracts;

public record ScanReceiveRequest(string Barcode, int Quantity, Guid CaptureId, string? Device, string? Name = null);
public record ManualReceiveRequest(string Name, int Quantity, decimal? CostPrice,
                                   decimal? SellPrice, string? Category, Guid CaptureId, string? Device);

public record StockRow(int Id, string? Barcode, string InternalSku, string Name,
                       string? Category, decimal? SellPrice, int QuantityOnHand, DateTime LastMovementUtc);

public record ReceiveResult(bool Ok, string? Error, int? StockItemId, string? Name, int? NewQuantity);