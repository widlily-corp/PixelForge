using System.Buffers;
using PixelForge.Core.History;
using PixelForge.Core.Models;

namespace PixelForge.Core.Tools;

/// <summary>
/// Flood fill tool using breadth-first search (BFS) with bounded memory and symmetry support.
/// </summary>
public class FillTool : ITool
{
    private readonly Queue<int> _bfsQueue = new();
    private readonly List<PixelDelta> _deltas = new();

    public string Name => "Fill";
    public string Shortcut => "G";
    public string IconKey => "IconFill";

    public void OnPointerDown(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        int width = ctx.Canvas.Width;
        int height = ctx.Canvas.Height;
        if ((uint)x >= (uint)width || (uint)y >= (uint)height)
        {
            return;
        }

        int totalPixels = width * height;
        int tolerance = Math.Clamp(ctx.FillTolerance, 0, 510);
        bool contiguous = ctx.FillContiguous;
        var selection = ctx.Selection;

        Span<(int X, int Y)> seeds = stackalloc (int, int)[4];
        int seedCount = ctx.GetSymmetricPoints(x, y, seeds);

        bool[] visited = ArrayPool<bool>.Shared.Rent(totalPixels);
        Array.Clear(visited, 0, totalPixels);
        _deltas.Clear();
        _bfsQueue.Clear();

        try
        {
            for (int i = 0; i < seedCount; i++)
            {
                var (seedX, seedY) = seeds[i];
                if (selection.IsActive && !selection.Contains(seedX, seedY))
                {
                    continue;
                }

                var targetColor = ctx.ActiveLayer.GetPixel(seedX, seedY);
                if (ctx.ActiveLayer.IsAlphaLocked && targetColor.A == 0)
                {
                    continue;
                }

                var replacementColor = ctx.PrimaryColor;
                if (tolerance == 0 && targetColor == replacementColor && ctx.ActiveDitherPattern == DitherPattern.None)
                {
                    continue;
                }

                if (!contiguous)
                {
                    int offsetX = selection.IsFloating ? selection.OffsetX : 0;
                    int offsetY = selection.IsFloating ? selection.OffsetY : 0;
                    int startX = selection.IsActive ? Math.Clamp(selection.Bounds.Left + offsetX, 0, width) : 0;
                    int endX = selection.IsActive ? Math.Clamp(selection.Bounds.Right + offsetX, 0, width) : width;
                    int startY = selection.IsActive ? Math.Clamp(selection.Bounds.Top + offsetY, 0, height) : 0;
                    int endY = selection.IsActive ? Math.Clamp(selection.Bounds.Bottom + offsetY, 0, height) : height;

                    for (int gy = startY; gy < endY; gy++)
                    {
                        for (int gx = startX; gx < endX; gx++)
                        {
                            if (selection.IsActive && !selection.Contains(gx, gy))
                            {
                                continue;
                            }

                            int gIndex = gy * width + gx;
                            if (visited[gIndex])
                            {
                                continue;
                            }

                            var curColor = ctx.ActiveLayer.GetPixel(gx, gy);
                            if (ctx.ActiveLayer.IsAlphaLocked && curColor.A == 0)
                            {
                                continue;
                            }

                            if (MatchesColor(curColor, targetColor, tolerance))
                            {
                                visited[gIndex] = true;
                                var finalColor = ComputeReplacementColor(ctx, gx, gy, replacementColor);
                                if (curColor != finalColor)
                                {
                                    _deltas.Add(new PixelDelta(gx, gy, curColor, finalColor));
                                }
                            }
                        }
                    }

                    continue;
                }

                int seedIndex = seedY * width + seedX;
                if (visited[seedIndex])
                {
                    continue;
                }

                visited[seedIndex] = true;
                _bfsQueue.Enqueue(seedIndex);

                while (_bfsQueue.Count > 0)
                {
                    int current = _bfsQueue.Dequeue();
                    int cx = current % width;
                    int cy = current / width;

                    var currentColor = ctx.ActiveLayer.GetPixel(cx, cy);
                    var finalColor = ComputeReplacementColor(ctx, cx, cy, replacementColor);
                    if (currentColor != finalColor)
                    {
                        _deltas.Add(new PixelDelta(cx, cy, currentColor, finalColor));
                    }

                    if (cx > 0)
                    {
                        TryEnqueue(cx - 1, cy, width, targetColor, tolerance, ctx.ActiveLayer, visited, _bfsQueue, selection);
                    }

                    if (cx < width - 1)
                    {
                        TryEnqueue(cx + 1, cy, width, targetColor, tolerance, ctx.ActiveLayer, visited, _bfsQueue, selection);
                    }

                    if (cy > 0)
                    {
                        TryEnqueue(cx, cy - 1, width, targetColor, tolerance, ctx.ActiveLayer, visited, _bfsQueue, selection);
                    }

                    if (cy < height - 1)
                    {
                        TryEnqueue(cx, cy + 1, width, targetColor, tolerance, ctx.ActiveLayer, visited, _bfsQueue, selection);
                    }
                }
            }

            if (_deltas.Count > 0)
            {
                string desc = contiguous ? "Flood Fill" : "Replace Color";
                ToolDrawHelper.CommitDrawCommand(ctx, _deltas, desc);
            }
        }
        finally
        {
            _bfsQueue.Clear();
            _deltas.Clear();
            ArrayPool<bool>.Shared.Return(visited);
        }
    }

    public void OnPointerMove(ToolContext ctx, int x, int y)
    {
    }

    public void OnPointerUp(ToolContext ctx, int x, int y)
    {
    }

    public void OnCanceled(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        _bfsQueue.Clear();
        _deltas.Clear();
    }

    public IReadOnlyList<(int X, int Y, PixelColor Color)> GetPreviewPixels(ToolContext ctx)
    {
        return Array.Empty<(int X, int Y, PixelColor Color)>();
    }

    private static PixelColor ComputeReplacementColor(ToolContext ctx, int x, int y, PixelColor replacementColor)
    {
        return ctx.ActiveDitherPattern != DitherPattern.None
            ? DitherHelper.EvaluateDitherColor(x, y, replacementColor, ctx.SecondaryColor, ctx.ActiveDitherPattern, ctx.DitherIntensity)
            : replacementColor;
    }

    private static bool MatchesColor(PixelColor a, PixelColor b, int tolerance)
    {
        if (tolerance == 0)
        {
            return a == b;
        }

        return PixelColor.Distance(a, b) <= tolerance;
    }

    private static void TryEnqueue(
        int x,
        int y,
        int width,
        PixelColor targetColor,
        int tolerance,
        Layer layer,
        bool[] visited,
        Queue<int> queue,
        SelectionModel selection)
    {
        int index = y * width + x;
        if (visited[index])
        {
            return;
        }

        if (selection.IsActive && !selection.Contains(x, y))
        {
            return;
        }

        var pixelColor = layer.GetPixel(x, y);
        if (layer.IsAlphaLocked && pixelColor.A == 0)
        {
            return;
        }

        if (MatchesColor(pixelColor, targetColor, tolerance))
        {
            visited[index] = true;
            queue.Enqueue(index);
        }
    }
}
