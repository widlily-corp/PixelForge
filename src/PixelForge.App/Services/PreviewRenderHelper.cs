using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using PixelForge.Core.Models;

namespace PixelForge.App.Services;

/// <summary>
/// Shared rendering utilities for preview viewports and timeline thumbnails,
/// providing theme-aware checkerboard brushes, WriteableBitmap lifecycle management,
/// and unsafe premultiplied BGRA pixel blitting.
/// </summary>
public static class PreviewRenderHelper
{
    private static readonly IBrush DefaultCheckerLight = new SolidColorBrush(Color.Parse("#2A2E40"));
    private static readonly IBrush DefaultCheckerDark = new SolidColorBrush(Color.Parse("#1F2332"));

    /// <summary>
    /// Resolves a themed brush from the given control or application resources using the active theme variant.
    /// </summary>
    public static IBrush ResolveBrush(Control? control, string resourceKey, IBrush defaultBrush)
        => ResolveBrush(control, resourceKey, null, defaultBrush);

    /// <summary>
    /// Resolves a themed brush from primary/fallback resource keys using the active theme variant.
    /// </summary>
    public static IBrush ResolveBrush(Control? control, string primaryKey, string? fallbackKey, IBrush defaultBrush)
    {
        ThemeVariant? theme = control?.ActualThemeVariant ?? Application.Current?.ActualThemeVariant;

        if (TryFindBrush(control, primaryKey, theme, out var brush))
        {
            return brush;
        }

        if (!string.IsNullOrEmpty(fallbackKey) && TryFindBrush(control, fallbackKey, theme, out brush))
        {
            return brush;
        }

        if (TryFindBrush(Application.Current, primaryKey, theme, out brush))
        {
            return brush;
        }

        if (!string.IsNullOrEmpty(fallbackKey) && TryFindBrush(Application.Current, fallbackKey, theme, out brush))
        {
            return brush;
        }

        return defaultBrush;
    }

    private static bool TryFindBrush(IResourceHost? host, string key, ThemeVariant? theme, out IBrush brush)
    {
        if (host != null && host.TryFindResource(key, theme, out var res) && res is IBrush found)
        {
            brush = found;
            return true;
        }

        brush = DefaultCheckerLight;
        return false;
    }

    /// <summary>
    /// Creates a single tiled <see cref="DrawingBrush"/> checkerboard using theme checkerboard colors.
    /// </summary>
    public static DrawingBrush CreateCheckerboardBrush(Control? themeHost, double cellSize = 8)
    {
        double size = Math.Max(1.0, cellSize);
        double tileSize = size * 2.0;

        IBrush lightBrush = ResolveBrush(themeHost, "CheckerboardLightBrush", "CheckerLightBrush", DefaultCheckerLight);
        IBrush darkBrush = ResolveBrush(themeHost, "CheckerboardDarkBrush", "CheckerDarkBrush", DefaultCheckerDark);

        var lightGeometry = new GeometryGroup();
        lightGeometry.Children.Add(new RectangleGeometry(new Rect(0, 0, size, size)));
        lightGeometry.Children.Add(new RectangleGeometry(new Rect(size, size, size, size)));

        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing
        {
            Brush = darkBrush,
            Geometry = new RectangleGeometry(new Rect(0, 0, tileSize, tileSize))
        });
        drawing.Children.Add(new GeometryDrawing
        {
            Brush = lightBrush,
            Geometry = lightGeometry
        });

