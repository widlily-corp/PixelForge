using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using PixelForge.Core.Models;
using PixelForge.Core.Services;
using SkiaSharp;

namespace PixelForge.App.Services;

/// <summary>
/// Implements pixel buffer clipboard operations supporting both in-memory cache and OS clipboard integration.
/// </summary>
public class ClipboardService : IClipboardService
{
    private const int MaxClipboardDimension = 16384;
    private const int MaxClipboardByteCount = 256 * 1024 * 1024;
    private const string MagicHeader = "PixelForgePixels_v1";

    private static readonly string[] PreferredImageFormats =
    [
        "PNG",
        "image/png",
        "image/webp",
        "image/bmp",
        "Bitmap",
        "DeviceIndependentBitmap",
        "CF_DIB",
        "image/jpeg"
    ];

    private static readonly JsonSerializerOptions s_jsonOptions = new();

    private readonly object _memoryLock = new();
    private PixelColor[]? _memoryBuffer;
    private int _memoryWidth;
    private int _memoryHeight;

    private class ClipboardPayload
    {
        [JsonPropertyName("magic")]
        public string Magic { get; set; } = MagicHeader;

        [JsonPropertyName("width")]
        public int Width { get; set; }

        [JsonPropertyName("height")]
        public int Height { get; set; }

        [JsonPropertyName("pixelsBase64")]
        public string PixelsBase64 { get; set; } = string.Empty;
    }

