using PixelForge.Core.History;
using PixelForge.Core.Models;

namespace PixelForge.Core.Tools;

/// <summary>
/// Rectangle drawing tool supporting both outline and solid filled modes, with live preview and symmetry.
/// </summary>
public class RectangleTool : ITool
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

    public string Name => "Rectangle";
    public string Shortcut => "U";
    public string IconKey => "IconRectangle";

    /// <summary>
    /// Gets or sets whether to draw a filled rectangle or an outline.
    /// </summary>
    public bool IsFilled { get; set; }

    public RectangleTool(bool isFilled = false)
    {
        IsFilled = isFilled;
    }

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

        DrawRectanglePoints(ctx, _startX, _startY, _currentX, _currentY, IsFilled, isPreview: false);

        ToolDrawHelper.CommitDrawCommand(ctx, _deltas, IsFilled ? "Draw Filled Rectangle" : "Draw Rectangle Outline");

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

        DrawRectanglePoints(ctx, _startX, _startY, _currentX, _currentY, IsFilled, isPreview: true);
    }

    private void DrawRectanglePoints(ToolContext ctx, int x0, int y0, int x1, int y1, bool isFilled, bool isPreview)
    {
        int minX = Math.Min(x0, x1);
        int maxX = Math.Max(x0, x1);
        int minY = Math.Min(y0, y1);
        int maxY = Math.Max(y0, y1);

        if (isFilled)
        {
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    PlotPoint(ctx, x, y, isPreview);
                }
            }
        }
        else
        {
            for (int x = minX; x <= maxX; x++)
            {
                PlotPoint(ctx, x, minY, isPreview);
                if (minY != maxY)
                {
                    PlotPoint(ctx, x, maxY, isPreview);
                }
            }

            for (int y = minY + 1; y < maxY; y++)
            {
                PlotPoint(ctx, minX, y, isPreview);
                if (minX != maxX)
                {
                    PlotPoint(ctx, maxX, y, isPreview);
                }
            }
        }
    }

    private void PlotPoint(ToolContext ctx, int x, int y, bool isPreview)
    {
        var state = (Tool: this, Ctx: ctx, IsPreview: isPreview);
        ctx.ForEachSymmetricPoint(x, y, ref state, static (ref (RectangleTool Tool, ToolContext Ctx, bool IsPreview) s, int px, int py) =>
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
