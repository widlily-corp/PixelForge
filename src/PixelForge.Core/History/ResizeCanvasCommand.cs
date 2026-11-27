using PixelForge.Core.Models;

namespace PixelForge.Core.History;

/// <summary>
/// Reversible undo/redo command that resizes a multi-layer pixel canvas,
/// preserving existing artwork via custom anchor placement or nearest-neighbor scaling.
/// </summary>
public class ResizeCanvasCommand : IUndoableCommand
{
    private readonly PixelCanvas _canvas;
    private readonly int _oldWidth;
    private readonly int _oldHeight;
    private readonly int _newWidth;
    private readonly int _newHeight;
    private readonly (Layer Layer, PixelColor[] OldPixels, PixelColor[] NewPixels)[] _layerSnapshots;
    private readonly Dictionary<(Guid FrameId, Guid LayerId), (PixelColor[]? OldPixels, bool OldIsEmpty, PixelColor[] NewPixels)> _celSnapshots = new();
    private readonly Action? _onDimensionsChanged;

    public string Description => $"Resize Canvas to {_newWidth} × {_newHeight} px";

    public int NewWidth => _newWidth;
    public int NewHeight => _newHeight;
    public int OldWidth => _oldWidth;
    public int OldHeight => _oldHeight;

    public ResizeCanvasCommand(
        PixelCanvas canvas,
        int newWidth,
        int newHeight,
        CanvasAnchor anchor = CanvasAnchor.Center,
        ResizeMode mode = ResizeMode.Anchor,
        Action? onDimensionsChanged = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        if (newWidth <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(newWidth), "Width must be greater than zero.");
        }

        if (newHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(newHeight), "Height must be greater than zero.");
        }

        _canvas = canvas;
        _oldWidth = canvas.Width;
        _oldHeight = canvas.Height;
        _newWidth = newWidth;
        _newHeight = newHeight;
        _onDimensionsChanged = onDimensionsChanged;

        _layerSnapshots = new (Layer, PixelColor[], PixelColor[])[canvas.Layers.Count];

        var (ox, oy) = CalculateAnchorOffset(_oldWidth, _oldHeight, _newWidth, _newHeight, anchor);

        for (int i = 0; i < canvas.Layers.Count; i++)
        {
            var layer = canvas.Layers[i];
            var oldPixels = new PixelColor[layer.Pixels.Length];
            Array.Copy(layer.Pixels, oldPixels, layer.Pixels.Length);
            var newPixels = ResizeBuffer(oldPixels, _oldWidth, _oldHeight, _newWidth, _newHeight, ox, oy, mode);
            _layerSnapshots[i] = (layer, oldPixels, newPixels);

            foreach (var frame in canvas.Frames)
            {
                if (frame.Cels.TryGetValue(layer.Id, out var cel))
                {
                    var celOld = new PixelColor[cel.Pixels.Length];
                    Array.Copy(cel.Pixels, celOld, cel.Pixels.Length);
                    var celNew = ResizeBuffer(celOld, _oldWidth, _oldHeight, _newWidth, _newHeight, ox, oy, mode);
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
        _onDimensionsChanged?.Invoke();
    }

    public void Undo()
    {
        ApplyState(_oldWidth, _oldHeight, isUndo: true);
        _onDimensionsChanged?.Invoke();
    }

    private void ApplyState(int targetWidth, int targetHeight, bool isUndo)
    {
        var activeFrame = _canvas.CurrentFrame;

        foreach (var frame in _canvas.Frames)
        {
            foreach (var (layer, layerOld, layerNew) in _layerSnapshots)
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

        foreach (var (layer, layerOld, layerNew) in _layerSnapshots)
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

    private static PixelColor[] ResizeBuffer(
        PixelColor[] oldPixels,
        int oldWidth,
        int oldHeight,
        int newWidth,
        int newHeight,
        int ox,
        int oy,
        ResizeMode mode)
    {
        var newPixels = new PixelColor[newWidth * newHeight];
        if (oldPixels.Length != oldWidth * oldHeight)
        {
            return newPixels;
        }

        if (mode == ResizeMode.ScaleNearestNeighbor)
        {
            ScaleNearestNeighbor(oldPixels, oldWidth, oldHeight, newPixels, newWidth, newHeight);
        }
        else
        {
            CopyPixelsWithOffset(oldPixels, oldWidth, oldHeight, newPixels, newWidth, newHeight, ox, oy);
        }

        return newPixels;
    }

    public static (int OffsetX, int OffsetY) CalculateAnchorOffset(int oldW, int oldH, int newW, int newH, CanvasAnchor anchor)
    {
        int diffX = newW - oldW;
        int diffY = newH - oldH;

        int ox = anchor switch
        {
            CanvasAnchor.TopLeft or CanvasAnchor.MiddleLeft or CanvasAnchor.BottomLeft => 0,
            CanvasAnchor.TopCenter or CanvasAnchor.Center or CanvasAnchor.BottomCenter => diffX / 2,
            CanvasAnchor.TopRight or CanvasAnchor.MiddleRight or CanvasAnchor.BottomRight => diffX,
            _ => diffX / 2
        };

        int oy = anchor switch
        {
            CanvasAnchor.TopLeft or CanvasAnchor.TopCenter or CanvasAnchor.TopRight => 0,
            CanvasAnchor.MiddleLeft or CanvasAnchor.Center or CanvasAnchor.MiddleRight => diffY / 2,
            CanvasAnchor.BottomLeft or CanvasAnchor.BottomCenter or CanvasAnchor.BottomRight => diffY,
            _ => diffY / 2
        };

        return (ox, oy);
    }

    private static void CopyPixelsWithOffset(
        PixelColor[] src, int srcW, int srcH,
        PixelColor[] dst, int dstW, int dstH,
        int ox, int oy)
    {
        Array.Clear(dst, 0, dst.Length);

        for (int y = 0; y < srcH; y++)
        {
            int targetY = y + oy;
            if (targetY < 0 || targetY >= dstH)
            {
                continue;
            }

            for (int x = 0; x < srcW; x++)
            {
                int targetX = x + ox;
                if (targetX < 0 || targetX >= dstW)
                {
                    continue;
                }

                dst[targetY * dstW + targetX] = src[y * srcW + x];
            }
        }
    }

    private static void ScaleNearestNeighbor(
        PixelColor[] src, int srcW, int srcH,
        PixelColor[] dst, int dstW, int dstH)
    {
        for (int y = 0; y < dstH; y++)
        {
            int srcY = Math.Clamp(y * srcH / dstH, 0, srcH - 1);
            for (int x = 0; x < dstW; x++)
            {
                int srcX = Math.Clamp(x * srcW / dstW, 0, srcW - 1);
                dst[y * dstW + x] = src[srcY * srcW + srcX];
            }
        }
    }
}
