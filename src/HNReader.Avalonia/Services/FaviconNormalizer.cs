using System;
using System.IO;
using Avalonia;
using Avalonia.Media.Imaging;
using HNReader.Core.Constants;

namespace HNReader.Avalonia.Services;

/// <summary>
/// Shrinks downloaded favicons before they are cached. Sites often serve multi-size .ico
/// files of 100 KB or more for an icon drawn at 16 px; a 64 px PNG of the same icon is a
/// few KB. Plugged into <see cref="HNReader.Core.Services.FaviconService"/> as its
/// normalize hook, which keeps the original bytes if this returns null or throws.
/// </summary>
public static class FaviconNormalizer
{
    // Already-small images are kept as they are; re-encoding them would gain nothing.
    private const int KeepAsIsBytes = 8 * 1024;

    public static byte[]? Normalize(byte[] bytes)
    {
        using var input = new MemoryStream(bytes);
        using var bitmap = new Bitmap(input);

        var max = AppFileNames.FAVICON_STORED_SIZE;
        var (width, height) = (bitmap.PixelSize.Width, bitmap.PixelSize.Height);
        if (width <= 0 || height <= 0) return null;

        if (width <= max && height <= max && bytes.Length <= KeepAsIsBytes) return bytes;

        var scale = Math.Min(1.0, (double)max / Math.Max(width, height));
        var size = new PixelSize(
            Math.Max(1, (int)Math.Round(width * scale)),
            Math.Max(1, (int)Math.Round(height * scale)));

        using var output = new MemoryStream();
        if (size == bitmap.PixelSize)
        {
            bitmap.Save(output);
        }
        else
        {
            using var scaled = bitmap.CreateScaledBitmap(size, BitmapInterpolationMode.HighQuality);
            scaled.Save(output);
        }

        // Never cache something bigger than what was downloaded.
        return output.Length < bytes.Length ? output.ToArray() : bytes;
    }
}
