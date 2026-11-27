using PixelForge.Core.Algorithms;

namespace PixelForge.Core.Tools;

/// <summary>
/// Provides utility methods for pixel-perfect line drawing and filtering,
/// delegating core jaggie detection and streaming filtering to <see cref="PixelPerfectAlgorithm"/>.
/// </summary>
public static class PixelPerfectHelper
{
    /// <summary>
    /// Evaluates whether the middle point (x1, y1) in a 3-point stroke segment forms an unwanted L-corner jaggie.
    /// </summary>
    public static bool IsCorner(int x0, int y0, int x1, int y1, int x2, int y2)
        => PixelPerfectAlgorithm.IsCornerJaggie(x0, y0, x1, y1, x2, y2);

    /// <summary>
    /// Evaluates whether the middle point in a 3-point stroke segment forms an unwanted L-corner jaggie.
    /// </summary>
    public static bool IsCorner((int X, int Y) p0, (int X, int Y) p1, (int X, int Y) p2)
        => PixelPerfectAlgorithm.IsCornerJaggie(p0.X, p0.Y, p1.X, p1.Y, p2.X, p2.Y);

    /// <summary>
    /// Determines whether the previous point (p1) should be removed given the preceding point (p0)
    /// and the newly added point (p2). Alias for <see cref="IsCorner(int, int, int, int, int, int)"/>.
    /// </summary>
    public static bool ShouldRemovePrevious(int p0X, int p0Y, int p1X, int p1Y, int p2X, int p2Y)
        => PixelPerfectAlgorithm.IsCornerJaggie(p0X, p0Y, p1X, p1Y, p2X, p2Y);

    /// <summary>
    /// Determines whether two coordinates are diagonally adjacent (Chebyshev distance 1 with diagonal step).
    /// </summary>
    public static bool AreDiagonallyAdjacent(int x0, int y0, int x1, int y1)
        => Math.Abs(x1 - x0) == 1 && Math.Abs(y1 - y0) == 1;

    /// <summary>
    /// Filters a list of consecutive stroke points upon release, removing unnecessary corner pixels.
    /// </summary>
    public static List<(int X, int Y)> FilterStroke(IReadOnlyList<(int X, int Y)> stroke)
    {
        ArgumentNullException.ThrowIfNull(stroke);

        var result = new List<(int X, int Y)>(stroke.Count);
        FilterStroke(stroke, result);
        return result;
    }

    /// <summary>
    /// Filters a list of consecutive stroke points into a provided destination list, avoiding allocations.
    /// </summary>
    public static void FilterStroke(IReadOnlyList<(int X, int Y)> stroke, List<(int X, int Y)> destination)
    {
        ArgumentNullException.ThrowIfNull(stroke);
        ArgumentNullException.ThrowIfNull(destination);

        destination.Clear();

        if (stroke.Count == 0)
        {
            return;
        }

        if (stroke.Count < 3)
        {
            for (int i = 0; i < stroke.Count; i++)
            {
                destination.Add(stroke[i]);
            }
            return;
        }

        destination.Add(stroke[0]);

        for (int i = 1; i < stroke.Count - 1; i++)
        {
            var p0 = destination[^1];
            var p1 = stroke[i];

            if (p1.X == p0.X && p1.Y == p0.Y)
            {
                continue;
            }

            int nextIdx = i + 1;
            while (nextIdx < stroke.Count && stroke[nextIdx].X == p1.X && stroke[nextIdx].Y == p1.Y)
            {
                nextIdx++;
            }

            if (nextIdx < stroke.Count && PixelPerfectAlgorithm.IsCornerJaggie(p0.X, p0.Y, p1.X, p1.Y, stroke[nextIdx].X, stroke[nextIdx].Y))
            {
                continue;
            }

            destination.Add(p1);
        }

        var last = stroke[^1];
        if (destination.Count == 0 || destination[^1].X != last.X || destination[^1].Y != last.Y)
        {
            destination.Add(last);
        }
    }

    /// <summary>
    /// Appends a new point to an active stroke buffer in real-time, replacing the preceding
    /// point if it forms an unwanted L-corner jaggie.
    /// </summary>
    public static bool AddPoint(List<(int X, int Y)> stroke, int x, int y)
        => PixelPerfectAlgorithm.AddPoint(stroke, x, y);
}
