using PixelForge.Core.Models;
using SkiaSharp;

namespace PixelForge.Core.History;

/// <summary>
/// Supported rotation angles for layers, selection, and canvas.
/// </summary>
public enum RotationAngle
{
    Rotate90CW,
    Rotate90CCW,
    Rotate180
}

/// <summary>
/// Reversible command that rotates a layer's contents (or active selection) by 90 CW, 90 CCW, or 180 degrees.
/// </summary>
public class RotateLayerCommand : IUndoableCommand
{
    private readonly Layer _layer;
    private readonly RotationAngle _angle;
    private readonly PixelColor[] _oldPixels;
    private readonly PixelColor[] _newPixels;
    private readonly Action? _onRotated;
    private readonly RotateFloatingSelectionCommand? _floatingCommand;

    public string Description => _floatingCommand != null
        ? _floatingCommand.Description
        : $"Rotate {_layer.Name} {_angle switch
        {
            RotationAngle.Rotate90CW => "90° CW",
            RotationAngle.Rotate90CCW => "90° CCW",
            RotationAngle.Rotate180 => "180°",
            _ => ""
        }}";

    public RotateLayerCommand(Layer layer, RotationAngle angle, Action? onRotated = null, SKRectI? selectionRect = null)
    {
        _layer = layer ?? throw new ArgumentNullException(nameof(layer));
        _angle = angle;
        _onRotated = onRotated;

        int w = layer.Width;
        int h = layer.Height;

        _oldPixels = new PixelColor[layer.Pixels.Length];
        Array.Copy(layer.Pixels, _oldPixels, layer.Pixels.Length);

        _newPixels = new PixelColor[layer.Pixels.Length];
        Array.Copy(_oldPixels, _newPixels, _oldPixels.Length);

        if (selectionRect.HasValue && !selectionRect.Value.IsEmpty)
        {
            var rect = selectionRect.Value;
            int rx0 = Math.Clamp(rect.Left, 0, w);
            int ry0 = Math.Clamp(rect.Top, 0, h);
            int rx1 = Math.Clamp(rect.Right, 0, w);
            int ry1 = Math.Clamp(rect.Bottom, 0, h);
            int rw = rx1 - rx0;
            int rh = ry1 - ry0;

            if (rw > 0 && rh > 0)
            {
                // Clear bounding box in new pixels first
                for (int y = ry0; y < ry1; y++)
                {
                    for (int x = rx0; x < rx1; x++)
                    {
                        _newPixels[y * w + x] = PixelColor.Transparent;
                    }
                }

                RotateRegion(_oldPixels, _newPixels, w, rx0, ry0, rw, rh, angle);
            }
        }
        else
        {
            Array.Fill(_newPixels, PixelColor.Transparent);
            RotateRegion(_oldPixels, _newPixels, w, 0, 0, w, h, angle);
        }
    }

    private static void RotateRegion(
        PixelColor[] src,
        PixelColor[] dst,
        int stride,
        int rx0,
        int ry0,
        int rw,
        int rh,
        RotationAngle angle)
    {
        int rx1 = rx0 + rw;
        int ry1 = ry0 + rh;

        if (angle == RotationAngle.Rotate180)
        {
            for (int dy = ry0; dy < ry1; dy++)
            {
                int sy = ry0 + (rh - 1 - (dy - ry0));
                for (int dx = rx0; dx < rx1; dx++)
                {
                    int sx = rx0 + (rw - 1 - (dx - rx0));
                    dst[dy * stride + dx] = src[sy * stride + sx];
                }
            }
            return;
        }

        if (rw == rh)
        {
            for (int dy = ry0; dy < ry1; dy++)
            {
                int ly = dy - ry0;
                for (int dx = rx0; dx < rx1; dx++)
                {
                    int lx = dx - rx0;
                    int sx = angle == RotationAngle.Rotate90CW ? rx0 + ly : rx0 + (rw - 1 - ly);
                    int sy = angle == RotationAngle.Rotate90CW ? ry0 + (rh - 1 - lx) : ry0 + lx;
                    dst[dy * stride + dx] = src[sy * stride + sx];
                }
            }
            return;
        }

        // Inverse/backward sampling from destination pixel centers (dx + 0.5, dy + 0.5) around (cx, cy)
        float cx = rx0 + rw / 2f;
        float cy = ry0 + rh / 2f;

        for (int dy = ry0; dy < ry1; dy++)
        {
            float relY = (dy + 0.5f) - cy;
            for (int dx = rx0; dx < rx1; dx++)
            {
                float relX = (dx + 0.5f) - cx;
                float srcRelX = angle == RotationAngle.Rotate90CW ? relY : -relY;
                float srcRelY = angle == RotationAngle.Rotate90CW ? -relX : relX;

                int sx = (int)MathF.Floor(cx + srcRelX);
                int sy = (int)MathF.Floor(cy + srcRelY);

                if (sx >= rx0 && sx < rx1 && sy >= ry0 && sy < ry1)
                {
                    dst[dy * stride + dx] = src[sy * stride + sx];
                }
            }
        }
    }

    public RotateLayerCommand(Layer layer, RotationAngle angle, Action? onRotated, SelectionModel? selection)
        : this(layer, angle, onRotated, selection?.IsActive == true && !selection.IsFloating ? selection.Bounds : (SKRectI?)null)
    {
        if (selection?.IsFloating == true)
        {
            _floatingCommand = new RotateFloatingSelectionCommand(selection, angle, onRotated);
        }
    }

    public void Execute()
    {
        if (_floatingCommand != null)
        {
            _floatingCommand.Execute();
            return;
        }

        Array.Copy(_newPixels, _layer.Pixels, _newPixels.Length);
        _layer.Invalidate();
        _onRotated?.Invoke();
    }

    public void Undo()
    {
        if (_floatingCommand != null)
        {
            _floatingCommand.Undo();
            return;
        }

        Array.Copy(_oldPixels, _layer.Pixels, _oldPixels.Length);
        _layer.Invalidate();
        _onRotated?.Invoke();
    }
}

