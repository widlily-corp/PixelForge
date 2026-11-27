using PixelForge.Core.Algorithms;
using PixelForge.Core.History;
using PixelForge.Core.Models;
using PixelForge.Core.Patterns;

namespace PixelForge.Core.Tools;

/// <summary>
/// Freehand pattern brush tool that applies 8x8 bitmap pattern textures
/// with support for brush sizing, reflection symmetry, stroke stabilization, and pixel-perfect line cleanup.
/// </summary>
public class PatternBrushTool : ITool
{
    private readonly HashSet<int> _visited = new();
    private readonly List<PixelDelta> _deltas = new();
    private readonly List<StrokeStep> _steps = new();
    private readonly StrokeStabilizer _stabilizer = new();

    private bool _isDrawing;
    private int _lastX;
    private int _lastY;
    private int _brushSize = 1;

    public string Name => "Pattern Brush";
    public string Shortcut => "P";
    public string IconKey => "IconPatternBrush";

    /// <summary>
    /// Gets or sets the 8x8 pattern preset mask used for painting.
    /// </summary>
    public PatternPreset Pattern { get; set; } = PatternPresets.Checkerboard;

    /// <summary>
    /// Gets or sets the brush footprint diameter/extent in pixels (>= 1).
    /// </summary>
    public int BrushSize
    {
        get => _brushSize;
        set => _brushSize = Math.Max(1, value);
    }

    /// <summary>
    /// Gets or sets whether unset (0) pattern bits are painted using the secondary color.
    /// When <c>false</c>, unset bits are transparent/unmodified.
    /// </summary>
    public bool UseSecondaryColor { get; set; }

    /// <summary>
    /// Gets or sets whether pixel-perfect line cleanup is enabled (removes L-corner jaggies for 1px brush).
    /// </summary>
    public bool PixelPerfect { get; set; }

    /// <summary>
    /// Gets the stroke stabilizer providing exponential mouse smoothing.
    /// </summary>
    public StrokeStabilizer Stabilizer => _stabilizer;

    /// <summary>
    /// Gets or sets the stroke stabilizer smoothing strength (0 to 10).
    /// </summary>
    public int StabilizerStrength
    {
        get => _stabilizer.Strength;
        set => _stabilizer.Strength = value;
    }

    /// <summary>
    /// Initializes a new instance of <see cref="PatternBrushTool"/> with default settings.
    /// </summary>
    public PatternBrushTool()
    {
    }

    /// <summary>
    /// Initializes a new instance of <see cref="PatternBrushTool"/> with the specified pattern and brush size.
    /// </summary>
    /// <param name="pattern">The initial 8x8 pattern preset.</param>
    /// <param name="brushSize">Initial brush size in pixels.</param>
    public PatternBrushTool(PatternPreset pattern, int brushSize = 1) : this()
    {
        Pattern = pattern;
        BrushSize = brushSize;
    }

    /// <inheritdoc/>
    public void OnPointerDown(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (_isDrawing)
        {
            OnCanceled(ctx);
        }

        _visited.Clear();
        _deltas.Clear();
        _steps.Clear();
        _isDrawing = true;

        _stabilizer.Reset();
        if (_stabilizer.Strength > 0)
        {
            (x, y) = _stabilizer.Process(x, y);
        }

        _lastX = x;
        _lastY = y;

        if (DrawStep(ctx, x, y, applyToLayer: true))
        {
            ctx.ActiveLayer.Invalidate();
        }
    }

    /// <inheritdoc/>
    public void OnPointerMove(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_isDrawing)
        {
            return;
        }

        if (_stabilizer.Strength > 0)
        {
            (x, y) = _stabilizer.Process(x, y);
        }

        if (x == _lastX && y == _lastY)
        {
            return;
        }

        var state = new PatternStrokeState(this, ctx, applyToLayer: true, mutated: false);
        ToolDrawHelper.TraceLine(_lastX, _lastY, x, y, includeStart: false, ref state, static (ref PatternStrokeState s, int px, int py) =>
        {
            if (s.Tool.DrawStep(s.Ctx, px, py, s.ApplyToLayer))
            {
                s.Mutated = true;
            }
        });

        _lastX = x;
        _lastY = y;

        if (state.Mutated)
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

        if (_stabilizer.Strength > 0)
        {
            (x, y) = _stabilizer.Flush(x, y);
        }

        if (x != _lastX || y != _lastY)
        {
            var state = new PatternStrokeState(this, ctx, applyToLayer: false, mutated: false);
            ToolDrawHelper.TraceLine(_lastX, _lastY, x, y, includeStart: false, ref state, static (ref PatternStrokeState s, int px, int py) =>
            {
                s.Tool.DrawStep(s.Ctx, px, py, s.ApplyToLayer);
            });
        }

        ToolDrawHelper.CommitDrawCommand(ctx, _deltas, "Pattern Brush Stroke");

