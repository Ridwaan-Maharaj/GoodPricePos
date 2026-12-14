using GoodPricePos.Api.Domain;
using InTheHand.Net;
using InTheHand.Net.Bluetooth;
using InTheHand.Net.Sockets;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GoodPricePos.Api.Printing;

public class BluetoothEscPosPrinter : IReceiptPrinter
{
    private readonly ILogger<BluetoothEscPosPrinter> _log;
    private readonly string _mac;
    private readonly int _width;

    public BluetoothEscPosPrinter(IConfiguration cfg, ILogger<BluetoothEscPosPrinter> log)
    {
        _log = log;
        _mac = cfg["Printer:BluetoothMac"] ?? throw new InvalidOperationException("Printer:BluetoothMac not set");
        _width = cfg.GetValue("Printer:PaperWidthChars", 42);
    }

    public async Task PrintSaleAsync(Sale sale, CancellationToken ct = default)
    {
        var bytes = BuildReceipt(sale);
        await SendAsync(bytes, ct);
    }

    public Task PrintAsync(string receiptText, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var bytes = EscPosBytes.Init
            .Concat(Encoding.ASCII.GetBytes(receiptText.Replace("\r\n", "\n").Replace("\n", "\r\n")))
            .Concat(EscPosBytes.Line(""))
            .Concat(EscPosBytes.Line(""))
            .Concat(EscPosBytes.Cut)
            .ToArray();

        return SendAsync(bytes, ct);
    }

    private byte[] BuildReceipt(Sale sale)
    {
        using var ms = new MemoryStream();
        void W(byte[] b) => ms.Write(b, 0, b.Length);
        void L(string s) => W(EscPosBytes.Line(s));

        W(EscPosBytes.Init);
        W(EscPosBytes.AlignCenter);
        W(EscPosBytes.BoldOn);
        L("GOODPRICE");
        W(EscPosBytes.BoldOff);
        L(sale.OccurredUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
        L("------------------------------------------");

        W(EscPosBytes.AlignLeft);
        foreach (var line in sale.Lines)
        {
            L(line.Name);
            W(EscPosBytes.Pad(
                $"  {line.Quantity} x {line.UnitPrice.ToString("0.00", CultureInfo.InvariantCulture)}",
                line.LineTotal.ToString("0.00", CultureInfo.InvariantCulture),
                _width));
        }

        L("------------------------------------------");
        W(EscPosBytes.BoldOn);
        W(EscPosBytes.Pad("TOTAL", sale.Total.ToString("0.00", CultureInfo.InvariantCulture), _width));
        W(EscPosBytes.BoldOff);
        L("");
        L("");
        W(EscPosBytes.Cut);
        return ms.ToArray();
    }

    private async Task SendAsync(byte[] data, CancellationToken ct)
    {
        using var client = new BluetoothClient();
        var ep = new BluetoothEndPoint(BluetoothAddress.Parse(_mac), BluetoothService.SerialPort);

        await Task.Run(() => client.Connect(ep), ct);
        await using var stream = client.GetStream();
        await stream.WriteAsync(data, ct);
        await stream.FlushAsync(ct);
        _log.LogInformation("Receipt sent to {Mac} ({Bytes} bytes)", _mac, data.Length);
    }
}