using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using PixelForge.Core.Models;

namespace PixelForge.App.Services;

/// <summary>
/// Implements pixel buffer clipboard operations supporting both in-memory cache and OS clipboard integration.
/// </summary>
public class ClipboardService : IClipboardService
{
    private const int MaxClipboardDimension = 16384;
    private const int MaxClipboardByteCount = 256 * 1024 * 1024;
    private const string MagicHeader = "PixelForgePixels_v1";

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
        // Try OS clipboard first
        try
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime)
            {
                string? text = await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    var clipboard = GetActiveClipboard();
                    return clipboard != null
                        ? await clipboard.GetTextAsync().ConfigureAwait(false)
                        : null;
                }).ConfigureAwait(false);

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
                string? text = await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    var clipboard = GetActiveClipboard();
                    return clipboard != null
                        ? await clipboard.GetTextAsync().ConfigureAwait(false)
                        : null;
                }).ConfigureAwait(false);

                return text != null && text.Contains(MagicHeader, StringComparison.Ordinal);
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogWarn("Clipboard", $"Failed to inspect OS clipboard: {ex.Message}");
        }

        return false;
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
