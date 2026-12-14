using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using GoodPricePos.Api.Domain;
using Microsoft.Extensions.Configuration;

namespace GoodPricePos.Api.Printing;

public sealed class UsbRawReceiptPrinter : IReceiptPrinter
{
    private static readonly byte[] CmdInit = { 0x1B, 0x40 };
    // Tighter dot-row line spacing so text hugs the divider lines closely
    private static readonly byte[] CmdTightLineSpacing = { 0x1B, 0x33, 14 };
    private static readonly byte[] CmdAlignLeft = { 0x1B, 0x61, 0x00 };
    private static readonly byte[] CmdAlignCenter = { 0x1B, 0x61, 0x01 };
    private static readonly byte[] CmdBoldOn = { 0x1B, 0x45, 0x01 };
    private static readonly byte[] CmdBoldOff = { 0x1B, 0x45, 0x00 };
    private static readonly byte[] CmdCut = { 0x1D, 0x56, 0x42, 0x00 };

    private readonly string _printerName;
    private readonly int _width;

    public UsbRawReceiptPrinter(IConfiguration config)
    {
        _printerName = config["Printer:PrinterName"]
            ?? throw new InvalidOperationException("Printer:PrinterName is not configured.");

        // 32 chars spans full 58mm width; adjust via Printer:PaperWidthChars if needed
        _width = Math.Clamp(config.GetValue("Printer:PaperWidthChars", 32), 20, 48);
    }

    public Task PrintSaleAsync(Sale sale, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var bytes = BuildReceipt(sale);
        RawPrinterHelper.SendBytesToPrinter(_printerName, bytes);
        return Task.CompletedTask;
    }

    public Task PrintAsync(string receiptText, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        using var ms = new MemoryStream();
        void W(byte[] b) => ms.Write(b, 0, b.Length);
        void Line(string s) => W(Encoding.ASCII.GetBytes(s + "\r\n"));

        W(CmdInit);
        W(CmdTightLineSpacing);
        W(CmdAlignLeft);
        foreach (var rawLine in receiptText.Replace("\r\n", "\n").Split('\n'))
        {
            Line(rawLine);
        }

        Line(new string('-', _width));
        W(CmdAlignCenter);
        W(CmdBoldOn);
        Line("THANK YOU!");
        W(CmdBoldOff);
        Line("Thanks for shopping with us!");
        Line("");
        Line("");
        W(CmdCut);

        RawPrinterHelper.SendBytesToPrinter(_printerName, ms.ToArray());
        return Task.CompletedTask;
    }

    private byte[] BuildReceipt(Sale sale)
    {
        using var ms = new MemoryStream();
        void W(byte[] b) => ms.Write(b, 0, b.Length);
        void Line(string s) => W(Encoding.ASCII.GetBytes(s + "\r\n"));

        W(CmdInit);
        W(CmdTightLineSpacing);

        // Header
        W(CmdAlignCenter);
        W(CmdBoldOn);
        Line("GOODPRICE");
        W(CmdBoldOff);
        Line(sale.OccurredUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        Line($"Receipt #{sale.Id}");
        Line(new string('-', _width));

        // Line Items
        W(CmdAlignLeft);
        foreach (var line in sale.Lines)
        {
            var name = line.Name.Trim();
            var lineTotalText = FormatRand(line.LineTotal);
            Line(FormatColumns(name, lineTotalText, _width));

            if (line.Quantity > 1)
            {
                Line($"  {line.Quantity} x {FormatRand(line.UnitPrice)}");
            }
        }

        Line(new string('-', _width));

        // Summary Row
        var totalUnits = sale.Lines.Sum(x => x.Quantity);
        W(CmdBoldOn);
        Line(FormatColumns($"ITEMS {totalUnits}", $"TOTAL {FormatRand(sale.Total)}", _width));
        W(CmdBoldOff);
        Line(new string('-', _width));

        // Footer
        W(CmdAlignCenter);
        W(CmdBoldOn);
        Line("THANK YOU!");
        W(CmdBoldOff);
        Line("Thanks for shopping with us!");
        Line("");
        Line("");
        W(CmdCut);

        return ms.ToArray();
    }

    private static string FormatRand(decimal amount) =>
        $"R{amount.ToString("0.00", CultureInfo.InvariantCulture)}";

    private static string FormatColumns(string left, string right, int width)
    {
        var safeLeft = left ?? string.Empty;
        var safeRight = right ?? string.Empty;

        if (safeRight.Length >= width)
            return safeRight[^width..];

        var maxLeft = Math.Max(0, width - safeRight.Length - 1);
        if (safeLeft.Length > maxLeft)
            safeLeft = safeLeft[..maxLeft];

        var spaces = Math.Max(1, width - safeLeft.Length - safeRight.Length);
        return safeLeft + new string(' ', spaces) + safeRight;
    }

    private static class RawPrinterHelper
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private sealed class DocInfo1
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string? pDocName;
            [MarshalAs(UnmanagedType.LPWStr)] public string? pOutputFile;
            [MarshalAs(UnmanagedType.LPWStr)] public string? pDataType;
        }

