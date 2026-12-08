using System.Security.Cryptography;
using SkiaSharp;

namespace CoffeeShop.Catalog.Features.Images;

/// <summary>The two WebP renditions of an uploaded menu image.</summary>
internal sealed record ResizedImage(string Hash, byte[] Large, byte[] Thumbnail);

/// <summary>
/// Resizes an uploaded JPEG, PNG or WebP to WebP renditions whose longer side is at most 800 px and 200 px (never
/// enlarged). The hash of the upload names the files, so a new image gets new URLs and old URLs can be cached forever.
/// </summary>
internal static class MenuImageProcessor
{
    public const long MaxUploadBytes = 5 * 1024 * 1024;
    public const int LargeSize = 800;
    public const int ThumbnailSize = 200;
    private const int Quality = 80;

    public static readonly IReadOnlySet<string> ContentTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg", "image/png", "image/webp",
    };

    /// <summary>Returns <see langword="null"/> when the bytes are not a JPEG, PNG or WebP image.</summary>
    public static ResizedImage? Process(byte[] upload)
    {
        ArgumentNullException.ThrowIfNull(upload);
        using var codec = SKCodec.Create(new MemoryStream(upload));
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp))
        {
            return null;
        }

        using var decoded = SKBitmap.Decode(codec);
        if (decoded is null)
        {
            return null;
        }

        // Phone photos carry their rotation in EXIF; apply it so the image stands upright.
        using var upright = Orient(decoded, codec.EncodedOrigin);
        var hash = Convert.ToHexStringLower(SHA256.HashData(upload))[..16];
        return new ResizedImage(hash, Encode(upright, LargeSize), Encode(upright, ThumbnailSize));
    }

    private static byte[] Encode(SKBitmap source, int maxSide)
    {
        var scale = Math.Min(1.0, (double)maxSide / Math.Max(source.Width, source.Height));
        var info = new SKImageInfo(Math.Max(1, (int)Math.Round(source.Width * scale)), Math.Max(1, (int)Math.Round(source.Height * scale)), SKColorType.Rgba8888, SKAlphaType.Premul);
        using var resized = source.Resize(info, new SKSamplingOptions(SKCubicResampler.Mitchell))
            ?? throw new InvalidOperationException("The image could not be resized.");
        using var image = SKImage.FromBitmap(resized);
        using var data = image.Encode(SKEncodedImageFormat.Webp, Quality)
            ?? throw new InvalidOperationException("WebP encoding is not available.");
        return data.ToArray();
    }

    // Rotations only (EXIF 3, 6, 8); mirrored orientations do not come from phone cameras and are drawn as stored.
    private static SKBitmap Orient(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        var (w, h) = (bitmap.Width, bitmap.Height);
        SKMatrix? transform = origin switch
        {
            SKEncodedOrigin.BottomRight => SKMatrix.CreateRotationDegrees(180, w / 2f, h / 2f),
            SKEncodedOrigin.RightTop => SKMatrix.CreateTranslation(h, 0).PreConcat(SKMatrix.CreateRotationDegrees(90)),
            SKEncodedOrigin.LeftBottom => SKMatrix.CreateTranslation(0, w).PreConcat(SKMatrix.CreateRotationDegrees(270)),
            _ => null,
        };
        if (transform is null)
        {
            return bitmap.Copy();
        }

        var swap = origin != SKEncodedOrigin.BottomRight;
        var result = new SKBitmap(swap ? h : w, swap ? w : h);
        using var canvas = new SKCanvas(result);
        canvas.SetMatrix(transform.Value);
        using var image = SKImage.FromBitmap(bitmap);
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
        return result;
    }
}
