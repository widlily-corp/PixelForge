using PixelForge.Core.Models;

namespace PixelForge.Core.History;

/// <summary>
/// Reversible command that flips all layers in the canvas horizontally or vertically.
/// </summary>
public class FlipCanvasCommand : IUndoableCommand
{
    private readonly PixelCanvas _canvas;
    private readonly FlipDirection _direction;
    private readonly Action? _onFlipped;
    private readonly List<(Layer Layer, PixelColor[] OldPixels, PixelColor[] NewPixels)> _layerData = new();
    private readonly Dictionary<(Guid FrameId, Guid LayerId), (PixelColor[]? OldPixels, bool OldIsEmpty, PixelColor[] NewPixels)> _celSnapshots = new();

    public string Description => $"Flip Canvas {(_direction == FlipDirection.Horizontal ? "Horizontal" : "Vertical")}";

    public FlipCanvasCommand(PixelCanvas canvas, FlipDirection direction, Action? onFlipped = null)
    {
        _canvas = canvas ?? throw new ArgumentNullException(nameof(canvas));
        _direction = direction;
        _onFlipped = onFlipped;

        int w = canvas.Width;
        int h = canvas.Height;

        foreach (var layer in canvas.Layers)
        {
            var oldPixels = new PixelColor[layer.Pixels.Length];
            Array.Copy(layer.Pixels, oldPixels, layer.Pixels.Length);
            var newPixels = FlipBuffer(oldPixels, w, h, direction);
            _layerData.Add((layer, oldPixels, newPixels));

            foreach (var frame in canvas.Frames)
            {
                if (frame.Cels.TryGetValue(layer.Id, out var cel))
                {
                    var celOld = new PixelColor[cel.Pixels.Length];
                    Array.Copy(cel.Pixels, celOld, cel.Pixels.Length);
                    var celNew = FlipBuffer(celOld, w, h, direction);
                    _celSnapshots[(frame.Id, layer.Id)] = (celOld, cel.IsEmpty, celNew);
                }
                else
                {
                    _celSnapshots[(frame.Id, layer.Id)] = (null, true, new PixelColor[w * h]);
                }
            }
        }
    }

    public void Execute()
    {
        ApplyState(isUndo: false);
        _onFlipped?.Invoke();
    }

    public void Undo()
    {
        ApplyState(isUndo: true);
        _onFlipped?.Invoke();
    }

    private void ApplyState(bool isUndo)
    {
        var activeFrame = _canvas.CurrentFrame;
        int expectedLength = _canvas.Width * _canvas.Height;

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
                    if (!frame.Cels.TryGetValue(layer.Id, out var cel))
                    {
                        var copy = new PixelColor[source.Length];
                        Array.Copy(source, copy, source.Length);
                        cel = new AnimationCel(layer.Id, copy, isUndo && snap.OldIsEmpty);
                        frame.Cels[layer.Id] = cel;
                    }
                    else if (cel.Pixels.Length == source.Length)
                    {
                        Array.Copy(source, cel.Pixels, source.Length);
                        cel.IsEmpty = isUndo && snap.OldIsEmpty;
                    }
                    else
                    {
                        var copy = new PixelColor[source.Length];
                        Array.Copy(source, copy, source.Length);
                        cel.SetPixels(copy, isUndo && snap.OldIsEmpty);
                    }

                    if (!isUndo)
                    {
                        cel.UpdateIsEmpty();
                    }
                }
                else
                {
                    var fallbackSource = isUndo ? layerOld : layerNew;
                    if (frame.Cels.TryGetValue(layer.Id, out var cel) && cel.Pixels.Length == fallbackSource.Length)
                    {
                        Array.Copy(fallbackSource, cel.Pixels, fallbackSource.Length);
                        cel.UpdateIsEmpty();
                    }
                }
            }
        }

        foreach (var (layer, layerOld, layerNew) in _layerData)
        {
            if (activeFrame != null &&
                activeFrame.Cels.TryGetValue(layer.Id, out var activeCel) &&
                activeCel.Pixels.Length == expectedLength)
            {
                if (layer.Pixels != activeCel.Pixels)
                {
                    layer.SetPixelsDirect(activeCel.Pixels);
                }
            }
            else
            {
                var fallbackSource = isUndo ? layerOld : layerNew;
                Array.Copy(fallbackSource, layer.Pixels, Math.Min(fallbackSource.Length, layer.Pixels.Length));
            }
            layer.Invalidate();
        }

        _canvas.InvalidateComposite();
    }

    private static PixelColor[] FlipBuffer(PixelColor[] source, int w, int h, FlipDirection direction)
    {
        var result = new PixelColor[source.Length];
        if (source.Length != w * h)
        {
            return result;
        }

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
}
