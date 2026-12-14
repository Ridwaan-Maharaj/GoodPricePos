using GoodPricePos.Api.Domain;

namespace GoodPricePos.Api.Printing;

public interface IReceiptPrinter
{
    Task PrintAsync(string receiptText, CancellationToken ct = default);
    Task PrintSaleAsync(Sale sale, CancellationToken ct = default);
}