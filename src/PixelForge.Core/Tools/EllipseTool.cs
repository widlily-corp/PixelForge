using PixelForge.Core.History;
using PixelForge.Core.Models;

namespace PixelForge.Core.Tools;

/// <summary>
/// Ellipse tool supporting midpoint rasterization for outline and filled modes, live preview, and symmetry.
/// </summary>
public class EllipseTool : ITool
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
    private readonly Dictionary<int, (int MinX, int MaxX)> _rowExtents = new();

    public string Name => "Ellipse";
    public string Shortcut => "C";
    public string IconKey => "IconEllipse";

    /// <summary>
    /// Gets or sets whether to render a solid filled ellipse or an outline.
    /// </summary>
    public bool IsFilled { get; set; }

    public EllipseTool(bool isFilled = false)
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

        DrawEllipsePoints(ctx, _startX, _startY, _currentX, _currentY, IsFilled, isPreview: false);

        ToolDrawHelper.CommitDrawCommand(ctx, _deltas, IsFilled ? "Draw Filled Ellipse" : "Draw Ellipse Outline");

        _isDragging = false;
        _previewPixels.Clear();
        _previewVisited.Clear();
        _deltas.Clear();
        _drawVisited.Clear();
        _rowExtents.Clear();
    }

    public void OnCanceled(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        _isDragging = false;
        _previewPixels.Clear();
        _previewVisited.Clear();
        _deltas.Clear();
        _drawVisited.Clear();
        _rowExtents.Clear();
    }

    public IReadOnlyList<(int X, int Y, PixelColor Color)> GetPreviewPixels(ToolContext ctx)
    {
        return _isDragging ? _previewPixels : Array.Empty<(int X, int Y, PixelColor Color)>();
    }

    private void UpdatePreview(ToolContext ctx)
    {
        _previewPixels.Clear();
        _previewVisited.Clear();

        DrawEllipsePoints(ctx, _startX, _startY, _currentX, _currentY, IsFilled, isPreview: true);
    }

    private void PlotPoint(ToolContext ctx, int x, int y, bool isPreview)
    {
        var state = (Tool: this, Ctx: ctx, IsPreview: isPreview);
        ctx.ForEachSymmetricPoint(x, y, ref state, static (ref (EllipseTool Tool, ToolContext Ctx, bool IsPreview) s, int px, int py) =>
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

    private void RecordOrPlot(ToolContext ctx, int px, int py, bool isFilled, bool isPreview)
    {
        if (isFilled)
        {
            if (_rowExtents.TryGetValue(py, out var extent))
            {
                _rowExtents[py] = (Math.Min(extent.MinX, px), Math.Max(extent.MaxX, px));
            }
            else
            {
                _rowExtents[py] = (px, px);
            }
        }
        else
        {
            PlotPoint(ctx, px, py, isPreview);
        }
    }

    private void DrawEllipsePoints(ToolContext ctx, int x0, int y0, int x1, int y1, bool isFilled, bool isPreview)
    {
        int minX = Math.Min(x0, x1);
        int maxX = Math.Max(x0, x1);
        int minY = Math.Min(y0, y1);
        int maxY = Math.Max(y0, y1);

        if (minX == maxX)
        {
            for (int y = minY; y <= maxY; y++)
            {
                PlotPoint(ctx, minX, y, isPreview);
            }
            return;
        }

        if (minY == maxY)
        {
            for (int x = minX; x <= maxX; x++)
            {
                PlotPoint(ctx, x, minY, isPreview);
            }
            return;
        }

        _rowExtents.Clear();

        // Alois Zingl Midpoint Ellipse Algorithm
        long a = Math.Abs(maxX - minX);
        long b = Math.Abs(maxY - minY);
        long b1 = b & 1;
        long dx = 4 * (1 - a) * b * b;
        long dy = 4 * (b1 + 1) * a * a;
        long err = dx + dy + b1 * a * a;
        long e2;

        int curX0 = minX;
        int curY0 = minY + (int)((b + 1) / 2);
        int curX1 = maxX;
        int curY1 = curY0 - (int)b1;

        a *= 8 * a;
        b1 = 8 * b * b;

        do
        {
            RecordOrPlot(ctx, curX1, curY0, isFilled, isPreview);
            RecordOrPlot(ctx, curX0, curY0, isFilled, isPreview);
            RecordOrPlot(ctx, curX0, curY1, isFilled, isPreview);
            RecordOrPlot(ctx, curX1, curY1, isFilled, isPreview);

            e2 = 2 * err;
            if (e2 <= dy)
            {
                curY0++;
                curY1--;
                err += dy += a;
            }

            if (e2 >= dx || 2 * err > dy)
            {
                curX0++;
                curX1--;
                err += dx += b1;
            }
        } while (curX0 <= curX1);

        while (curY0 - curY1 <= b)
        {
            RecordOrPlot(ctx, curX0 - 1, curY0, isFilled, isPreview);
            RecordOrPlot(ctx, curX1 + 1, curY0++, isFilled, isPreview);
            RecordOrPlot(ctx, curX0 - 1, curY1, isFilled, isPreview);
            RecordOrPlot(ctx, curX1 + 1, curY1--, isFilled, isPreview);
        }

        if (isFilled)
        {
            foreach (var (rowY, (rowMinX, rowMaxX)) in _rowExtents)
            {
                for (int px = rowMinX; px <= rowMaxX; px++)
                {
                    PlotPoint(ctx, px, rowY, isPreview);
                }
            }
        }
    }
}
