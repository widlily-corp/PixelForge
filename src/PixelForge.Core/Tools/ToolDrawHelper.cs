using PixelForge.Core.History;
using PixelForge.Core.Models;

namespace PixelForge.Core.Tools;

/// <summary>
/// Shared zero-allocation rasterization, delta rollback, and command commit helpers for tools.
/// </summary>
internal static class ToolDrawHelper
{
    public static void TraceLine<TState>(
        int x0,
        int y0,
        int x1,
        int y1,
        bool includeStart,
        ref TState state,
        SymmetricPointHandler<TState> handler)
    {
        int dx = Math.Abs(x1 - x0);
        int sx = x0 < x1 ? 1 : -1;
        int dy = -Math.Abs(y1 - y0);
        int sy = y0 < y1 ? 1 : -1;
        int err = dx + dy;

        if (includeStart)
        {
            handler(ref state, x0, y0);
            if (x0 == x1 && y0 == y1)
            {
                return;
            }
        }

        while (x0 != x1 || y0 != y1)
        {
            int e2 = 2 * err;
            if (e2 >= dy)
            {
                err += dy;
                x0 += sx;
            }

            if (e2 <= dx)
            {
                err += dx;
                y0 += sy;
            }

            handler(ref state, x0, y0);
        }
    }

    public static bool TryPlotSingle(
        ToolContext ctx,
        int px,
        int py,
        HashSet<int> visited,
        List<PixelDelta> deltas,
        PixelColor newColor,
        bool applyToLayer)
    {
        if ((uint)px >= (uint)ctx.Canvas.Width || (uint)py >= (uint)ctx.Canvas.Height)
        {
            return false;
        }

        if (ctx.Selection.IsActive && !ctx.Selection.Contains(px, py))
        {
            return false;
        }

        int index = py * ctx.Canvas.Width + px;
        if (!visited.Add(index))
        {
            return false;
        }

        var oldColor = ctx.ActiveLayer.GetPixel(px, py);
        if (ctx.ActiveLayer.IsAlphaLocked && oldColor.A == 0)
        {
            return false;
        }

        if (oldColor == newColor)
        {
            return false;
        }

        deltas.Add(new PixelDelta(px, py, oldColor, newColor));
        if (applyToLayer)
        {
            ctx.ActiveLayer.SetPixelRaw(px, py, newColor);
        }

        return true;
    }

    public static void TryAddPreviewPixel(
        ToolContext ctx,
        int px,
        int py,
        HashSet<int> previewVisited,
        List<(int X, int Y, PixelColor Color)> previewPixels,
        PixelColor color)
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
        if (previewVisited.Add(index))
        {
            if (ctx.ActiveLayer.IsAlphaLocked && ctx.ActiveLayer.GetPixel(px, py).A == 0)
            {
                return;
            }

            previewPixels.Add((px, py, color));
        }
    }

    public static void RollbackDeltas(Layer layer, List<PixelDelta> deltas)
    {
        if (deltas.Count == 0)
        {
            return;
        }

        for (int i = deltas.Count - 1; i >= 0; i--)
        {
            var delta = deltas[i];
            layer.SetPixelRaw(delta.X, delta.Y, delta.OldColor);
        }

        layer.Invalidate();
    }

    public static void CommitDrawCommand(ToolContext ctx, List<PixelDelta> deltas, string description)
    {
        if (deltas.Count == 0)
        {
            return;
        }

        var deltaArray = deltas.ToArray();
        if (ctx.History != null)
        {
            var command = new DrawPixelsCommand(ctx.ActiveLayer, deltaArray, ctx.Canvas, ctx.Canvas?.CurrentFrameIndex, description);
            ctx.History.ExecuteCommand(command);
        }
        else
        {
            for (int i = 0; i < deltaArray.Length; i++)
            {
                var d = deltaArray[i];
                ctx.ActiveLayer.SetPixelRaw(d.X, d.Y, d.NewColor);
            }
            ctx.ActiveLayer.Invalidate();
        }
    }
}
