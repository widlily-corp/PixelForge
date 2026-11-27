using System.Buffers;
using PixelForge.Core.History;
using PixelForge.Core.Models;

namespace PixelForge.Core.Tools;

/// <summary>
/// Type of gradient transition.
/// </summary>
public enum GradientType
{
    Linear,
    Radial
}

/// <summary>
/// Tool for drawing linear and radial retro dithered or smooth pixel gradients.
/// </summary>
public class GradientTool : ITool
{
    private bool _isDragging;
    private int _startX;
    private int _startY;
    private int _endX;
    private int _endY;
    private readonly List<(int X, int Y, PixelColor Color)> _previewList = new();
    private readonly List<PixelDelta> _deltas = new();

    public string Name => "Gradient";
    public string Shortcut => "T";
    public string IconKey => "IconGradient";

    public GradientType Type { get; set; } = GradientType.Linear;

    /// <summary>
    /// Optional sequence of color stops for multi-stop gradients. If empty, uses Primary and Secondary colors.
    /// </summary>
    public IReadOnlyList<GradientStop> Stops { get; set; } = Array.Empty<GradientStop>();

    public void OnPointerDown(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        _isDragging = true;
        _startX = x;
        _startY = y;
        _endX = x;
        _endY = y;
        UpdatePreview(ctx);
    }

    public void OnPointerMove(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_isDragging)
        {
            return;
        }