/// <summary>
/// Reversible command that rotates the entire canvas and all its layers by 90 CW, 90 CCW, or 180 degrees.
/// Automatically adjusts canvas dimensions for rectangular aspect ratios.
/// </summary>
public class RotateCanvasCommand : IUndoableCommand
{
    private readonly PixelCanvas _canvas;
    private readonly RotationAngle _angle;
    private readonly Action? _onRotated;
    private readonly int _oldWidth;
    private readonly int _oldHeight;
    private readonly int _newWidth;
    private readonly int _newHeight;
    private readonly List<(Layer Layer, PixelColor[] OldPixels, PixelColor[] NewPixels)> _layerData = new();
    private readonly Dictionary<(Guid FrameId, Guid LayerId), (PixelColor[]? OldPixels, bool OldIsEmpty, PixelColor[] NewPixels)> _celSnapshots = new();

    public string Description => $"Rotate Canvas {_angle switch
    {
        RotationAngle.Rotate90CW => "90° CW",
        RotationAngle.Rotate90CCW => "90° CCW",
        RotationAngle.Rotate180 => "180°",
        _ => ""
    }}";

    public RotateCanvasCommand(PixelCanvas canvas, RotationAngle angle, Action? onRotated = null)
    {
        _canvas = canvas ?? throw new ArgumentNullException(nameof(canvas));
        _angle = angle;
        _onRotated = onRotated;

        _oldWidth = canvas.Width;
        _oldHeight = canvas.Height;

        if (angle == RotationAngle.Rotate180)
        {
            _newWidth = _oldWidth;
            _newHeight = _oldHeight;
        }
        else
        {
            // 90 CW and 90 CCW swap width and height
            _newWidth = _oldHeight;
            _newHeight = _oldWidth;
        }

        foreach (var layer in canvas.Layers)
        {
            var oldPixels = new PixelColor[layer.Pixels.Length];
            Array.Copy(layer.Pixels, oldPixels, layer.Pixels.Length);
            var newPixels = RotateBuffer(oldPixels, _oldWidth, _oldHeight, _newWidth, _newHeight, angle);
            _layerData.Add((layer, oldPixels, newPixels));

            foreach (var frame in canvas.Frames)
            {
                if (frame.Cels.TryGetValue(layer.Id, out var cel))
                {
                    var celOld = new PixelColor[cel.Pixels.Length];
                    Array.Copy(cel.Pixels, celOld, cel.Pixels.Length);
                    var celNew = RotateBuffer(celOld, _oldWidth, _oldHeight, _newWidth, _newHeight, angle);
                    _celSnapshots[(frame.Id, layer.Id)] = (celOld, cel.IsEmpty, celNew);
                }
                else
                {
                    _celSnapshots[(frame.Id, layer.Id)] = (null, true, new PixelColor[_newWidth * _newHeight]);
                }
            }
        }
    }

    public void Execute()
    {
        ApplyState(_newWidth, _newHeight, isUndo: false);
        _onRotated?.Invoke();
    }

    public void Undo()
    {
        ApplyState(_oldWidth, _oldHeight, isUndo: true);
        _onRotated?.Invoke();
    }

    private void ApplyState(int targetWidth, int targetHeight, bool isUndo)
    {
        var activeFrame = _canvas.CurrentFrame;

        foreach (var frame in _canvas.Frames)
        {
            foreach (var (layer, layerOld, layerNew) in _layerData)
            {
                if (_celSnapshots.TryGetValue((frame.Id, layer.Id), out var snap))
                {
                    if (isUndo && snap.OldPixels == null)
                    {
                        frame.Cels.Remove(layer.Id);
                        continue;
                    }

                    var source = isUndo ? snap.OldPixels! : snap.NewPixels;
                    var buffer = new PixelColor[source.Length];
                    Array.Copy(source, buffer, source.Length);

                    if (!frame.Cels.TryGetValue(layer.Id, out var cel))
                    {
                        cel = new AnimationCel(layer.Id, buffer, isUndo && snap.OldIsEmpty);
                        frame.Cels[layer.Id] = cel;
                    }
                    else
                    {
                        cel.SetPixels(buffer, isUndo && snap.OldIsEmpty);
                    }

                    if (!isUndo)
                    {
                        cel.UpdateIsEmpty();
                    }
                }
                else
                {
                    var fallbackSource = isUndo ? layerOld : layerNew;
                    var buffer = new PixelColor[fallbackSource.Length];
                    Array.Copy(fallbackSource, buffer, fallbackSource.Length);
                    if (!frame.Cels.TryGetValue(layer.Id, out var cel))
                    {
                        cel = new AnimationCel(layer.Id, buffer);
                        frame.Cels[layer.Id] = cel;
                    }
                    else
                    {
                        cel.SetPixels(buffer);
                    }
                    cel.UpdateIsEmpty();
                }
            }
        }

        foreach (var (layer, layerOld, layerNew) in _layerData)
        {
            PixelColor[] activePixels;
            if (activeFrame != null && activeFrame.Cels.TryGetValue(layer.Id, out var activeCel) && activeCel.Pixels.Length == targetWidth * targetHeight)
            {
                activePixels = activeCel.Pixels;
            }
            else
            {
                var fallbackSource = isUndo ? layerOld : layerNew;
                activePixels = new PixelColor[fallbackSource.Length];
                Array.Copy(fallbackSource, activePixels, fallbackSource.Length);
            }

            layer.SetDimensionsAndPixels(targetWidth, targetHeight, activePixels);
        }

        _canvas.SetDimensions(targetWidth, targetHeight);
    }

    private static PixelColor[] RotateBuffer(
        PixelColor[] oldPixels,
        int oldWidth,
        int oldHeight,
        int newWidth,
        int newHeight,
        RotationAngle angle)
    {
        var newPixels = new PixelColor[newWidth * newHeight];
        if (oldPixels.Length != oldWidth * oldHeight)
        {
            return newPixels;
        }

        for (int y = 0; y < newHeight; y++)
        {
            for (int x = 0; x < newWidth; x++)
            {
                int srcX, srcY;
                switch (angle)
                {
                    case RotationAngle.Rotate90CW:
                        srcX = y;
                        srcY = oldHeight - 1 - x;
                        break;
                    case RotationAngle.Rotate90CCW:
                        srcX = oldWidth - 1 - y;
                        srcY = x;
                        break;
                    case RotationAngle.Rotate180:
                        srcX = oldWidth - 1 - x;
                        srcY = oldHeight - 1 - y;
                        break;
                    default:
                        srcX = x;
                        srcY = y;
                        break;
                }

                if ((uint)srcX < (uint)oldWidth && (uint)srcY < (uint)oldHeight)
                {
                    newPixels[y * newWidth + x] = oldPixels[srcY * oldWidth + srcX];
                }
            }
        }

        return newPixels;
    }
}
