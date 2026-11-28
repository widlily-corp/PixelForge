using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;
using PixelForge.Core.Models;
using SkiaSharp;

namespace PixelForge.Core.Services;

/// <summary>
/// Implements export of canvas and pixel buffers to PNG and lossless BMP formats using SkiaSharp.
/// </summary>
public class ExportService : IExportService
{
    private static readonly JsonSerializerOptions SpritesheetJsonOptions = new()
    {
        WriteIndented = true
    };

    public Task ExportPngAsync(PixelCanvas canvas, string filePath, int scale = 1, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        var composite = canvas.GetCompositePixels();
        return ExportPngAsync(composite, canvas.Width, canvas.Height, filePath, scale, cancellationToken);
    }

    public Task ExportPngAsync(PixelCanvas canvas, Stream destinationStream, int scale = 1, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        var composite = canvas.GetCompositePixels();
        return ExportPngAsync(composite, canvas.Width, canvas.Height, destinationStream, scale, cancellationToken);
    }

    public async Task ExportPngAsync(PixelColor[] pixels, int width, int height, string filePath, int scale = 1, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path cannot be null or empty.", nameof(filePath));
        }

        ValidateDimensions(width, height, scale, pixels.Length);

        await WriteFileTransactionallyAsync(
            filePath,
            (fs, ct) => ExportPngAsync(pixels, width, height, fs, scale, ct),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task ExportPngAsync(PixelColor[] pixels, int width, int height, Stream destinationStream, int scale = 1, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        ArgumentNullException.ThrowIfNull(destinationStream);
        ValidateDimensions(width, height, scale, pixels.Length);

        var (scaledPixels, scaledWidth, scaledHeight, isRented) = ApplyNearestNeighborScale(pixels, width, height, scale);
        try
        {
            int pixelCount = checked(scaledWidth * scaledHeight);
            using var encoded = EncodeToPngData(scaledPixels.AsSpan(0, pixelCount), scaledWidth, scaledHeight);
            await using var skStream = encoded.AsStream();
            await skStream.CopyToAsync(destinationStream, cancellationToken).ConfigureAwait(false);
            await destinationStream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (isRented)
            {
                ArrayPool<PixelColor>.Shared.Return(scaledPixels);
            }
        }
    }

    public Task ExportBmpAsync(PixelCanvas canvas, string filePath, int scale = 1, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        var composite = canvas.GetCompositePixels();
        return ExportBmpAsync(composite, canvas.Width, canvas.Height, filePath, scale, cancellationToken);
    }

    public Task ExportBmpAsync(PixelCanvas canvas, Stream destinationStream, int scale = 1, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        var composite = canvas.GetCompositePixels();
        return ExportBmpAsync(composite, canvas.Width, canvas.Height, destinationStream, scale, cancellationToken);
    }

    public async Task ExportBmpAsync(PixelColor[] pixels, int width, int height, string filePath, int scale = 1, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path cannot be null or empty.", nameof(filePath));
        }

        ValidateDimensions(width, height, scale, pixels.Length);

        await WriteFileTransactionallyAsync(
            filePath,
            (fs, ct) => ExportBmpAsync(pixels, width, height, fs, scale, ct),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task ExportBmpAsync(PixelColor[] pixels, int width, int height, Stream destinationStream, int scale = 1, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        ArgumentNullException.ThrowIfNull(destinationStream);
        ValidateDimensions(width, height, scale, pixels.Length);

        var (scaledPixels, scaledWidth, scaledHeight, isRented) = ApplyNearestNeighborScale(pixels, width, height, scale);
        try
        {
            int pixelCount = checked(scaledWidth * scaledHeight);
            using var encoded = TryEncodeToBmpData(scaledPixels.AsSpan(0, pixelCount), scaledWidth, scaledHeight);
            if (encoded != null)
            {
                await using var skStream = encoded.AsStream();
                await skStream.CopyToAsync(destinationStream, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                // Fallback: standard lossless 32-bit BGRA BMP writer ensuring 100% color fidelity and compatibility
                await WriteLosslessBmpAsync(destinationStream, scaledPixels, scaledWidth, scaledHeight, cancellationToken).ConfigureAwait(false);
            }

            await destinationStream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (isRented)
            {
                ArrayPool<PixelColor>.Shared.Return(scaledPixels);
            }
        }
    }

    public Task ExportJpegAsync(PixelCanvas canvas, string filePath, int scale = 1, int quality = 95, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        var composite = canvas.GetCompositePixels();
        return ExportJpegAsync(composite, canvas.Width, canvas.Height, filePath, scale, quality, cancellationToken);
    }

    public async Task ExportJpegAsync(
        PixelColor[] pixels,
        int width,
        int height,
        string filePath,
        int scale = 1,
        int quality = 95,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path cannot be null or empty.", nameof(filePath));
        }

        ValidateDimensions(width, height, scale, pixels.Length);

        await WriteFileTransactionallyAsync(
            filePath,
            (fs, ct) => ExportJpegAsync(pixels, width, height, fs, scale, quality, ct),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task ExportJpegAsync(
        PixelColor[] pixels,
        int width,
        int height,
        Stream destinationStream,
        int scale = 1,
        int quality = 95,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        ArgumentNullException.ThrowIfNull(destinationStream);
        ValidateDimensions(width, height, scale, pixels.Length);
        int clampedQuality = Math.Clamp(quality, 1, 100);

        var (scaledPixels, scaledWidth, scaledHeight, isRented) = ApplyNearestNeighborScale(pixels, width, height, scale);
        int pixelCount = checked(scaledWidth * scaledHeight);
        var opaquePixels = ArrayPool<PixelColor>.Shared.Rent(pixelCount);

        try
        {
            FlattenOntoOpaqueBackground(scaledPixels.AsSpan(0, pixelCount), opaquePixels.AsSpan(0, pixelCount), PixelColor.White);
            using var encoded = EncodeToRasterData(opaquePixels.AsSpan(0, pixelCount), scaledWidth, scaledHeight, SKEncodedImageFormat.Jpeg, clampedQuality);
            await using var skStream = encoded.AsStream();
            await skStream.CopyToAsync(destinationStream, cancellationToken).ConfigureAwait(false);
            await destinationStream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<PixelColor>.Shared.Return(opaquePixels);
            if (isRented)
            {
                ArrayPool<PixelColor>.Shared.Return(scaledPixels);
            }
        }
    }

    public Task ExportWebpAsync(PixelCanvas canvas, string filePath, int scale = 1, int quality = 100, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        var composite = canvas.GetCompositePixels();
        return ExportWebpAsync(composite, canvas.Width, canvas.Height, filePath, scale, quality, cancellationToken);
    }

    public async Task ExportWebpAsync(
        PixelColor[] pixels,
        int width,
        int height,
        string filePath,
        int scale = 1,
        int quality = 100,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path cannot be null or empty.", nameof(filePath));
        }

        ValidateDimensions(width, height, scale, pixels.Length);

        await WriteFileTransactionallyAsync(
            filePath,
            (fs, ct) => ExportWebpAsync(pixels, width, height, fs, scale, quality, ct),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task ExportWebpAsync(
        PixelColor[] pixels,
        int width,
        int height,
        Stream destinationStream,
        int scale = 1,
        int quality = 100,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        ArgumentNullException.ThrowIfNull(destinationStream);
        ValidateDimensions(width, height, scale, pixels.Length);
        int clampedQuality = Math.Clamp(quality, 1, 100);

        var (scaledPixels, scaledWidth, scaledHeight, isRented) = ApplyNearestNeighborScale(pixels, width, height, scale);
        try
        {
            int pixelCount = checked(scaledWidth * scaledHeight);
            using var encoded = EncodeToRasterData(scaledPixels.AsSpan(0, pixelCount), scaledWidth, scaledHeight, SKEncodedImageFormat.Webp, clampedQuality);
            await using var skStream = encoded.AsStream();
            await skStream.CopyToAsync(destinationStream, cancellationToken).ConfigureAwait(false);
            await destinationStream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (isRented)
            {
                ArrayPool<PixelColor>.Shared.Return(scaledPixels);
            }
        }
    }

    public async Task ExportGifAsync(PixelCanvas canvas, string filePath, int scale = 1, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path cannot be null or empty.", nameof(filePath));
        }
        if (scale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), "Scale must be at least 1.");
        }
        if (canvas.Frames.Count == 0)
        {
            throw new InvalidOperationException("Canvas has no frames to export.");
        }

        await WriteFileTransactionallyAsync(
            filePath,
            (fs, ct) => ExportGifAsync(canvas, fs, scale, ct),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task ExportGifAsync(PixelCanvas canvas, Stream destinationStream, int scale = 1, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(destinationStream);
        if (scale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), "Scale must be at least 1.");
        }
        if (canvas.Frames.Count == 0)
        {
            throw new InvalidOperationException("Canvas has no frames to export.");
        }

        var frames = new List<(PixelColor[] pixels, int width, int height, int durationMs)>(canvas.Frames.Count);
        for (int i = 0; i < canvas.Frames.Count; i++)
        {
            var pixels = canvas.GetFrameCompositePixels(i);
            frames.Add((pixels, canvas.Width, canvas.Height, canvas.Frames[i].DurationMs));
        }

        await GifEncoder.EncodeAsync(frames, destinationStream, scale, cancellationToken).ConfigureAwait(false);
    }

    public async Task ExportSpritesheetAsync(
        PixelCanvas canvas,
        string imagePath,
        string? jsonPath,
        SpritesheetSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            throw new ArgumentException("Image path cannot be null or empty.", nameof(imagePath));
        }
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.Scale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(settings.Scale), "Scale must be at least 1.");
        }
        if (settings.Padding < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(settings.Padding), "Padding cannot be negative.");
        }
        if (settings.Border < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(settings.Border), "Border cannot be negative.");
        }
        if (canvas.Frames.Count == 0)
        {
            throw new InvalidOperationException("Canvas has no frames to export.");
        }

        int frameCount = canvas.Frames.Count;
        int scale = settings.Scale;
        int padding = settings.Padding;
        int border = settings.Border;

        int columns;
        int rows;

        switch (settings.LayoutMode)
        {
            case SpritesheetLayoutMode.HorizontalStrip:
                columns = frameCount;
                rows = 1;
                break;
            case SpritesheetLayoutMode.VerticalStrip:
                columns = 1;
                rows = frameCount;
                break;
            case SpritesheetLayoutMode.Grid:
            default:
                columns = settings.Columns > 0
                    ? settings.Columns
                    : Math.Max(1, (int)Math.Ceiling(Math.Sqrt(frameCount)));
                rows = Math.Max(1, (int)Math.Ceiling((double)frameCount / columns));
                break;
        }

        int frameWidth;
        int frameHeight;
        int atlasWidth;
        int atlasHeight;
        int totalAtlasPixels;

        checked
        {
            frameWidth = canvas.Width * scale;
            frameHeight = canvas.Height * scale;
            atlasWidth = (2 * border) + (columns * frameWidth) + ((columns - 1) * padding);
            atlasHeight = (2 * border) + (rows * frameHeight) + ((rows - 1) * padding);
            totalAtlasPixels = atlasWidth * atlasHeight;
            _ = totalAtlasPixels * 4;
        }

        var atlasPixels = ArrayPool<PixelColor>.Shared.Rent(totalAtlasPixels);
        string? tmpImagePath = null;
        string? tmpJsonPath = null;

        try
        {
            Array.Clear(atlasPixels, 0, totalAtlasPixels);

            var frameList = new List<object>(frameCount);
            string prefix = Path.GetFileNameWithoutExtension(imagePath);
            if (string.IsNullOrWhiteSpace(prefix))
            {
                prefix = "frame";
            }

            for (int i = 0; i < frameCount; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int col = i % columns;
                int row = i / columns;
                int x = border + col * (frameWidth + padding);
                int y = border + row * (frameHeight + padding);

                var framePixels = canvas.GetFrameCompositePixels(i);

                for (int dy = 0; dy < frameHeight; dy++)
                {
                    int srcY = dy / scale;
                    int srcRowOffset = srcY * canvas.Width;
                    int destRowOffset = (y + dy) * atlasWidth;

                    for (int dx = 0; dx < frameWidth; dx++)
                    {
                        int srcX = dx / scale;
                        atlasPixels[destRowOffset + (x + dx)] = framePixels[srcRowOffset + srcX];
                    }
                }

                frameList.Add(new
                {
                    filename = $"{prefix}_{i}",
                    frame = new { x = x, y = y, w = frameWidth, h = frameHeight },
                    rotated = false,
                    trimmed = false,
                    spriteSourceSize = new { x = 0, y = 0, w = frameWidth, h = frameHeight },
                    sourceSize = new { w = frameWidth, h = frameHeight },
                    duration = canvas.Frames[i].DurationMs
                });
            }

            EnsureDirectoryExists(imagePath);
            tmpImagePath = $"{imagePath}.{Guid.NewGuid():N}.tmp";

            using (var encoded = EncodeToPngData(atlasPixels.AsSpan(0, totalAtlasPixels), atlasWidth, atlasHeight))
            await using (var fs = new FileStream(tmpImagePath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            await using (var skStream = encoded.AsStream())
            {
                await skStream.CopyToAsync(fs, cancellationToken).ConfigureAwait(false);
                await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            // Prepare Aseprite-compatible JSON metadata in a temp file before committing target files
            if (!string.IsNullOrWhiteSpace(jsonPath))
            {
                var tagList = new List<object>(canvas.Tags.Count);
                foreach (var tag in canvas.Tags)
                {
                    string direction = tag.LoopMode switch
                    {
                        AnimationLoopMode.Reverse => "reverse",
                        AnimationLoopMode.PingPong => "pingpong",
                        _ => "forward"
                    };

                    tagList.Add(new
                    {
                        name = tag.Name,
                        from = tag.FromFrame,
                        to = tag.ToFrame,
                        direction = direction
                    });
                }

                var metadata = new
                {
                    frames = frameList,
                    meta = new
                    {
                        app = "PixelForge",
                        version = AppVersionInfo.CurrentVersion,
                        image = Path.GetFileName(imagePath),
                        format = "RGBA8888",
                        size = new { w = atlasWidth, h = atlasHeight },
                        scale = scale.ToString(),
                        frameTags = tagList
                    }
                };

                EnsureDirectoryExists(jsonPath);
                tmpJsonPath = $"{jsonPath}.{Guid.NewGuid():N}.tmp";

                await using (var fs = new FileStream(tmpJsonPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
                {
                    await JsonSerializer.SerializeAsync(fs, metadata, SpritesheetJsonOptions, cancellationToken).ConfigureAwait(false);
                    await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            File.Move(tmpImagePath, imagePath, overwrite: true);
            tmpImagePath = null;

            if (tmpJsonPath != null && !string.IsNullOrWhiteSpace(jsonPath))
            {
                File.Move(tmpJsonPath, jsonPath, overwrite: true);
                tmpJsonPath = null;
            }
        }
        catch
        {
            CleanupTempFile(tmpImagePath);
            CleanupTempFile(tmpJsonPath);
            throw;
        }
        finally
        {
            ArrayPool<PixelColor>.Shared.Return(atlasPixels);
        }
    }

    public async Task ExportPngSequenceAsync(
        PixelCanvas canvas,
        string outputDirectory,
        string prefix,
        int scale = 1,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        if (string.IsNullOrWhiteSpace(outputDirectory))
        {
            throw new ArgumentException("Output directory cannot be null or empty.", nameof(outputDirectory));
        }
        if (scale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), "Scale must be at least 1.");
        }
        if (canvas.Frames.Count == 0)
        {
            throw new InvalidOperationException("Canvas has no frames to export.");
        }

        if (string.IsNullOrWhiteSpace(prefix))
        {
            prefix = "frame";
        }

        if (!Directory.Exists(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }

        for (int i = 0; i < canvas.Frames.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var framePixels = canvas.GetFrameCompositePixels(i);
            string fileName = $"{prefix}_{i:D3}.png";
            string filePath = Path.Combine(outputDirectory, fileName);
            await ExportPngAsync(framePixels, canvas.Width, canvas.Height, filePath, scale, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task WriteFileTransactionallyAsync(
        string filePath,
        Func<Stream, CancellationToken, Task> writeAction,
        CancellationToken cancellationToken)
    {
        EnsureDirectoryExists(filePath);
        string tempPath = $"{filePath}.{Guid.NewGuid():N}.tmp";

        try
        {
            await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await writeAction(fs, cancellationToken).ConfigureAwait(false);
                await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, filePath, overwrite: true);
        }
        catch
        {
            CleanupTempFile(tempPath);
            throw;
        }
    }

    private static void EnsureDirectoryExists(string filePath)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    private static void CleanupTempFile(string? tempPath)
    {
        if (!string.IsNullOrEmpty(tempPath) && File.Exists(tempPath))
        {
            try
            {
                File.Delete(tempPath);
            }
            catch
            {
                // Ignore cleanup errors
            }
        }
    }

    private static SKData EncodeToPngData(ReadOnlySpan<PixelColor> pixels, int scaledWidth, int scaledHeight)
        => EncodeToRasterData(pixels, scaledWidth, scaledHeight, SKEncodedImageFormat.Png, 100);

    private static SKData EncodeToRasterData(
        ReadOnlySpan<PixelColor> pixels,
        int scaledWidth,
        int scaledHeight,
        SKEncodedImageFormat format,
        int quality)
    {
        var info = new SKImageInfo(scaledWidth, scaledHeight, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        ReadOnlySpan<byte> byteSpan = MemoryMarshal.AsBytes(pixels);

        using var data = SKData.CreateCopy(byteSpan);
        using var image = SKImage.FromPixels(info, data);
        if (image == null)
        {
            throw new InvalidOperationException("Failed to create Skia image from pixel buffer.");
        }

        var encoded = image.Encode(format, quality);
        if (encoded == null)
        {
            throw new InvalidOperationException($"Failed to encode image to {format}.");
        }

        return encoded;
    }

    private static void FlattenOntoOpaqueBackground(
        ReadOnlySpan<PixelColor> source,
        Span<PixelColor> destination,
        PixelColor background)
    {
        for (int i = 0; i < source.Length; i++)
        {
            PixelColor src = source[i];
            if (src.A == 255)
            {
                destination[i] = src;
            }
            else if (src.A == 0)
            {
                destination[i] = new PixelColor(background.R, background.G, background.B, 255);
            }
            else
            {
                int invA = 255 - src.A;
                byte r = (byte)((src.R * src.A + background.R * invA + 127) / 255);
                byte g = (byte)((src.G * src.A + background.G * invA + 127) / 255);
                byte b = (byte)((src.B * src.A + background.B * invA + 127) / 255);
                destination[i] = new PixelColor(r, g, b, 255);
            }
        }
    }

    private static SKData? TryEncodeToBmpData(ReadOnlySpan<PixelColor> pixels, int scaledWidth, int scaledHeight)
    {
        var info = new SKImageInfo(scaledWidth, scaledHeight, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        ReadOnlySpan<byte> byteSpan = MemoryMarshal.AsBytes(pixels);

        using var data = SKData.CreateCopy(byteSpan);
        using var image = SKImage.FromPixels(info, data);
        if (image == null)
        {
            return null;
        }

        try
        {
            return image.Encode(SKEncodedImageFormat.Bmp, 100);
        }
        catch
        {
            return null;
        }
    }

    private static (PixelColor[] Pixels, int Width, int Height, bool IsRented) ApplyNearestNeighborScale(
        PixelColor[] source, int width, int height, int scale)
    {
        if (scale == 1)
        {
            return (source, width, height, false);
        }

        int scaledWidth;
        int scaledHeight;
        int totalScaledPixels;
        checked
        {
            scaledWidth = width * scale;
            scaledHeight = height * scale;
            totalScaledPixels = scaledWidth * scaledHeight;
        }

        var scaledPixels = ArrayPool<PixelColor>.Shared.Rent(totalScaledPixels);

        for (int y = 0; y < scaledHeight; y++)
        {
            int srcY = y / scale;
            int srcRowOffset = srcY * width;
            int dstRowOffset = y * scaledWidth;

            for (int x = 0; x < scaledWidth; x++)
            {
                int srcX = x / scale;
                scaledPixels[dstRowOffset + x] = source[srcRowOffset + srcX];
            }
        }

        return (scaledPixels, scaledWidth, scaledHeight, true);
    }

    private static async Task WriteLosslessBmpAsync(
        Stream destination, PixelColor[] pixels, int width, int height, CancellationToken cancellationToken)
    {
        const int bytesPerPixel = 4;
        const int fileHeaderSize = 14;
        const int infoHeaderSize = 40;
        const int totalHeaderSize = fileHeaderSize + infoHeaderSize;

        int rowBytes;
        int imageSize;
        int fileSize;
        checked
        {
            rowBytes = width * bytesPerPixel;
            imageSize = rowBytes * height;
            fileSize = totalHeaderSize + imageSize;
        }

        byte[] header = ArrayPool<byte>.Shared.Rent(totalHeaderSize);
        byte[] rowBuffer = ArrayPool<byte>.Shared.Rent(rowBytes);

        try
        {
            WriteBmpHeader(header.AsSpan(0, totalHeaderSize), fileSize, totalHeaderSize, infoHeaderSize, width, height, imageSize);
            await destination.WriteAsync(header.AsMemory(0, totalHeaderSize), cancellationToken).ConfigureAwait(false);

            // Standard BMP rows are bottom-up
            for (int y = height - 1; y >= 0; y--)
            {
                cancellationToken.ThrowIfCancellationRequested();
                FillBmpRow(pixels, width, y, rowBuffer);
                await destination.WriteAsync(rowBuffer.AsMemory(0, rowBytes), cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rowBuffer);
            ArrayPool<byte>.Shared.Return(header);
        }
    }

    private static void WriteBmpHeader(
        Span<byte> header,
        int fileSize,
        int pixelDataOffset,
        int infoHeaderSize,
        int width,
        int height,
        int imageSize)
    {
        header.Clear();

        // BITMAPFILEHEADER
        header[0] = 0x42; // 'B'
        header[1] = 0x4D; // 'M'
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(2, 4), fileSize);
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(10, 4), pixelDataOffset);

        // BITMAPINFOHEADER
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(14, 4), infoHeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(18, 4), width);
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(22, 4), height); // positive = bottom-up
        BinaryPrimitives.WriteInt16LittleEndian(header.Slice(26, 2), 1); // Planes
        BinaryPrimitives.WriteInt16LittleEndian(header.Slice(28, 2), 32); // Bits per pixel (BGRA)
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(30, 4), 0); // BI_RGB (uncompressed)
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(34, 4), imageSize);
    }

    private static void FillBmpRow(PixelColor[] pixels, int width, int rowY, byte[] rowBuffer)
    {
        int srcRowOffset = rowY * width;
        for (int x = 0; x < width; x++)
        {
            var color = pixels[srcRowOffset + x];
            int offset = x * 4;
            rowBuffer[offset] = color.B;
            rowBuffer[offset + 1] = color.G;
            rowBuffer[offset + 2] = color.R;
            rowBuffer[offset + 3] = color.A;
        }
    }

    private static void ValidateDimensions(int width, int height, int scale, int pixelCount)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Width must be greater than zero.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Height must be greater than zero.");
        }

        if (scale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), "Scale must be at least 1.");
        }

        long expectedPixelsLong = (long)width * height;
        if (expectedPixelsLong > int.MaxValue || pixelCount != (int)expectedPixelsLong)
        {
            throw new ArgumentException($"Pixel count ({pixelCount}) does not match dimensions ({width}x{height} = {expectedPixelsLong}).");
        }

        checked
        {
            int scaledWidth = width * scale;
            int scaledHeight = height * scale;
            int scaledPixels = scaledWidth * scaledHeight;
            _ = scaledPixels * 4;
        }
    }
}
