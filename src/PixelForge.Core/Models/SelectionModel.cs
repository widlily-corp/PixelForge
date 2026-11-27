using CommunityToolkit.Mvvm.ComponentModel;
using PixelForge.Core.History;
using SkiaSharp;

namespace PixelForge.Core.Models;

/// <summary>
/// Represents a rectangular selection and floating pixel buffer on the canvas.
/// </summary>
public partial class SelectionModel : ObservableObject
{
    private SKRectI _bounds;
    private PixelColor[] _pixels = Array.Empty<PixelColor>();
    private bool[]? _mask;
    private bool _isActive;
    private bool _isFloating;
    private int _offsetX;
    private int _offsetY;

    public SKRectI Bounds
    {
        get => _bounds;
        set => SetProperty(ref _bounds, value);
    }

    public PixelColor[] Pixels
    {
        get => _pixels;
        set => SetProperty(ref _pixels, value);
    }

    /// <summary>
    /// Optional per-pixel selection mask aligned with <see cref="Bounds"/> (<c>Width * Height</c> entries).
    /// When <c>null</c>, every pixel inside <see cref="Bounds"/> is selected.
    /// </summary>
    public bool[]? Mask
    {
        get => _mask;
        set => SetProperty(ref _mask, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public bool IsFloating
    {
        get => _isFloating;
        set => SetProperty(ref _isFloating, value);
    }

    public int OffsetX
    {
        get => _offsetX;
        set => SetProperty(ref _offsetX, value);
    }

    public int OffsetY
    {
        get => _offsetY;
        set => SetProperty(ref _offsetY, value);
    }

    /// <summary>
    /// Sets an active selection rectangle and optionally populates its pixel buffer and selection mask.
    /// Resets the selection when width or height is less than or equal to zero.
    /// </summary>
    public void Select(SKRectI bounds, PixelColor[]? pixels = null, bool[]? mask = null)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            Clear();
            return;
        }

        int expectedLength = bounds.Width * bounds.Height;
        if (pixels != null && pixels.Length != expectedLength)
        {
            throw new ArgumentException(
                $"Pixel array length ({pixels.Length}) does not match selection dimensions ({bounds.Width}x{bounds.Height} = {expectedLength}).",
                nameof(pixels));
        }

        if (mask != null && mask.Length != expectedLength)
        {
            throw new ArgumentException(
                $"Mask array length ({mask.Length}) does not match selection dimensions ({bounds.Width}x{bounds.Height} = {expectedLength}).",
                nameof(mask));
        }

        Bounds = bounds;
        Pixels = pixels ?? new PixelColor[expectedLength];
        Mask = mask;
        IsActive = true;
        IsFloating = false;
        OffsetX = 0;
        OffsetY = 0;
    }

