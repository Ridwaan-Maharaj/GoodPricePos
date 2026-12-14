using GoodPricePos.Api.Domain;
using Microsoft.Extensions.Logging;

namespace GoodPricePos.Api.Printing;

public class NullReceiptPrinter : IReceiptPrinter
{
    private readonly ILogger<NullReceiptPrinter> _log;

    public NullReceiptPrinter(ILogger<NullReceiptPrinter> log) => _log = log;

    public Task PrintSaleAsync(Sale sale, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _log.LogWarning("PRINTER DISABLED — would print sale #{Id} total {Total}", sale.Id, sale.Total);
        return Task.CompletedTask;
    }

    public Task PrintAsync(string receiptText, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _log.LogWarning("PRINTER DISABLED — would print raw text ({Length} chars)", receiptText.Length);
        return Task.CompletedTask;
    }
}