        _endX = x;
        _endY = y;
        UpdatePreview(ctx);
    }

    public void OnPointerUp(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_isDragging)
        {
            return;
        }

        _endX = x;
        _endY = y;
        _isDragging = false;
        _previewList.Clear();

        ApplyGradient(ctx);
    }

    public void OnCanceled(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        _isDragging = false;
        _previewList.Clear();
        _deltas.Clear();
    }

    public IReadOnlyList<(int X, int Y, PixelColor Color)> GetPreviewPixels(ToolContext ctx)
    {
        return _isDragging ? _previewList : Array.Empty<(int X, int Y, PixelColor Color)>();
    }

    private void UpdatePreview(ToolContext ctx)
    {
        _previewList.Clear();
        ComputeGradient(ctx, isPreview: true);
    }

    private void ApplyGradient(ToolContext ctx)
    {
        _deltas.Clear();
        ComputeGradient(ctx, isPreview: false);
        ToolDrawHelper.CommitDrawCommand(ctx, _deltas, "Gradient Fill");
        _deltas.Clear();
    }

    private void ComputeGradient(ToolContext ctx, bool isPreview)
    {
        int w = ctx.Canvas.Width;
        int h = ctx.Canvas.Height;
        var selection = ctx.Selection;

        int offsetX = selection.IsFloating ? selection.OffsetX : 0;
        int offsetY = selection.IsFloating ? selection.OffsetY : 0;
        int minX = selection.IsActive ? Math.Clamp(selection.Bounds.Left + offsetX, 0, w) : 0;
        int maxX = selection.IsActive ? Math.Clamp(selection.Bounds.Right + offsetX, 0, w) : w;
        int minY = selection.IsActive ? Math.Clamp(selection.Bounds.Top + offsetY, 0, h) : 0;
        int maxY = selection.IsActive ? Math.Clamp(selection.Bounds.Bottom + offsetY, 0, h) : h;

        float dx = _endX - _startX;
        float dy = _endY - _startY;
        float lengthSq = dx * dx + dy * dy;
        float radius = MathF.Sqrt(lengthSq);

        var pattern = ctx.ActiveDitherPattern;
        bool isLinear = Type == GradientType.Linear;

        // Pre-sort stops once per gradient pass if needed
        GradientStop[]? rentedSorted = null;
        IReadOnlyList<GradientStop>? stopsToUse = Stops;
        if (Stops is { Count: > 1 } && !AreStopsSorted(Stops))
        {
            rentedSorted = ArrayPool<GradientStop>.Shared.Rent(Stops.Count);
            for (int i = 0; i < Stops.Count; i++)
            {
                rentedSorted[i] = Stops[i];
            }
            Array.Sort(rentedSorted, 0, Stops.Count, StopPositionComparer.Instance);
            stopsToUse = new ArraySegment<GradientStop>(rentedSorted, 0, Stops.Count);
        }

        try
        {
            for (int py = minY; py < maxY; py++)
            {
                for (int px = minX; px < maxX; px++)
                {
                    if (selection.IsActive && !selection.Contains(px, py))
                    {
                        continue;
                    }

                    var oldColor = ctx.ActiveLayer.GetPixel(px, py);
                    if (ctx.ActiveLayer.IsAlphaLocked && oldColor.A == 0)
                    {
                        continue;
                    }

                    float t;
                    if (isLinear)
                    {
                        if (lengthSq <= 0.0001f)
                        {
                            t = 0f;
                        }
                        else
                        {
                            float uX = px - _startX;
                            float uY = py - _startY;
                            t = Math.Clamp((uX * dx + uY * dy) / lengthSq, 0f, 1f);
                        }
                    }
                    else
                    {
                        if (radius <= 0.0001f)
                        {
                            t = 0f;
                        }
                        else
                        {
                            float dist = MathF.Sqrt((px - _startX) * (px - _startX) + (py - _startY) * (py - _startY));
                            t = Math.Clamp(dist / radius, 0f, 1f);
                        }
                    }

                    PixelColor newColor = EvaluateSortedStops(stopsToUse, t, pattern, px, py, ctx.PrimaryColor, ctx.SecondaryColor);

                    if (isPreview)
                    {
                        _previewList.Add((px, py, newColor));
                    }
                    else if (oldColor != newColor)
                    {
                        _deltas.Add(new PixelDelta(px, py, oldColor, newColor));
                    }
                }
            }
        }
        finally
        {
            if (rentedSorted != null)
            {
                ArrayPool<GradientStop>.Shared.Return(rentedSorted);
            }
        }
    }

    /// <summary>
    /// Evaluates the color at position t along the gradient vector with optional dithering and multi-stop support.
    /// </summary>
    public static PixelColor EvaluateColor(
        IReadOnlyList<GradientStop>? stops,
        float t,
        DitherPattern pattern,
        int px,
        int py,
        PixelColor fallbackPrimary,
        PixelColor fallbackSecondary)
    {
        if (stops == null || stops.Count <= 1 || AreStopsSorted(stops))
        {
            return EvaluateSortedStops(stops, t, pattern, px, py, fallbackPrimary, fallbackSecondary);
        }

        if (stops.Count <= 32)
        {
            Span<GradientStop> sorted = stackalloc GradientStop[stops.Count];
            for (int i = 0; i < stops.Count; i++)
            {
                sorted[i] = stops[i];
            }
            sorted.Sort(StopPositionComparer.Instance);
            return EvaluateSortedStopsSpan(sorted, t, pattern, px, py, fallbackPrimary, fallbackSecondary);
        }

        var rented = ArrayPool<GradientStop>.Shared.Rent(stops.Count);
        try
        {
            for (int i = 0; i < stops.Count; i++)
            {
                rented[i] = stops[i];
            }
            Array.Sort(rented, 0, stops.Count, StopPositionComparer.Instance);
            return EvaluateSortedStopsSpan(rented.AsSpan(0, stops.Count), t, pattern, px, py, fallbackPrimary, fallbackSecondary);
        }
        finally
        {
            ArrayPool<GradientStop>.Shared.Return(rented);
        }
    }

    private static bool AreStopsSorted(IReadOnlyList<GradientStop> stops)
    {
        for (int i = 0; i < stops.Count - 1; i++)
        {
            if (stops[i].Position > stops[i + 1].Position)
            {
                return false;
            }
        }
        return true;
    }

    private static PixelColor EvaluateSortedStops(
        IReadOnlyList<GradientStop>? stops,
        float t,
        DitherPattern pattern,
        int px,
        int py,
        PixelColor fallbackPrimary,
        PixelColor fallbackSecondary)
    {
        t = Math.Clamp(t, 0f, 1f);

        if (stops == null || stops.Count == 0)
        {
            if (pattern == DitherPattern.None)
            {
                return PixelColor.Lerp(fallbackPrimary, fallbackSecondary, t);
            }

            bool useSecondary = DitherHelper.ShouldPlot(px, py, pattern, t);
            return useSecondary ? fallbackSecondary : fallbackPrimary;
        }

        if (stops.Count == 1 || t <= stops[0].Position)
        {
            return stops[0].Color;
        }

        if (t >= stops[^1].Position)
        {
            return stops[^1].Color;
        }

        int k = 0;
        for (int i = 0; i < stops.Count - 1; i++)
        {
            if (t >= stops[i].Position && t <= stops[i + 1].Position)
            {
                k = i;
                break;
            }
        }

        return InterpolateStops(stops[k], stops[k + 1], t, pattern, px, py);
    }

    private static PixelColor EvaluateSortedStopsSpan(
        ReadOnlySpan<GradientStop> stops,
        float t,
        DitherPattern pattern,
        int px,
        int py,
        PixelColor fallbackPrimary,
        PixelColor fallbackSecondary)
    {
        t = Math.Clamp(t, 0f, 1f);

        if (stops.Length == 0)
        {
            if (pattern == DitherPattern.None)
            {
                return PixelColor.Lerp(fallbackPrimary, fallbackSecondary, t);
            }

            bool useSecondary = DitherHelper.ShouldPlot(px, py, pattern, t);
            return useSecondary ? fallbackSecondary : fallbackPrimary;
        }

        if (stops.Length == 1 || t <= stops[0].Position)
        {
            return stops[0].Color;
        }

        if (t >= stops[^1].Position)
        {
            return stops[^1].Color;
        }

        int k = 0;
        for (int i = 0; i < stops.Length - 1; i++)
        {
            if (t >= stops[i].Position && t <= stops[i + 1].Position)
            {
                k = i;
                break;
            }
        }

        return InterpolateStops(stops[k], stops[k + 1], t, pattern, px, py);
    }

    private static PixelColor InterpolateStops(
        GradientStop stopA,
        GradientStop stopB,
        float t,
        DitherPattern pattern,
        int px,
        int py)
    {
        float span = stopB.Position - stopA.Position;
        float localT = span > 0.0001f ? Math.Clamp((t - stopA.Position) / span, 0f, 1f) : 0f;

        if (pattern == DitherPattern.None)
        {
            return PixelColor.Lerp(stopA.Color, stopB.Color, localT);
        }

        bool useSecond = DitherHelper.ShouldPlot(px, py, pattern, localT);
        return useSecond ? stopB.Color : stopA.Color;
    }

    private sealed class StopPositionComparer : IComparer<GradientStop>
    {
        public static readonly StopPositionComparer Instance = new();
        public int Compare(GradientStop x, GradientStop y) => x.Position.CompareTo(y.Position);
    }
}
