using PixelForge.Core.History;
using PixelForge.Core.Models;

namespace PixelForge.Core.Tools;

/// <summary>
/// Line tool that renders rasterized line segments using Bresenham's algorithm with live preview and symmetry.
/// </summary>
public class LineTool : ITool
{
    private bool _isDragging;
    private int _startX;
    private int _startY;
    private int _currentX;
    private int _currentY;
    private readonly List<(int X, int Y, PixelColor Color)> _previewPixels = new();
    private readonly HashSet<int> _previewVisited = new();
    private readonly List<PixelDelta> _deltas = new();
    private readonly HashSet<int> _drawVisited = new();

    public string Name => "Line";
    public string Shortcut => "L";
    public string IconKey => "IconLine";

    public void OnPointerDown(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        _isDragging = true;
        _startX = x;
        _startY = y;
        _currentX = x;
        _currentY = y;

        UpdatePreview(ctx);
    }

    public void OnPointerMove(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_isDragging)
        {
            return;
        }

        _currentX = x;
        _currentY = y;
        UpdatePreview(ctx);
    }

    public void OnPointerUp(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_isDragging)
        {
            return;
        }

        _currentX = x;
        _currentY = y;

        _deltas.Clear();
        _drawVisited.Clear();

        var state = (Tool: this, Ctx: ctx, IsPreview: false);
        ToolDrawHelper.TraceLine(_startX, _startY, _currentX, _currentY, includeStart: true, ref state, static (ref (LineTool Tool, ToolContext Ctx, bool IsPreview) s, int px, int py) =>
        {
            s.Tool.PlotPoint(s.Ctx, px, py, s.IsPreview);
        });

        ToolDrawHelper.CommitDrawCommand(ctx, _deltas, "Draw Line");

        _isDragging = false;
        _previewPixels.Clear();
        _previewVisited.Clear();
        _deltas.Clear();
        _drawVisited.Clear();
    }

    public void OnCanceled(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        _isDragging = false;
        _previewPixels.Clear();
        _previewVisited.Clear();
        _deltas.Clear();
        _drawVisited.Clear();
    }

    public IReadOnlyList<(int X, int Y, PixelColor Color)> GetPreviewPixels(ToolContext ctx)
    {
        return _isDragging ? _previewPixels : Array.Empty<(int X, int Y, PixelColor Color)>();
    }

    private void UpdatePreview(ToolContext ctx)
    {
        _previewPixels.Clear();
        _previewVisited.Clear();

        var state = (Tool: this, Ctx: ctx, IsPreview: true);
        ToolDrawHelper.TraceLine(_startX, _startY, _currentX, _currentY, includeStart: true, ref state, static (ref (LineTool Tool, ToolContext Ctx, bool IsPreview) s, int px, int py) =>
        {
            s.Tool.PlotPoint(s.Ctx, px, py, s.IsPreview);
        });
    }

    private void PlotPoint(ToolContext ctx, int x, int y, bool isPreview)
    {
        var state = (Tool: this, Ctx: ctx, IsPreview: isPreview);
        ctx.ForEachSymmetricPoint(x, y, ref state, static (ref (LineTool Tool, ToolContext Ctx, bool IsPreview) s, int px, int py) =>
        {
            if (s.IsPreview)
            {
                ToolDrawHelper.TryAddPreviewPixel(s.Ctx, px, py, s.Tool._previewVisited, s.Tool._previewPixels, s.Ctx.PrimaryColor);
            }
            else
            {
                ToolDrawHelper.TryPlotSingle(s.Ctx, px, py, s.Tool._drawVisited, s.Tool._deltas, s.Ctx.PrimaryColor, applyToLayer: false);
            }
        });
    }
}