    /// <summary>
    /// Lifts selected pixels from the given layer, making the selection floating.
    /// </summary>
    public void Lift(Layer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        if (!IsActive || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        int w = Bounds.Width;
        int h = Bounds.Height;
        int total = w * h;
        var capturedPixels = new PixelColor[total];
        bool hasMask = Mask != null && Mask.Length == total;

        for (int y = 0; y < h; y++)
        {
            int srcY = Bounds.Top + y;
            int rowOffset = y * w;
            for (int x = 0; x < w; x++)
            {
                int idx = rowOffset + x;
                if (hasMask && !Mask![idx])
                {
                    continue;
                }

                int srcX = Bounds.Left + x;
                capturedPixels[idx] = layer.GetPixel(srcX, srcY);
                layer.SetPixel(srcX, srcY, PixelColor.Transparent);
            }
        }

        Pixels = capturedPixels;
        IsFloating = true;
        OffsetX = 0;
        OffsetY = 0;
        layer.Invalidate();
    }

    /// <summary>
    /// Stamps floating selection pixels back onto the specified layer.
    /// </summary>
    public void Stamp(Layer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        int w = Bounds.Width;
        int h = Bounds.Height;
        if (!IsActive || w <= 0 || h <= 0 || Pixels.Length != w * h)
        {
            return;
        }

        int total = w * h;
        bool hasMask = Mask != null && Mask.Length == total;
        int destStartX = Bounds.Left + OffsetX;
        int destStartY = Bounds.Top + OffsetY;

        for (int y = 0; y < h; y++)
        {
            int dstY = destStartY + y;
            int rowOffset = y * w;
            for (int x = 0; x < w; x++)
            {
                int idx = rowOffset + x;
                if (hasMask && !Mask![idx])
                {
                    continue;
                }

                int dstX = destStartX + x;
                var color = Pixels[idx];
                if (color.A > 0)
                {
                    layer.SetPixel(dstX, dstY, color);
                }
            }
        }

        IsFloating = false;
        OffsetX = 0;
        OffsetY = 0;
        layer.Invalidate();
    }

    /// <summary>
    /// Clears the selection state.
    /// </summary>
    public void Clear()
    {
        Bounds = SKRectI.Empty;
        Pixels = Array.Empty<PixelColor>();
        Mask = null;
        IsActive = false;
        IsFloating = false;
        OffsetX = 0;
        OffsetY = 0;
    }

    /// <summary>
    /// Checks whether the point is within the current selection bounds and optional mask (including floating offset).
    /// </summary>
    public bool Contains(int x, int y)
    {
        if (!IsActive || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return false;
        }

        int originX = IsFloating ? Bounds.Left + OffsetX : Bounds.Left;
        int originY = IsFloating ? Bounds.Top + OffsetY : Bounds.Top;
        int localX = x - originX;
        int localY = y - originY;

        if ((uint)localX >= (uint)Bounds.Width || (uint)localY >= (uint)Bounds.Height)
        {
            return false;
        }

        if (Mask != null && Mask.Length == Bounds.Width * Bounds.Height)
        {
            return Mask[localY * Bounds.Width + localX];
        }

        return true;
    }

    /// <summary>
    /// Flips the floating selection pixel buffer (and mask if present) horizontally or vertically.
    /// </summary>
    public void Flip(FlipDirection direction)
    {
        int w = Bounds.Width;
        int h = Bounds.Height;
        if (!IsFloating || w <= 0 || h <= 0 || Pixels.Length != w * h)
        {
            return;
        }

        Pixels = FlipGrid(Pixels, w, h, direction);
        if (Mask != null && Mask.Length == w * h)
        {
            Mask = FlipGrid(Mask, w, h, direction);
        }
    }

    /// <summary>
    /// Rotates the floating selection pixel buffer (and mask if present) by 90 CW, 90 CCW, or 180 degrees, updating bounds dimensions.
    /// </summary>
    public void Rotate(RotationAngle angle)
    {
        int w = Bounds.Width;
        int h = Bounds.Height;
        if (!IsFloating || w <= 0 || h <= 0 || Pixels.Length != w * h)
        {
            return;
        }

        var (newW, newH, rotatedPixels) = RotateGrid(Pixels, w, h, angle);
        Pixels = rotatedPixels;

        if (Mask != null && Mask.Length == w * h)
        {
            var (_, _, rotatedMask) = RotateGrid(Mask, w, h, angle);
            Mask = rotatedMask;
        }

        if (newW != w || newH != h)
        {
            Bounds = new SKRectI(Bounds.Left, Bounds.Top, Bounds.Left + newW, Bounds.Top + newH);
        }
    }

    internal static T[] FlipGrid<T>(T[] source, int w, int h, FlipDirection direction)
    {
        var result = new T[w * h];
        for (int y = 0; y < h; y++)
        {
            int srcY = direction == FlipDirection.Vertical ? (h - 1 - y) : y;
            int dstRow = y * w;
            int srcRow = srcY * w;
            for (int x = 0; x < w; x++)
            {
                int srcX = direction == FlipDirection.Horizontal ? (w - 1 - x) : x;
                result[dstRow + x] = source[srcRow + srcX];
            }
        }
        return result;
    }

    internal static (int NewWidth, int NewHeight, T[] Buffer) RotateGrid<T>(T[] source, int w, int h, RotationAngle angle)
    {
        if (angle == RotationAngle.Rotate180)
        {
            var rotated180 = new T[w * h];
            for (int y = 0; y < h; y++)
            {
                int srcRow = (h - 1 - y) * w;
                int dstRow = y * w;
                for (int x = 0; x < w; x++)
                {
                    rotated180[dstRow + x] = source[srcRow + (w - 1 - x)];
                }
            }
            return (w, h, rotated180);
        }

        int newW = h;
        int newH = w;
        var rotated = new T[newW * newH];

        for (int ny = 0; ny < newH; ny++)
        {
            int dstRow = ny * newW;
            for (int nx = 0; nx < newW; nx++)
            {
                int srcX = angle == RotationAngle.Rotate90CW ? ny : (w - 1 - ny);
                int srcY = angle == RotationAngle.Rotate90CW ? (h - 1 - nx) : nx;
                rotated[dstRow + nx] = source[srcY * w + srcX];
            }
        }

        return (newW, newH, rotated);
    }
}