        [DllImport("winspool.Drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool OpenPrinter(string src, out IntPtr hPrinter, IntPtr pd);

        [DllImport("winspool.Drv", SetLastError = true)]
        private static extern bool ClosePrinter(IntPtr hPrinter);

        [DllImport("winspool.Drv", EntryPoint = "StartDocPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool StartDocPrinter(IntPtr hPrinter, int level, [In] DocInfo1 di);

        [DllImport("winspool.Drv", SetLastError = true)]
        private static extern bool EndDocPrinter(IntPtr hPrinter);

        [DllImport("winspool.Drv", SetLastError = true)]
        private static extern bool StartPagePrinter(IntPtr hPrinter);

        [DllImport("winspool.Drv", SetLastError = true)]
        private static extern bool EndPagePrinter(IntPtr hPrinter);

        [DllImport("winspool.Drv", SetLastError = true)]
        private static extern bool WritePrinter(IntPtr hPrinter, IntPtr pBytes, int dwCount, out int dwWritten);

        public static void SendBytesToPrinter(string printerName, byte[] bytes)
        {
            if (!OpenPrinter(printerName, out var hPrinter, IntPtr.Zero) || hPrinter == IntPtr.Zero)
                throw new InvalidOperationException($"Unable to open printer '{printerName}'. Win32Error={Marshal.GetLastWin32Error()}");

            try
            {
                var docInfo = new DocInfo1
                {
                    pDocName = "GoodPricePOS Receipt",
                    pDataType = "RAW"
                };

                if (!StartDocPrinter(hPrinter, 1, docInfo))
                    throw new InvalidOperationException($"StartDocPrinter failed. Win32Error={Marshal.GetLastWin32Error()}");

                try
                {
                    if (!StartPagePrinter(hPrinter))
                        throw new InvalidOperationException($"StartPagePrinter failed. Win32Error={Marshal.GetLastWin32Error()}");

                    try
                    {
                        var unmanaged = Marshal.AllocHGlobal(bytes.Length);
                        try
                        {
                            Marshal.Copy(bytes, 0, unmanaged, bytes.Length);
                            if (!WritePrinter(hPrinter, unmanaged, bytes.Length, out var written) || written != bytes.Length)
                                throw new InvalidOperationException($"WritePrinter failed ({written}/{bytes.Length}). Win32Error={Marshal.GetLastWin32Error()}");
                        }
                        finally
                        {
                            Marshal.FreeHGlobal(unmanaged);
                        }
                    }
                    finally
                    {
                        EndPagePrinter(hPrinter);
                    }
                }
                finally
                {
                    EndDocPrinter(hPrinter);
                }
            }
            finally
            {
                ClosePrinter(hPrinter);
            }
        }
    }
}