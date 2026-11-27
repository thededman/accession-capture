using ZXing;
using ZXing.Common;

namespace AccessionCapture.Core;

/// <summary>
/// Finds QR codes in a camera frame, on this PC only (ZXing.Net). Only QR codes are looked for:
/// slide labels usually carry DataMatrix or 1D barcodes, which are ignored.
/// </summary>
public static class QrReader
{
    /// <summary>
    /// BGRA pixels to 8-bit gray, shrunk by <paramref name="factor"/> (1 = full size, 2 = half: each
    /// output pixel averages a 2 x 2 block). Half size is four times less work and still reads a folder
    /// QR code at document-camera distance.
    /// </summary>
    public static byte[] ToGray(ReadOnlySpan<byte> bgra, int width, int height, int stride, int factor, out int w, out int h)
    {
        if (factor < 1) throw new ArgumentOutOfRangeException(nameof(factor));
        w = width / factor;
        h = height / factor;
        var gray = new byte[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                int sum = 0;
                for (var dy = 0; dy < factor; dy++)
                {
                    var row = (y * factor + dy) * stride;
                    for (var dx = 0; dx < factor; dx++)
                    {
                        var i = row + (x * factor + dx) * 4;
                        sum += (bgra[i] * 29 + bgra[i + 1] * 150 + bgra[i + 2] * 77) >> 8; // B, G, R
                    }
                }
                gray[y * w + x] = (byte)(sum / (factor * factor));
            }
        }
        return gray;
    }

    /// <summary>The text of every QR code found, cleaned for use as a file name, without duplicates.</summary>
    public static IReadOnlyList<string> Read(byte[] gray, int width, int height)
    {
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = false, // QR codes read at any rotation anyway
            Options = new DecodingOptions
            {
                PossibleFormats = [BarcodeFormat.QR_CODE],
                TryHarder = true,
            },
        };
        var source = new RGBLuminanceSource(gray, width, height, RGBLuminanceSource.BitmapFormat.Gray8);
        var results = reader.DecodeMultiple(source);
        if (results == null) return [];
        return results
            .Select(r => Naming.Clean(r.Text))
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