        return new DrawingBrush(drawing)
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.None,
            DestinationRect = new RelativeRect(0, 0, tileSize, tileSize, RelativeUnit.Absolute)
        };
    }

    /// <summary>
    /// Ensures <paramref name="bitmap"/> matches the requested dimensions, disposing any replaced instance.
    /// </summary>
    public static bool EnsureBitmap(ref WriteableBitmap? bitmap, int width, int height, Image? targetImage = null)
    {
        if (width <= 0 || height <= 0)
        {
            DisposeBitmap(ref bitmap, targetImage);
            return false;
        }

        if (bitmap != null && bitmap.PixelSize.Width == width && bitmap.PixelSize.Height == height)
        {
            if (targetImage != null && !ReferenceEquals(targetImage.Source, bitmap))
            {
                targetImage.Source = bitmap;
            }
            return true;
        }

        var old = bitmap;
        var next = new WriteableBitmap(
            new PixelSize(width, height),
            new Vector(96, 96),
            PixelFormat.Bgra8888,
            AlphaFormat.Premul);

        bitmap = next;
        if (targetImage != null)
        {
            targetImage.Source = next;
        }

        old?.Dispose();
        return true;
    }

    /// <summary>
    /// Clears <paramref name="targetImage"/> and disposes <paramref name="bitmap"/>.
    /// </summary>
    public static void DisposeBitmap(ref WriteableBitmap? bitmap, Image? targetImage = null)
    {
        if (targetImage != null)
        {
            targetImage.Source = null;
        }

        var old = bitmap;
        bitmap = null;
        old?.Dispose();
    }

    /// <summary>
    /// Composites a canvas (or a specific frame) and copies premultiplied BGRA pixels into a <see cref="WriteableBitmap"/>.
    /// </summary>
    public static bool RenderComposite(
        PixelCanvas? canvas,
        int? frameIndex,
        ref WriteableBitmap? bitmap,
        ref PixelColor[]? buffer,
        Image? targetImage = null)
    {
        if (canvas == null || canvas.Width <= 0 || canvas.Height <= 0)
        {
            return false;
        }

        int width = canvas.Width;
        int height = canvas.Height;

        if (frameIndex.HasValue && (frameIndex.Value < 0 || frameIndex.Value >= canvas.Frames.Count))
        {
            return false;
        }

        if (!EnsureBitmap(ref bitmap, width, height, targetImage) || bitmap == null)
        {
            return false;
        }

        int needed = width * height;
        if (buffer == null || buffer.Length != needed)
        {
            buffer = new PixelColor[needed];
        }

        buffer = frameIndex.HasValue
            ? canvas.GetFrameCompositePixels(frameIndex.Value, buffer)
            : canvas.GetCompositePixels(buffer);

        CopyPremultipliedBgra(bitmap, buffer, width, height);
        targetImage?.InvalidateVisual();
        return true;
    }

    /// <summary>
    /// Writes RGBA <see cref="PixelColor"/> data into a <see cref="WriteableBitmap"/> using premultiplied BGRA8888 layout.
    /// </summary>
    public static unsafe void CopyPremultipliedBgra(WriteableBitmap bitmap, PixelColor[] pixels, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        ArgumentNullException.ThrowIfNull(pixels);

        int total = width * height;
        if (total <= 0 || pixels.Length < total)
        {
            return;
        }

        using var locked = bitmap.Lock();
        byte* basePtr = (byte*)locked.Address.ToPointer();
        int rowBytes = locked.RowBytes;
        int expectedRowBytes = width * 4;

        if (rowBytes == expectedRowBytes)
        {
            for (int i = 0; i < total; i++)
            {
                var c = pixels[i];
                int offset = i * 4;
                if (c.A == 255)
                {
                    basePtr[offset + 0] = c.B;
                    basePtr[offset + 1] = c.G;
                    basePtr[offset + 2] = c.R;
                    basePtr[offset + 3] = 255;
                }
                else if (c.A == 0)
                {
                    basePtr[offset + 0] = 0;
                    basePtr[offset + 1] = 0;
                    basePtr[offset + 2] = 0;
                    basePtr[offset + 3] = 0;
                }
                else
                {
                    basePtr[offset + 0] = (byte)((c.B * c.A + 127) / 255);
                    basePtr[offset + 1] = (byte)((c.G * c.A + 127) / 255);
                    basePtr[offset + 2] = (byte)((c.R * c.A + 127) / 255);
                    basePtr[offset + 3] = c.A;
                }
            }
            return;
        }

        for (int y = 0; y < height; y++)
        {
            byte* rowPtr = basePtr + y * rowBytes;
            int srcRowStart = y * width;
            for (int x = 0; x < width; x++)
            {
                var c = pixels[srcRowStart + x];
                int offset = x * 4;
                if (c.A == 255)
                {
                    rowPtr[offset + 0] = c.B;
                    rowPtr[offset + 1] = c.G;
                    rowPtr[offset + 2] = c.R;
                    rowPtr[offset + 3] = 255;
                }
                else if (c.A == 0)
                {
                    rowPtr[offset + 0] = 0;
                    rowPtr[offset + 1] = 0;
                    rowPtr[offset + 2] = 0;
                    rowPtr[offset + 3] = 0;
                }
                else
                {
                    rowPtr[offset + 0] = (byte)((c.B * c.A + 127) / 255);
                    rowPtr[offset + 1] = (byte)((c.G * c.A + 127) / 255);
                    rowPtr[offset + 2] = (byte)((c.R * c.A + 127) / 255);
                    rowPtr[offset + 3] = c.A;
                }
            }
        }
    }
}
