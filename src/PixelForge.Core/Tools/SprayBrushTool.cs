using PixelForge.Core.History;
using PixelForge.Core.Models;

namespace PixelForge.Core.Tools;

/// <summary>
/// Freehand noise and texture spray brush tool.
/// Scatters pixels within a circular spray radius according to a density probability threshold.
/// </summary>
public class SprayBrushTool : ITool
{
    private readonly HashSet<int> _visited = new();
    private readonly List<PixelDelta> _deltas = new();
    private readonly List<(int X, int Y, PixelColor Color)> _previewPixels = new();
    private readonly HashSet<int> _previewVisited = new();
    private readonly Random _random;

    private int? _radius;
    private int? _lastCtxRadius;
    private float? _density;
    private float? _lastCtxDensity;
    private bool _isDrawing;
    private int _lastX;
    private int _lastY;
    private int _stepDist;

    /// <summary>
    /// Gets the display name of the tool.
    /// </summary>
    public string Name => "Spray Brush";

    /// <summary>
    /// Gets the tooltip explaining tool behavior.
    /// </summary>
    public string Tooltip => "Texture Spray / Noise Brush";

    /// <summary>
    /// Gets the keyboard shortcut key for activating this tool.
    /// </summary>
    public string Shortcut => "A";

    /// <summary>
    /// Gets the vector icon key for this tool.
    /// </summary>
    public string IconKey => "IconSprayBrush";

    /// <summary>
    /// Gets or sets the spray scatter radius in pixels (clamped between 1 and 16).
    /// </summary>
    public int Radius
    {
        get => _radius ?? _lastCtxRadius ?? 4;
        set => _radius = Math.Clamp(value, 1, 16);
    }

    /// <summary>
    /// Gets or sets the spray particle density probability (clamped between 0.0 and 1.0).
    /// </summary>
    public float Density
    {
        get => _density ?? _lastCtxDensity ?? 0.25f;
        set => _density = Math.Clamp(value, 0f, 1f);
    }

    /// <summary>
    /// Gets or sets whether the brush paints with the primary color (true) or secondary color (false).
    /// </summary>
    public bool IsPrimary { get; set; } = true;

    /// <summary>
    /// Initializes a new instance of <see cref="SprayBrushTool"/> with an optional random seed.
    /// </summary>
    /// <param name="seed">Optional seed for deterministic pseudo-random scattering (useful in tests).</param>
    public SprayBrushTool(int? seed = null)
    {
        _random = seed.HasValue ? new Random(seed.Value) : new Random();
    }

    /// <summary>
    /// Initiates a spray stroke with explicit primary / secondary color selection.
    /// </summary>
    /// <param name="ctx">The active tool context.</param>
    /// <param name="x">The pointer X coordinate.</param>
    /// <param name="y">The pointer Y coordinate.</param>
    /// <param name="isPrimary"><c>true</c> to use primary color; <c>false</c> for secondary color.</param>
    public void OnPointerDown(ToolContext ctx, int x, int y, bool isPrimary)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (_isDrawing)
        {
            OnCanceled(ctx);
        }

        IsPrimary = isPrimary;
        _visited.Clear();
        _deltas.Clear();
        _isDrawing = true;
        _lastX = x;
        _lastY = y;
        _stepDist = 0;

