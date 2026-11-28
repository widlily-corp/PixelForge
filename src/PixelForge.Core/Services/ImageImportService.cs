using System.Runtime.InteropServices;
using PixelForge.Core.Models;
using SkiaSharp;

namespace PixelForge.Core.Services;

/// <summary>
/// Implements header inspection and unpremultiplied RGBA decoding/resampling for raster images using SkiaSharp.
/// </summary>
public sealed class ImageImportService : IImageImportService
{
    /// <summary>
    /// Maximum supported canvas dimension in pixels.
    /// </summary>
    public const int MaxCanvasDimension = 4096;

    /// <summary>
    /// Dimension threshold above which the UI prompts before opening 1:1.
    /// </summary>
    public const int DirectOpenMaxDimension = 512;

    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".bmp",
        ".webp"
    };

    /// <summary>
    /// Returns true when the given file path or extension belongs to a supported raster image format.
    /// </summary>
    public static bool IsSupportedImageExtension(string? pathOrExtension)
    {
        if (string.IsNullOrWhiteSpace(pathOrExtension))
        {
            return false;
        }

        string ext = pathOrExtension.StartsWith('.')
            ? pathOrExtension
            : Path.GetExtension(pathOrExtension);

        return SupportedExtensions.Contains(ext);
    }

    public Task<ImageMetadata> InspectImageAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path cannot be empty.", nameof(filePath));
        }

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"Image file not found: '{filePath}'.", filePath);
        }

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096);
            using var codec = SKCodec.Create(stream);
            if (codec == null)
            {
                throw new InvalidDataException($"Unsupported or corrupted image file: '{Path.GetFileName(filePath)}'.");
            }

            var info = codec.Info;
            if (info.Width <= 0 || info.Height <= 0)
            {
                throw new InvalidDataException($"Image has invalid dimensions ({info.Width}x{info.Height}).");
            }

            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            bool hasAlpha = info.AlphaType != SKAlphaType.Opaque;
            return new ImageMetadata(info.Width, info.Height, ext, hasAlpha);
        }, cancellationToken);
    }

    public Task<DecodedImage> LoadImageAsync(
        string filePath,
        ImageImportOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path cannot be empty.", nameof(filePath));
        }

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"Image file not found: '{filePath}'.", filePath);
        }

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096);
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            return DecodeFromStream(stream, ext, options);
        }, cancellationToken);
    }

    public DecodedImage DecodeFromStream(Stream stream, string? sourceExtension = null, ImageImportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);

        using var decoded = SKBitmap.Decode(stream);
        if (decoded == null || decoded.Width <= 0 || decoded.Height <= 0)
        {
            throw new InvalidDataException("Failed to decode raster image data.");
        }

        string normalizedExt = NormalizeExtension(sourceExtension);
        return FromBitmap(decoded, normalizedExt, options);
    }

    public DecodedImage FromBitmap(SKBitmap bitmap, string sourceExtension = ".png", ImageImportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        if (bitmap.Width <= 0 || bitmap.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bitmap), "Bitmap must have positive dimensions.");
        }

        int targetW = options?.TargetWidth ?? bitmap.Width;
        int targetH = options?.TargetHeight ?? bitmap.Height;

        if (targetW < 1 || targetW > MaxCanvasDimension)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                $"Target width ({targetW}) must be between 1 and {MaxCanvasDimension} pixels.");
        }

        if (targetH < 1 || targetH > MaxCanvasDimension)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                $"Target height ({targetH}) must be between 1 and {MaxCanvasDimension} pixels.");
        }

        bool needsResize = targetW != bitmap.Width || targetH != bitmap.Height;
        string normalizedExt = NormalizeExtension(sourceExtension);
        bool hasAlpha = bitmap.AlphaType != SKAlphaType.Opaque;

        if (!needsResize)
        {
            var pixels = ExtractUnpremultipliedPixels(bitmap);
            return new DecodedImage(pixels, bitmap.Width, bitmap.Height, normalizedExt, hasAlpha);
        }

        var resizeInfo = new SKImageInfo(targetW, targetH, SKColorType.Rgba8888, SKAlphaType.Premul);
        var filterQuality = options?.ScaleMode == ImageImportScaleMode.SmoothPixelArt
            ? SKFilterQuality.High
            : SKFilterQuality.None;

        using var resized = bitmap.Resize(resizeInfo, filterQuality);
        if (resized == null)
        {
            throw new InvalidOperationException($"Failed to resize image from {bitmap.Width}x{bitmap.Height} to {targetW}x{targetH}.");
        }

        var resizedPixels = ExtractUnpremultipliedPixels(resized);
        return new DecodedImage(resizedPixels, targetW, targetH, normalizedExt, hasAlpha);
    }

    public DecodedImage ResizeDecodedImage(
        DecodedImage source,
        int targetWidth,
        int targetHeight,
        ImageImportScaleMode scaleMode = ImageImportScaleMode.NearestNeighbor)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (targetWidth < 1 || targetWidth > MaxCanvasDimension)
        {
            throw new ArgumentOutOfRangeException(nameof(targetWidth));
        }

        if (targetHeight < 1 || targetHeight > MaxCanvasDimension)
        {
            throw new ArgumentOutOfRangeException(nameof(targetHeight));
        }

        if (source.Width == targetWidth && source.Height == targetHeight)
        {
            return new DecodedImage((PixelColor[])source.Pixels.Clone(), source.Width, source.Height, source.SourceExtension, source.HasAlpha);
        }

        var info = new SKImageInfo(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var bitmap = new SKBitmap(info);
        var handle = GCHandle.Alloc(source.Pixels, GCHandleType.Pinned);
        try
        {
            bitmap.InstallPixels(info, handle.AddrOfPinnedObject(), checked(source.Width * 4));
            return FromBitmap(bitmap, source.SourceExtension, new ImageImportOptions(targetWidth, targetHeight, scaleMode));
        }
        finally
        {
            handle.Free();
        }
    }

    /// <summary>
    /// Computes proportional dimensions fitting within <paramref name="maxDimension"/> while preserving aspect ratio.
    /// </summary>
    public static (int Width, int Height) ComputeFitDimensions(int sourceWidth, int sourceHeight, int maxDimension)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceWidth), "Source dimensions must be positive.");
        }

        if (maxDimension <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDimension), "Max dimension must be positive.");
        }

        if (sourceWidth <= maxDimension && sourceHeight <= maxDimension)
        {
            return (sourceWidth, sourceHeight);
        }

        double ratio = Math.Min((double)maxDimension / sourceWidth, (double)maxDimension / sourceHeight);
        int w = Math.Max(1, (int)Math.Round(sourceWidth * ratio));
        int h = Math.Max(1, (int)Math.Round(sourceHeight * ratio));
        return (Math.Min(w, maxDimension), Math.Min(h, maxDimension));
    }

    private static PixelColor[] ExtractUnpremultipliedPixels(SKBitmap bitmap)
    {
        int width = bitmap.Width;
        int height = bitmap.Height;
        int pixelCount = checked(width * height);
        var pixels = new PixelColor[pixelCount];

        if (bitmap.ColorType == SKColorType.Rgba8888 && bitmap.AlphaType == SKAlphaType.Unpremul)
        {
            var srcSpan = bitmap.GetPixelSpan();
            if (srcSpan.Length >= checked(pixelCount * 4))
            {
                MemoryMarshal.Cast<byte, PixelColor>(srcSpan[..(pixelCount * 4)]).CopyTo(pixels);
                return pixels;
            }
        }

        var targetInfo = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var pixmap = bitmap.PeekPixels();
        if (pixmap == null)
        {
            throw new InvalidOperationException("Failed to access Skia bitmap pixels.");
        }

        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            bool read = pixmap.ReadPixels(targetInfo, handle.AddrOfPinnedObject(), checked(width * 4), 0, 0);
            if (!read)
            {
                throw new InvalidOperationException("Failed to convert Skia bitmap pixels into RGBA8888 format.");
            }
        }
        finally
        {
            handle.Free();
        }

        return pixels;
    }

    private static string NormalizeExtension(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext))
        {
            return ".png";
        }

        string normalized = ext.StartsWith('.') ? ext.ToLowerInvariant() : "." + ext.ToLowerInvariant();
        return normalized;
    }
}
