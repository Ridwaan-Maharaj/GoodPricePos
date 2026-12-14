namespace GoodPricePos.Api.Contracts;

public record SaleLineRequest(string BarcodeOrSku, int Quantity);
public record SaleRequest(List<SaleLineRequest> Lines);
public record SaleResult(bool Ok, string? Error, int? SaleId, decimal? Total,
                         List<SaleLineResult>? Lines);
public record SaleLineResult(string Name, int Quantity, decimal UnitPrice);