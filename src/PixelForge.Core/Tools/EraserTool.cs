using PixelForge.Core.History;
using PixelForge.Core.Models;

namespace PixelForge.Core.Tools;

/// <summary>
/// Continuous erasing tool that resets pixels to PixelColor.Transparent with Bresenham interpolation and symmetry.
/// </summary>
public class EraserTool : ITool
{
    private readonly HashSet<int> _visited = new();
    private readonly List<PixelDelta> _deltas = new();
    private bool _isErasing;
    private int _lastX;
    private int _lastY;

    public string Name => "Eraser";
    public string Shortcut => "E";
    public string IconKey => "IconEraser";

    public void OnPointerDown(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (_isErasing)
        {
            OnCanceled(ctx);
        }

        _visited.Clear();
        _deltas.Clear();
        _isErasing = true;
        _lastX = x;
        _lastY = y;

        int beforeCount = _deltas.Count;
        var state = (Tool: this, Ctx: ctx, Apply: true);
        ctx.ForEachSymmetricPoint(x, y, ref state, static (ref (EraserTool Tool, ToolContext Ctx, bool Apply) s, int px, int py) =>
        {
            ToolDrawHelper.TryPlotSingle(s.Ctx, px, py, s.Tool._visited, s.Tool._deltas, PixelColor.Transparent, s.Apply);
        });

        if (_deltas.Count > beforeCount)
        {
            ctx.ActiveLayer.Invalidate();
        }
    }

    public void OnPointerMove(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_isErasing || (x == _lastX && y == _lastY))
        {
            return;
        }

        int beforeCount = _deltas.Count;
        var state = (Tool: this, Ctx: ctx, Apply: true);
        ToolDrawHelper.TraceLine(_lastX, _lastY, x, y, includeStart: false, ref state, static (ref (EraserTool Tool, ToolContext Ctx, bool Apply) s, int lx, int ly) =>
        {
            s.Ctx.ForEachSymmetricPoint(lx, ly, ref s, static (ref (EraserTool Tool, ToolContext Ctx, bool Apply) inner, int px, int py) =>
            {
                ToolDrawHelper.TryPlotSingle(inner.Ctx, px, py, inner.Tool._visited, inner.Tool._deltas, PixelColor.Transparent, inner.Apply);
            });
        });

        _lastX = x;
        _lastY = y;

        if (_deltas.Count > beforeCount)
        {
            ctx.ActiveLayer.Invalidate();
        }
    }

    public void OnPointerUp(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_isErasing)
        {
            return;
        }

        if (x != _lastX || y != _lastY)
        {
            var state = (Tool: this, Ctx: ctx, Apply: ctx.History == null);
            ToolDrawHelper.TraceLine(_lastX, _lastY, x, y, includeStart: false, ref state, static (ref (EraserTool Tool, ToolContext Ctx, bool Apply) s, int lx, int ly) =>
            {
                s.Ctx.ForEachSymmetricPoint(lx, ly, ref s, static (ref (EraserTool Tool, ToolContext Ctx, bool Apply) inner, int px, int py) =>
                {
                    ToolDrawHelper.TryPlotSingle(inner.Ctx, px, py, inner.Tool._visited, inner.Tool._deltas, PixelColor.Transparent, inner.Apply);
                });
            });
        }

        ToolDrawHelper.CommitDrawCommand(ctx, _deltas, "Erase Pixels");

        _visited.Clear();
        _deltas.Clear();
        _isErasing = false;
    }

    public void OnCanceled(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_isErasing)
        {
            return;
        }

        ToolDrawHelper.RollbackDeltas(ctx.ActiveLayer, _deltas);
        _visited.Clear();
        _deltas.Clear();
        _isErasing = false;
    }

    public IReadOnlyList<(int X, int Y, PixelColor Color)> GetPreviewPixels(ToolContext ctx)
    {
        return Array.Empty<(int X, int Y, PixelColor Color)>();
    }
}
