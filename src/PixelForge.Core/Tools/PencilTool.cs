using PixelForge.Core.Algorithms;
using PixelForge.Core.History;
using PixelForge.Core.Models;

namespace PixelForge.Core.Tools;

/// <summary>
/// Continuous freehand drawing tool with Bresenham interpolation between pointer events, reflection symmetry,
/// and optional Pixel-Perfect jaggie elimination.
/// </summary>
public class PencilTool : ITool
{
    private readonly HashSet<int> _visited = new();
    private readonly List<PixelDelta> _deltas = new();
    private readonly List<StrokeStep> _steps = new();
    private bool _isDrawing;
    private int _lastX;
    private int _lastY;

    public string Name => "Pencil";
    public string Shortcut => "B";
    public string IconKey => "IconPencil";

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
        _lastX = x;
        _lastY = y;

        int beforeCount = _deltas.Count;
        DrawStep(ctx, x, y, applyToLayer: true);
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

        var state = new StrokeState(this, ctx, applyToLayer: true, mutated: false);
        ToolDrawHelper.TraceLine(_lastX, _lastY, x, y, includeStart: false, ref state, static (ref StrokeState s, int px, int py) =>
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

    public void OnPointerUp(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_isDrawing)
        {
            return;
        }

        if (x != _lastX || y != _lastY)
        {
            bool applyDirectly = ctx.History == null;
            var state = new StrokeState(this, ctx, applyDirectly, mutated: false);
            ToolDrawHelper.TraceLine(_lastX, _lastY, x, y, includeStart: false, ref state, static (ref StrokeState s, int px, int py) =>
            {
                s.Tool.DrawStep(s.Ctx, px, py, s.ApplyToLayer);
            });
        }

        ToolDrawHelper.CommitDrawCommand(ctx, _deltas, "Pencil Stroke");

        _visited.Clear();
        _deltas.Clear();
        _steps.Clear();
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
        _steps.Clear();
        _isDrawing = false;
    }

    public IReadOnlyList<(int X, int Y, PixelColor Color)> GetPreviewPixels(ToolContext ctx)
    {
        return Array.Empty<(int X, int Y, PixelColor Color)>();
    }

    private bool DrawStep(ToolContext ctx, int x, int y, bool applyToLayer)
    {
        bool mutated = false;

        if (ctx.IsPixelPerfect)
        {
            if (_steps.Count > 0 && _steps[^1].X == x && _steps[^1].Y == y)
            {
                return false;
            }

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
        var plotState = (Tool: this, Ctx: ctx, Apply: applyToLayer);
        ctx.ForEachSymmetricPoint(x, y, ref plotState, static (ref (PencilTool Tool, ToolContext Ctx, bool Apply) s, int px, int py) =>
        {
            ToolDrawHelper.TryPlotSingle(s.Ctx, px, py, s.Tool._visited, s.Tool._deltas, s.Ctx.PrimaryColor, s.Apply);
        });

        if (_deltas.Count > deltaStart)
        {
            mutated = true;
        }

        if (ctx.IsPixelPerfect)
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

    private struct StrokeState(PencilTool tool, ToolContext ctx, bool applyToLayer, bool mutated)
    {
        public PencilTool Tool = tool;
        public ToolContext Ctx = ctx;
        public bool ApplyToLayer = applyToLayer;
        public bool Mutated = mutated;
    }

    private readonly struct StrokeStep(int x, int y, int deltaStartIndex)
    {
        public int X { get; } = x;
        public int Y { get; } = y;
        public int DeltaStartIndex { get; } = deltaStartIndex;
    }
}
