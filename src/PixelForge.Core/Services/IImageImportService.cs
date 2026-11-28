using PixelForge.Core.Models;
using SkiaSharp;

namespace PixelForge.Core.Services;

/// <summary>
/// Resampling mode applied when resizing an imported raster image into pixel buffers.
/// </summary>
public enum ImageImportScaleMode
{
    NearestNeighbor,
    SmoothPixelArt
}

/// <summary>
/// Lightweight metadata inspected from an image header without allocating full pixel buffers.
/// </summary>
public readonly record struct ImageMetadata(
    int Width,
    int Height,
    string SourceExtension,
    bool HasAlpha);

/// <summary>
/// Optional resampling parameters applied during raster image import.
/// </summary>
public sealed record ImageImportOptions(
    int? TargetWidth = null,
    int? TargetHeight = null,
    ImageImportScaleMode ScaleMode = ImageImportScaleMode.NearestNeighbor);

/// <summary>
/// Decoded unpremultiplied RGBA pixel image ready for editing in PixelForge.
/// </summary>
public sealed record DecodedImage(
    PixelColor[] Pixels,
    int Width,
    int Height,
    string SourceExtension,
    bool HasAlpha);

/// <summary>
/// Provides inspection and asynchronous unpremultiplied RGBA decoding for raster images (PNG, JPEG, BMP, WEBP).
/// </summary>
public interface IImageImportService
{
    /// <summary>
    /// Reads image dimensions and format metadata without decoding full pixels.
    /// </summary>
    Task<ImageMetadata> InspectImageAsync(string filePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Decodes an image file asynchronously into unpremultiplied <see cref="PixelColor"/> pixels with optional resizing.
    /// </summary>
    Task<DecodedImage> LoadImageAsync(string filePath, ImageImportOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Decodes an image stream synchronously into unpremultiplied <see cref="PixelColor"/> pixels.
    /// </summary>
    DecodedImage DecodeFromStream(Stream stream, string? sourceExtension = null, ImageImportOptions? options = null);

    /// <summary>
    /// Converts an in-memory <see cref="SKBitmap"/> into an unpremultiplied <see cref="DecodedImage"/>.
    /// </summary>
    DecodedImage FromBitmap(SKBitmap bitmap, string sourceExtension = ".png", ImageImportOptions? options = null);

    /// <summary>
    /// Resizes a previously decoded image into new dimensions without re-reading from disk.
    /// </summary>
    DecodedImage ResizeDecodedImage(
        DecodedImage source,
        int targetWidth,
        int targetHeight,
        ImageImportScaleMode scaleMode = ImageImportScaleMode.NearestNeighbor);
}
