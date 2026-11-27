using PixelForge.Core.History;
using PixelForge.Core.Models;

namespace PixelForge.Core.Tools;

/// <summary>
/// Freehand pattern brush that applies dithering patterns between primary and secondary colors.
/// </summary>
public class DitherBrushTool : ITool
{
    private readonly HashSet<int> _visited = new();
    private readonly List<PixelDelta> _deltas = new();
    private bool _isDrawing;
    private int _lastX;
    private int _lastY;

    public string Name => "Dither Brush";
    public string Shortcut => "D";
    public string IconKey => "IconDither";

    public void OnPointerDown(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (_isDrawing)
        {
            OnCanceled(ctx);
        }

        _visited.Clear();
        _deltas.Clear();
        _isDrawing = true;
        _lastX = x;
        _lastY = y;

        int beforeCount = _deltas.Count;
        var pattern = ctx.ActiveDitherPattern == DitherPattern.None ? DitherPattern.Bayer4x4 : ctx.ActiveDitherPattern;
        var state = (Tool: this, Ctx: ctx, Pattern: pattern, Apply: true);
        ctx.ForEachSymmetricPoint(x, y, ref state, static (ref (DitherBrushTool Tool, ToolContext Ctx, DitherPattern Pattern, bool Apply) s, int px, int py) =>
        {
            s.Tool.PlotSingle(s.Ctx, px, py, s.Pattern, s.Apply);
        });

        if (_deltas.Count > beforeCount)
        {
            ctx.ActiveLayer.Invalidate();
        }
    }

    public void OnPointerMove(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_isDrawing || (x == _lastX && y == _lastY))
        {
            return;
        }

        int beforeCount = _deltas.Count;
        var pattern = ctx.ActiveDitherPattern == DitherPattern.None ? DitherPattern.Bayer4x4 : ctx.ActiveDitherPattern;
        var state = (Tool: this, Ctx: ctx, Pattern: pattern, Apply: true);
        ToolDrawHelper.TraceLine(_lastX, _lastY, x, y, includeStart: false, ref state, static (ref (DitherBrushTool Tool, ToolContext Ctx, DitherPattern Pattern, bool Apply) s, int lx, int ly) =>
        {
            s.Ctx.ForEachSymmetricPoint(lx, ly, ref s, static (ref (DitherBrushTool Tool, ToolContext Ctx, DitherPattern Pattern, bool Apply) inner, int px, int py) =>
            {
                inner.Tool.PlotSingle(inner.Ctx, px, py, inner.Pattern, inner.Apply);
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

        if (!_isDrawing)
        {
            return;
        }

        if (x != _lastX || y != _lastY)
        {
            var pattern = ctx.ActiveDitherPattern == DitherPattern.None ? DitherPattern.Bayer4x4 : ctx.ActiveDitherPattern;
            var state = (Tool: this, Ctx: ctx, Pattern: pattern, Apply: ctx.History == null);
            ToolDrawHelper.TraceLine(_lastX, _lastY, x, y, includeStart: false, ref state, static (ref (DitherBrushTool Tool, ToolContext Ctx, DitherPattern Pattern, bool Apply) s, int lx, int ly) =>
            {
                s.Ctx.ForEachSymmetricPoint(lx, ly, ref s, static (ref (DitherBrushTool Tool, ToolContext Ctx, DitherPattern Pattern, bool Apply) inner, int px, int py) =>
                {
                    inner.Tool.PlotSingle(inner.Ctx, px, py, inner.Pattern, inner.Apply);
                });
            });
        }

        ToolDrawHelper.CommitDrawCommand(ctx, _deltas, "Dither Stroke");

        _visited.Clear();
        _deltas.Clear();
        _isDrawing = false;
    }

    public void OnCanceled(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_isDrawing)
        {
            return;
        }

        ToolDrawHelper.RollbackDeltas(ctx.ActiveLayer, _deltas);
        _visited.Clear();
        _deltas.Clear();
        _isDrawing = false;
    }

    public IReadOnlyList<(int X, int Y, PixelColor Color)> GetPreviewPixels(ToolContext ctx)
    {
        return Array.Empty<(int X, int Y, PixelColor Color)>();
    }

    private void PlotSingle(ToolContext ctx, int px, int py, DitherPattern pattern, bool applyToLayer)
    {
        if ((uint)px >= (uint)ctx.Canvas.Width || (uint)py >= (uint)ctx.Canvas.Height)
        {
            return;
        }

        if (ctx.Selection.IsActive && !ctx.Selection.Contains(px, py))
        {
            return;
        }

        int index = py * ctx.Canvas.Width + px;
        if (_visited.Add(index))
        {
            var oldColor = ctx.ActiveLayer.GetPixel(px, py);
            if (ctx.ActiveLayer.IsAlphaLocked && oldColor.A == 0)
            {
                return;
            }

            var color = DitherHelper.EvaluateDitherColor(px, py, ctx.PrimaryColor, ctx.SecondaryColor, pattern, ctx.DitherIntensity);
            if (oldColor != color)
            {
                _deltas.Add(new PixelDelta(px, py, oldColor, color));
                if (applyToLayer)
                {
                    ctx.ActiveLayer.SetPixelRaw(px, py, color);
                }
            }
        }
    }
}
