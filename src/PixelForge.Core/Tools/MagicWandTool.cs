using System.Buffers;
using PixelForge.Core.Models;
using SkiaSharp;

namespace PixelForge.Core.Tools;

/// <summary>
/// Magic wand selection tool that selects pixels based on color similarity using either contiguous BFS or global matching.
/// </summary>
public class MagicWandTool : ITool
{
    private readonly Queue<int> _bfsQueue = new();
    private readonly List<(int X, int Y)> _seedBuffer = new(4);
    private readonly List<PixelColor> _uniqueSeedColors = new(4);

    private int? _tolerance;
    private int? _lastCtxTolerance;
    private bool? _contiguous;
    private bool? _lastCtxContiguous;

    public string Name => "Magic Wand";
    public string Shortcut => "W";
    public string IconKey => "IconMagicWand";

    /// <summary>
    /// Gets or sets the color distance threshold for matching pixels (0 to 510).
    /// </summary>
    public int Tolerance
    {
        get => _tolerance ?? _lastCtxTolerance ?? 0;
        set => _tolerance = Math.Clamp(value, 0, 510);
    }

    /// <summary>
    /// Gets or sets whether selection operates contiguously via BFS or globally matches across the entire layer.
    /// </summary>
    public bool Contiguous
    {
        get => _contiguous ?? _lastCtxContiguous ?? true;
        set => _contiguous = value;
    }

    /// <summary>
    /// Gets the list of pixel coordinates selected in the most recent operation.
    /// </summary>
    public IReadOnlyList<(int X, int Y)> SelectedPixels { get; private set; } = Array.Empty<(int X, int Y)>();

    public MagicWandTool()
    {
    }

    public MagicWandTool(int tolerance, bool contiguous = true)
    {
        _tolerance = Math.Clamp(tolerance, 0, 510);
        _contiguous = contiguous;
    }

    public void OnPointerDown(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (ctx.Selection.IsFloating)
        {
            SelectionTool.StampWithHistory(ctx);
        }

        if ((uint)x >= (uint)ctx.Canvas.Width || (uint)y >= (uint)ctx.Canvas.Height)
        {
            ctx.Selection.Clear();
            SelectedPixels = Array.Empty<(int X, int Y)>();
            return;
        }

        int ctxTolerance = Math.Clamp(ctx.FillTolerance, 0, 510);
        if (_lastCtxTolerance.HasValue && ctxTolerance != _lastCtxTolerance.Value)
        {
            _tolerance = null;
        }
        _lastCtxTolerance = ctxTolerance;

        if (_lastCtxContiguous.HasValue && ctx.FillContiguous != _lastCtxContiguous.Value)
        {
            _contiguous = null;
        }
        _lastCtxContiguous = ctx.FillContiguous;

        int tolerance = _tolerance ?? ctxTolerance;
        bool contiguous = _contiguous ?? ctx.FillContiguous;

        Span<(int X, int Y)> seeds = stackalloc (int, int)[4];
        int seedCount = ctx.GetSymmetricPoints(x, y, seeds);
        SelectCore(ctx.ActiveLayer, seeds[..seedCount], tolerance, contiguous, ctx.Selection);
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
        _seedBuffer.Clear();
        _uniqueSeedColors.Clear();
    }

    public IReadOnlyList<(int X, int Y, PixelColor Color)> GetPreviewPixels(ToolContext ctx)
    {
        return Array.Empty<(int X, int Y, PixelColor Color)>();
    }

    /// <summary>
    /// Selects matching pixels from a layer starting at the specified coordinate.
    /// </summary>
    public IReadOnlyList<(int X, int Y)> Select(
        Layer layer,
        int startX,
        int startY,
        int tolerance = 0,
        bool contiguous = true,
        SelectionModel? selection = null)
    {
        ArgumentNullException.ThrowIfNull(layer);
        Span<(int X, int Y)> singleSeed = stackalloc (int, int)[1];
        singleSeed[0] = (startX, startY);
        return SelectCore(layer, singleSeed, tolerance, contiguous, selection);
    }

    /// <summary>
    /// Selects matching pixels from a layer using multiple seed coordinates (e.g., symmetry points).
    /// </summary>
    public IReadOnlyList<(int X, int Y)> Select(
        Layer layer,
        IEnumerable<(int X, int Y)> seeds,
        int tolerance = 0,
        bool contiguous = true,
        SelectionModel? selection = null)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(seeds);

        _seedBuffer.Clear();
        foreach (var s in seeds)
        {
            _seedBuffer.Add(s);
        }

        int count = _seedBuffer.Count;
        if (count == 0)
        {
            selection?.Clear();
            SelectedPixels = Array.Empty<(int X, int Y)>();
            return SelectedPixels;
        }

        var rented = count <= 16 ? null : ArrayPool<(int X, int Y)>.Shared.Rent(count);
        Span<(int X, int Y)> stackSeeds = stackalloc (int, int)[16];
        Span<(int X, int Y)> seedSpan = rented != null ? rented.AsSpan(0, count) : stackSeeds[..count];
        for (int i = 0; i < count; i++)
        {
            seedSpan[i] = _seedBuffer[i];
        }