    public async Task SetPixelsAsync(PixelColor[] pixels, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (width <= 0 || height <= 0 || width > MaxClipboardDimension || height > MaxClipboardDimension)
        {
            throw new ArgumentException("Invalid pixel dimensions.");
        }

        long expectedPixels = (long)width * height;
        if (pixels.Length != expectedPixels)
        {
            throw new ArgumentException("Invalid pixel buffer length for given dimensions.");
        }

        // Store copy in memory buffer
        var copy = new PixelColor[pixels.Length];
        Array.Copy(pixels, copy, pixels.Length);
        lock (_memoryLock)
        {
            _memoryBuffer = copy;
            _memoryWidth = width;
            _memoryHeight = height;
        }

        // Try syncing to system clipboard via text payload (without intermediate .ToArray())
        try
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime)
            {
                var payload = new ClipboardPayload
                {
                    Width = width,
                    Height = height,
                    PixelsBase64 = Convert.ToBase64String(MemoryMarshal.AsBytes(pixels.AsSpan()))
                };

                string json = JsonSerializer.Serialize(payload, s_jsonOptions);
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    var clipboard = GetActiveClipboard();
                    if (clipboard != null)
                    {
                        await clipboard.SetTextAsync(json).ConfigureAwait(false);
                    }
                }).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogWarn("Clipboard", $"Failed to write pixel buffer to OS clipboard: {ex.Message}");
        }
    }

    public async Task<(PixelColor[] Pixels, int Width, int Height)?> GetPixelsAsync()
    {
        // Try OS clipboard first (PixelForge JSON payload, then native OS bitmap/PNG formats)
        try
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime)
            {
                var osResult = await Dispatcher.UIThread.InvokeAsync(ReadFromOsClipboardAsync).ConfigureAwait(false);
                if (osResult != null)
                {
                    return osResult;
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogWarn("Clipboard", $"Failed to read pixel buffer from OS clipboard: {ex.Message}");
        }

        lock (_memoryLock)
        {
            if (_memoryBuffer != null && _memoryWidth > 0 && _memoryHeight > 0)
            {
                var copy = new PixelColor[_memoryBuffer.Length];
                Array.Copy(_memoryBuffer, copy, _memoryBuffer.Length);
                return (copy, _memoryWidth, _memoryHeight);
            }
        }

        return null;
    }

    public async Task<bool> HasPixelsAsync()
    {
        lock (_memoryLock)
        {
            if (_memoryBuffer != null && _memoryBuffer.Length > 0)
            {
                return true;
            }
        }

        try
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime)
            {
                return await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    var clipboard = GetActiveClipboard();
                    if (clipboard == null)
                    {
                        return false;
                    }

                    string? text = await clipboard.GetTextAsync().ConfigureAwait(false);
                    if (text != null && text.Contains(MagicHeader, StringComparison.Ordinal))
                    {
                        return true;
                    }

                    string[]? formats = await clipboard.GetFormatsAsync().ConfigureAwait(false);
                    return FindMatchingImageFormat(formats) != null;
                }).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogWarn("Clipboard", $"Failed to inspect OS clipboard: {ex.Message}");
        }

        return false;
    }

    private static async Task<(PixelColor[] Pixels, int Width, int Height)?> ReadFromOsClipboardAsync()
    {
        var clipboard = GetActiveClipboard();
        if (clipboard == null)
        {
            return null;
        }

        string? text = await clipboard.GetTextAsync().ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(text) && text.Contains(MagicHeader, StringComparison.Ordinal))
        {
            var payload = JsonSerializer.Deserialize<ClipboardPayload>(text, s_jsonOptions);
            if (payload != null &&
                string.Equals(payload.Magic, MagicHeader, StringComparison.Ordinal) &&
                payload.Width > 0 &&
                payload.Height > 0 &&
                payload.Width <= MaxClipboardDimension &&
                payload.Height <= MaxClipboardDimension &&
                !string.IsNullOrEmpty(payload.PixelsBase64))
            {
                int expectedByteCount = checked(payload.Width * payload.Height * 4);
                if (expectedByteCount <= MaxClipboardByteCount)
                {
                    byte[] rawBytes = Convert.FromBase64String(payload.PixelsBase64);
                    if (rawBytes.Length == expectedByteCount)
                    {
                        var pixels = new PixelColor[checked(payload.Width * payload.Height)];
                        MemoryMarshal.Cast<byte, PixelColor>(rawBytes).CopyTo(pixels);
                        return (pixels, payload.Width, payload.Height);
                    }
                }
            }
        }

        string[]? formats = await clipboard.GetFormatsAsync().ConfigureAwait(false);
        string? imageFormat = FindMatchingImageFormat(formats);
        if (imageFormat == null)
        {
            return null;
        }

        object? rawData = await clipboard.GetDataAsync(imageFormat).ConfigureAwait(false);
        byte[]? imageBytes = ExtractBytes(rawData);
        if (imageBytes == null || imageBytes.Length == 0)
        {
            return null;
        }

        return DecodeClipboardImageBytes(imageBytes, imageFormat);
    }

    internal static (PixelColor[] Pixels, int Width, int Height)? DecodeClipboardImageBytes(byte[] rawBytes, string? formatName = null)
    {
        if (rawBytes.Length == 0)
        {
            return null;
        }

        byte[] decodableBytes = rawBytes;
        if ((string.Equals(formatName, "DeviceIndependentBitmap", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(formatName, "CF_DIB", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(formatName, "Bitmap", StringComparison.OrdinalIgnoreCase)) &&
            !HasBmpSignature(rawBytes))
        {
            var wrapped = TryWrapDibAsBmp(rawBytes);
            if (wrapped != null)
            {
                decodableBytes = wrapped;
            }
        }

        using var ms = new MemoryStream(decodableBytes, writable: false);
        using var codec = SKCodec.Create(ms);
        if (codec == null || codec.Info.Width <= 0 || codec.Info.Height <= 0)
        {
            return null;
        }

        var importService = new ImageImportService();
        ImageImportOptions? options = null;
        if (codec.Info.Width > ImageImportService.MaxCanvasDimension || codec.Info.Height > ImageImportService.MaxCanvasDimension)
        {
            var (fitW, fitH) = ImageImportService.ComputeFitDimensions(
                codec.Info.Width,
                codec.Info.Height,
                ImageImportService.MaxCanvasDimension);
            options = new ImageImportOptions(fitW, fitH, ImageImportScaleMode.NearestNeighbor);
        }

        ms.Position = 0;
        var decoded = importService.DecodeFromStream(ms, ".png", options);
        return (decoded.Pixels, decoded.Width, decoded.Height);
    }

    private static string? FindMatchingImageFormat(string[]? formats)
    {
        if (formats == null || formats.Length == 0)
        {
            return null;
        }

        foreach (var preferred in PreferredImageFormats)
        {
            foreach (var available in formats)
            {
                if (string.Equals(available, preferred, StringComparison.OrdinalIgnoreCase))
                {
                    return available;
                }
            }
        }

        return null;
    }

    private static byte[]? ExtractBytes(object? rawData)
    {
        switch (rawData)
        {
            case byte[] bytes:
                return bytes;
            case Stream stream:
            {
                if (stream.CanSeek)
                {
                    stream.Position = 0;
                }

                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                return ms.ToArray();
            }
            default:
                return null;
        }
    }

    private static bool HasBmpSignature(byte[] data)
        => data.Length >= 2 && data[0] == (byte)'B' && data[1] == (byte)'M';

    internal static byte[]? TryWrapDibAsBmp(byte[] dibBytes)
    {
        if (dibBytes.Length < 40)
        {
            return null;
        }

        uint headerSize = BinaryPrimitives.ReadUInt32LittleEndian(dibBytes.AsSpan(0, 4));
        if (headerSize < 40 || headerSize > dibBytes.Length)
        {
            return null;
        }

        ushort bitCount = BinaryPrimitives.ReadUInt16LittleEndian(dibBytes.AsSpan(14, 2));
        uint compression = BinaryPrimitives.ReadUInt32LittleEndian(dibBytes.AsSpan(16, 4));
        uint colorsUsed = BinaryPrimitives.ReadUInt32LittleEndian(dibBytes.AsSpan(32, 4));

        uint colorTableEntries = colorsUsed;
        if (colorTableEntries == 0 && bitCount <= 8)
        {
            colorTableEntries = 1u << bitCount;
        }

        // BI_BITFIELDS (compression == 3) appends 3 DWORD color masks after a 40-byte BITMAPINFOHEADER
        uint maskBytes = (headerSize == 40 && compression == 3) ? 12u : 0u;
        uint dataOffset = 14u + headerSize + maskBytes + (colorTableEntries * 4u);
        uint totalSize = checked(14u + (uint)dibBytes.Length);

        var bmp = new byte[totalSize];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(2, 4), totalSize);
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(10, 4), dataOffset);
        dibBytes.CopyTo(bmp.AsSpan(14));
        return bmp;
    }

    private static IClipboard? GetActiveClipboard()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            return null;
        }

        var activeWindow = desktop.Windows.LastOrDefault(w => w.IsActive)
            ?? desktop.Windows.LastOrDefault(w => w.IsVisible)
            ?? desktop.MainWindow;

        return activeWindow?.Clipboard;
    }
}