        int beforeCount = _deltas.Count;
        SprayAt(ctx, x, y, applyToLayer: true);
        if (_deltas.Count > beforeCount)
        {
            ctx.ActiveLayer.Invalidate();
        }
    }

    /// <inheritdoc/>
    public void OnPointerDown(ToolContext ctx, int x, int y)
    {
        OnPointerDown(ctx, x, y, IsPrimary);
    }

    /// <inheritdoc/>
    public void OnPointerMove(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_isDrawing || (x == _lastX && y == _lastY))
        {
            return;
        }

        int beforeCount = _deltas.Count;
        int interval = Math.Max(1, GetRadius(ctx) / 2);
        var state = new SprayStrokeState(this, ctx, interval, applyToLayer: true);
        ToolDrawHelper.TraceLine(_lastX, _lastY, x, y, includeStart: false, ref state, static (ref SprayStrokeState s, int px, int py) =>
        {
            s.Tool._stepDist++;
            if (s.Tool._stepDist >= s.Interval)
            {
                s.Tool.SprayAt(s.Ctx, px, py, s.ApplyToLayer);
                s.Tool._stepDist = 0;
            }
        });

        _lastX = x;
        _lastY = y;

        if (_deltas.Count > beforeCount)
        {
            ctx.ActiveLayer.Invalidate();
        }
    }

    /// <inheritdoc/>
    public void OnPointerUp(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_isDrawing)
        {
            return;
        }

        if (x != _lastX || y != _lastY)
        {
            int interval = Math.Max(1, GetRadius(ctx) / 2);
            var state = new SprayStrokeState(this, ctx, interval, applyToLayer: false);
            ToolDrawHelper.TraceLine(_lastX, _lastY, x, y, includeStart: false, ref state, static (ref SprayStrokeState s, int px, int py) =>
            {
                s.Tool._stepDist++;
                if (s.Tool._stepDist >= s.Interval)
                {
                    s.Tool.SprayAt(s.Ctx, px, py, s.ApplyToLayer);
                    s.Tool._stepDist = 0;
                }
            });

            if (_stepDist > 0)
            {
                SprayAt(ctx, x, y, applyToLayer: false);
                _stepDist = 0;
            }
        }

        ToolDrawHelper.CommitDrawCommand(ctx, _deltas, "Spray Brush Stroke");

        _visited.Clear();
        _deltas.Clear();
        _previewPixels.Clear();
        _previewVisited.Clear();
        _stepDist = 0;
        _isDrawing = false;
    }

    /// <inheritdoc/>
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
        _previewPixels.Clear();
        _previewVisited.Clear();
        _stepDist = 0;
        _isDrawing = false;
    }

    /// <inheritdoc/>
    public IReadOnlyList<(int X, int Y, PixelColor Color)> GetPreviewPixels(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_isDrawing)
        {
            return Array.Empty<(int X, int Y, PixelColor Color)>();
        }

        _previewPixels.Clear();
        _previewVisited.Clear();

        int radius = GetRadius(ctx);
        int r2 = radius * radius;
        var drawColor = IsPrimary ? ctx.PrimaryColor : ctx.SecondaryColor;
        var state = (Tool: this, Ctx: ctx, Color: drawColor);

        for (int dy = -radius; dy <= radius; dy++)
        {
            for (int dx = -radius; dx <= radius; dx++)
            {
                if (dx * dx + dy * dy > r2)
                {
                    continue;
                }

                int absDx = Math.Abs(dx);
                int absDy = Math.Abs(dy);
                bool isBoundary = (absDx + 1) * (absDx + 1) + absDy * absDy > r2 ||
                                  absDx * absDx + (absDy + 1) * (absDy + 1) > r2;
                if (!isBoundary)
                {
                    continue;
                }

                ctx.ForEachSymmetricPoint(_lastX + dx, _lastY + dy, ref state, static (ref (SprayBrushTool Tool, ToolContext Ctx, PixelColor Color) s, int px, int py) =>
                {
                    int idx = py * s.Ctx.Canvas.Width + px;
                    if (s.Tool._previewVisited.Add(idx))
                    {
                        s.Tool._previewPixels.Add((px, py, s.Color));
                    }
                });
            }
        }

        return _previewPixels;
    }

    private int GetRadius(ToolContext ctx)
    {
        int clampedCtx = Math.Clamp(ctx.SprayRadius, 1, 16);
        if (_lastCtxRadius.HasValue && clampedCtx != _lastCtxRadius.Value)
        {
            _radius = null;
        }

        _lastCtxRadius = clampedCtx;
        return _radius ?? clampedCtx;
    }

    private float GetDensity(ToolContext ctx)
    {
        float clampedCtx = Math.Clamp(ctx.SprayDensity, 0f, 1f);
        if (_lastCtxDensity.HasValue && MathF.Abs(clampedCtx - _lastCtxDensity.Value) > 0.0001f)
        {
            _density = null;
        }

        _lastCtxDensity = clampedCtx;
        return _density ?? clampedCtx;
    }

    private void SprayAt(ToolContext ctx, int cx, int cy, bool applyToLayer)
    {
        int radius = GetRadius(ctx);
        float density = GetDensity(ctx);
        if (density <= 0f)
        {
            return;
        }

        var drawColor = IsPrimary ? ctx.PrimaryColor : ctx.SecondaryColor;
        int r2 = radius * radius;
        int w = ctx.Canvas.Width;
        int h = ctx.Canvas.Height;
        var state = (Tool: this, Ctx: ctx, Color: drawColor, Apply: applyToLayer);

        for (int dy = -radius; dy <= radius; dy++)
        {
            int py = cy + dy;
            if ((uint)py >= (uint)h)
            {
                continue;
            }

            for (int dx = -radius; dx <= radius; dx++)
            {
                if (dx * dx + dy * dy > r2)
                {
                    continue;
                }

                int px = cx + dx;
                if ((uint)px >= (uint)w)
                {
                    continue;
                }

                if (density >= 1.0f || _random.NextSingle() < density)
                {
                    ctx.ForEachSymmetricPoint(px, py, ref state, static (ref (SprayBrushTool Tool, ToolContext Ctx, PixelColor Color, bool Apply) s, int sx, int sy) =>
                    {
                        ToolDrawHelper.TryPlotSingle(s.Ctx, sx, sy, s.Tool._visited, s.Tool._deltas, s.Color, s.Apply);
                    });
                }
            }
        }
    }

    private struct SprayStrokeState(SprayBrushTool tool, ToolContext ctx, int interval, bool applyToLayer)
    {
        public SprayBrushTool Tool = tool;
        public ToolContext Ctx = ctx;
        public int Interval = interval;
        public bool ApplyToLayer = applyToLayer;
    }
}