        try
        {
            return SelectCore(layer, seedSpan, tolerance, contiguous, selection);
        }
        finally
        {
            _seedBuffer.Clear();
            if (rented != null)
            {
                ArrayPool<(int X, int Y)>.Shared.Return(rented);
            }
        }
    }

    private IReadOnlyList<(int X, int Y)> SelectCore(
        Layer layer,
        ReadOnlySpan<(int X, int Y)> seeds,
        int tolerance,
        bool contiguous,
        SelectionModel? selection)
    {
        int w = layer.Width;
        int h = layer.Height;
        int totalPixels = w * h;
        int clampedTolerance = Math.Clamp(tolerance, 0, 510);

        Span<(int X, int Y)> validSeeds = seeds.Length <= 8
            ? stackalloc (int, int)[seeds.Length]
            : new (int, int)[seeds.Length];
        int validSeedCount = 0;

        for (int i = 0; i < seeds.Length; i++)
        {
            var s = seeds[i];
            if ((uint)s.X < (uint)w && (uint)s.Y < (uint)h)
            {
                validSeeds[validSeedCount++] = s;
            }
        }

        if (validSeedCount == 0)
        {
            selection?.Clear();
            SelectedPixels = Array.Empty<(int X, int Y)>();
            return SelectedPixels;
        }

        var matched = new List<(int X, int Y)>();

        if (contiguous)
        {
            bool[] visited = ArrayPool<bool>.Shared.Rent(totalPixels);
            Array.Clear(visited, 0, totalPixels);
            _bfsQueue.Clear();

            try
            {
                for (int i = 0; i < validSeedCount; i++)
                {
                    var (sx, sy) = validSeeds[i];
                    int sIdx = sy * w + sx;
                    if (visited[sIdx])
                    {
                        continue;
                    }

                    var targetColor = layer.GetPixel(sx, sy);
                    visited[sIdx] = true;
                    _bfsQueue.Enqueue(sIdx);
                    matched.Add((sx, sy));

                    while (_bfsQueue.Count > 0)
                    {
                        int cur = _bfsQueue.Dequeue();
                        int cx = cur % w;
                        int cy = cur / w;

                        if (cx > 0) TryEnqueue(cx - 1, cy, w, layer, targetColor, clampedTolerance, visited, _bfsQueue, matched);
                        if (cx < w - 1) TryEnqueue(cx + 1, cy, w, layer, targetColor, clampedTolerance, visited, _bfsQueue, matched);
                        if (cy > 0) TryEnqueue(cx, cy - 1, w, layer, targetColor, clampedTolerance, visited, _bfsQueue, matched);
                        if (cy < h - 1) TryEnqueue(cx, cy + 1, w, layer, targetColor, clampedTolerance, visited, _bfsQueue, matched);
                    }
                }
            }
            finally
            {
                _bfsQueue.Clear();
                ArrayPool<bool>.Shared.Return(visited);
            }
        }
        else
        {
            _uniqueSeedColors.Clear();
            for (int i = 0; i < validSeedCount; i++)
            {
                var c = layer.GetPixel(validSeeds[i].X, validSeeds[i].Y);
                if (!_uniqueSeedColors.Contains(c))
                {
                    _uniqueSeedColors.Add(c);
                }
            }

            for (int gy = 0; gy < h; gy++)
            {
                for (int gx = 0; gx < w; gx++)
                {
                    var color = layer.GetPixel(gx, gy);
                    for (int s = 0; s < _uniqueSeedColors.Count; s++)
                    {
                        if (MatchesColor(color, _uniqueSeedColors[s], clampedTolerance))
                        {
                            matched.Add((gx, gy));
                            break;
                        }
                    }
                }
            }

            _uniqueSeedColors.Clear();
        }

        SelectedPixels = matched;

        if (selection != null)
        {
            if (matched.Count == 0)
            {
                selection.Clear();
            }
            else
            {
                int minX = int.MaxValue;
                int minY = int.MaxValue;
                int maxX = int.MinValue;
                int maxY = int.MinValue;

                for (int i = 0; i < matched.Count; i++)
                {
                    var pt = matched[i];
                    if (pt.X < minX) minX = pt.X;
                    if (pt.X > maxX) maxX = pt.X;
                    if (pt.Y < minY) minY = pt.Y;
                    if (pt.Y > maxY) maxY = pt.Y;
                }

                int rw = maxX - minX + 1;
                int rh = maxY - minY + 1;
                var bounds = new SKRectI(minX, minY, minX + rw, minY + rh);

                var selectionPixels = new PixelColor[rw * rh];
                var selectionMask = new bool[rw * rh];
                for (int i = 0; i < matched.Count; i++)
                {
                    var pt = matched[i];
                    int localIdx = (pt.Y - minY) * rw + (pt.X - minX);
                    selectionPixels[localIdx] = layer.GetPixel(pt.X, pt.Y);
                    selectionMask[localIdx] = true;
                }

                selection.Select(bounds, selectionPixels, selectionMask);
            }
        }

        return matched;
    }

    private static void TryEnqueue(
        int nx,
        int ny,
        int w,
        Layer layer,
        PixelColor targetColor,
        int clampedTolerance,
        bool[] visited,
        Queue<int> queue,
        List<(int X, int Y)> matched)
    {
        int nIdx = ny * w + nx;
        if (!visited[nIdx] && MatchesColor(layer.GetPixel(nx, ny), targetColor, clampedTolerance))
        {
            visited[nIdx] = true;
            queue.Enqueue(nIdx);
            matched.Add((nx, ny));
        }
    }

    private static bool MatchesColor(PixelColor a, PixelColor b, int tolerance)
    {
        if (tolerance == 0)
        {
            return a == b;
        }

        return PixelColor.Distance(a, b) <= tolerance;
    }
}