        _visited.Clear();
        _deltas.Clear();
        _steps.Clear();
        _stabilizer.Reset();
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
        _steps.Clear();
        _stabilizer.Reset();
        _isDrawing = false;
    }

    /// <inheritdoc/>
    public IReadOnlyList<(int X, int Y, PixelColor Color)> GetPreviewPixels(ToolContext ctx)
    {
        return Array.Empty<(int X, int Y, PixelColor Color)>();
    }

    private bool DrawStep(ToolContext ctx, int x, int y, bool applyToLayer)
    {
        bool mutated = false;

        if (PixelPerfect && _brushSize == 1)
        {
            if (_steps.Count >= 2)
            {
                var p0 = _steps[^2];
                var p1 = _steps[^1];

                if (PixelPerfectAlgorithm.IsCornerJaggie(p0.X, p0.Y, p1.X, p1.Y, x, y))
                {
                    if (RollbackStep(ctx, p1))
                    {
                        mutated = true;
                    }
                    _steps.RemoveAt(_steps.Count - 1);
                }
            }
        }

        int deltaStart = _deltas.Count;
        PlotBrushFootprint(ctx, x, y, applyToLayer);
        if (_deltas.Count > deltaStart)
        {
            mutated = true;
        }

        if (PixelPerfect && _brushSize == 1)
        {
            _steps.Add(new StrokeStep(x, y, deltaStart));
        }

        return mutated;
    }

    private bool RollbackStep(ToolContext ctx, StrokeStep step)
    {
        bool reverted = false;
        int width = ctx.Canvas.Width;

        for (int i = _deltas.Count - 1; i >= step.DeltaStartIndex; i--)
        {
            var delta = _deltas[i];
            ctx.ActiveLayer.SetPixelRaw(delta.X, delta.Y, delta.OldColor);
            _visited.Remove(delta.Y * width + delta.X);
            _deltas.RemoveAt(i);
            reverted = true;
        }

        return reverted;
    }

    private void PlotBrushFootprint(ToolContext ctx, int centerX, int centerY, bool applyToLayer)
    {
        var plotState = (Tool: this, Ctx: ctx, Apply: applyToLayer);

        if (_brushSize == 1)
        {
            ctx.ForEachSymmetricPoint(centerX, centerY, ref plotState, static (ref (PatternBrushTool Tool, ToolContext Ctx, bool Apply) s, int px, int py) =>
            {
                s.Tool.PlotSymmetricPoint(s.Ctx, px, py, s.Apply);
            });
            return;
        }

        int radius = (_brushSize - 1) / 2;
        int startX = centerX - radius;
        int endX = startX + _brushSize;
        int startY = centerY - radius;
        int endY = startY + _brushSize;

        for (int y = startY; y < endY; y++)
        {
            for (int x = startX; x < endX; x++)
            {
                ctx.ForEachSymmetricPoint(x, y, ref plotState, static (ref (PatternBrushTool Tool, ToolContext Ctx, bool Apply) s, int px, int py) =>
                {
                    s.Tool.PlotSymmetricPoint(s.Ctx, px, py, s.Apply);
                });
            }
        }
    }

    private void PlotSymmetricPoint(ToolContext ctx, int px, int py, bool applyToLayer)
    {
        if (ctx.Selection.IsActive && !ctx.Selection.Contains(px, py))
        {
            return;
        }

        int index = py * ctx.Canvas.Width + px;
        if (_visited.Contains(index))
        {
            return;
        }

        bool isSet = Pattern.IsPixelSet(px, py);
        if (!isSet && !UseSecondaryColor)
        {
            return;
        }

        _visited.Add(index);
        var newColor = isSet ? ctx.PrimaryColor : ctx.SecondaryColor;
        var oldColor = ctx.ActiveLayer.GetPixel(px, py);

        if (ctx.ActiveLayer.IsAlphaLocked && oldColor.A == 0)
        {
            return;
        }

        if (oldColor != newColor)
        {
            _deltas.Add(new PixelDelta(px, py, oldColor, newColor));
            if (applyToLayer)
            {
                ctx.ActiveLayer.SetPixelRaw(px, py, newColor);
            }
        }
    }

    private struct PatternStrokeState(PatternBrushTool tool, ToolContext ctx, bool applyToLayer, bool mutated)
    {
        public PatternBrushTool Tool = tool;
        public ToolContext Ctx = ctx;
        public bool ApplyToLayer = applyToLayer;
        public bool Mutated = mutated;
    }

    private readonly struct StrokeStep
    {
        public int X { get; }
        public int Y { get; }
        public int DeltaStartIndex { get; }

        public StrokeStep(int x, int y, int deltaStartIndex)
        {
            X = x;
            Y = y;
            DeltaStartIndex = deltaStartIndex;
        }
    }
}
