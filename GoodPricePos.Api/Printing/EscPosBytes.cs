using System.Text;
namespace GoodPricePos.Api.Printing;

public static class EscPosBytes
{
    public static readonly byte[] Init = { 0x1B, 0x40 };
    public static readonly byte[] Lf = { 0x0A };
    public static readonly byte[] Cut = { 0x1D, 0x56, 0x00 };
    public static readonly byte[] BoldOn = { 0x1B, 0x45, 0x01 };
    public static readonly byte[] BoldOff = { 0x1B, 0x45, 0x00 };
    public static readonly byte[] AlignLeft = { 0x1B, 0x61, 0x00 };
    public static readonly byte[] AlignCenter = { 0x1B, 0x61, 0x01 };

    public static byte[] Line(string text) => Encoding.ASCII.GetBytes(text + "\n");

    public static byte[] Pad(string left, string right, int width = 42)
    {
        var pad = Math.Max(1, width - left.Length - right.Length);
        return Encoding.ASCII.GetBytes(left + new string(' ', pad) + right + "\n");
    }
}