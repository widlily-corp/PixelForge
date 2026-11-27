using PixelForge.Core.History;
using PixelForge.Core.Models;

namespace PixelForge.Core.Tools;

/// <summary>
/// Delegate for allocation-free symmetric point callbacks carrying a mutable state struct.
/// </summary>
public delegate void SymmetricPointHandler<TState>(ref TState state, int x, int y);

/// <summary>
/// Execution context provided to canvas tools during interactive manipulation.
/// </summary>
public class ToolContext
{
    private PixelColor _primaryColor;
    private PixelColor _secondaryColor;

    /// <summary>
    /// Gets or sets the target canvas being edited.
    /// </summary>
    public PixelCanvas Canvas { get; set; }

    /// <summary>
    /// Gets or sets the currently active layer.
    /// </summary>
    public Layer ActiveLayer { get; set; }

    /// <summary>
    /// Gets or sets the active primary drawing color.
    /// </summary>
    public PixelColor PrimaryColor
    {
        get => _primaryColor;
        set
        {
            _primaryColor = value;
            PrimaryColorChanged?.Invoke(value);
        }
    }

    /// <summary>
    /// Gets or sets the active secondary drawing color.
    /// </summary>
    public PixelColor SecondaryColor
    {
        get => _secondaryColor;
        set
        {
            _secondaryColor = value;
            SecondaryColorChanged?.Invoke(value);
        }
    }

    /// <summary>
    /// Gets or sets whether horizontal reflection symmetry across the vertical axis is enabled.
    /// </summary>
    public bool SymmetryX { get; set; }

    /// <summary>
    /// Gets or sets whether vertical reflection symmetry across the horizontal axis is enabled.
    /// </summary>
    public bool SymmetryY { get; set; }

    /// <summary>
    /// Gets or sets the X coordinate of the vertical symmetry mirror axis.
    /// </summary>
    public int SymmetryAxisX { get; set; }

    /// <summary>
    /// Gets or sets the Y coordinate of the horizontal symmetry mirror axis.
    /// </summary>
    public int SymmetryAxisY { get; set; }

    /// <summary>
    /// Gets or sets the undo/redo history service.
    /// </summary>
    public UndoRedoService History { get; set; }

    /// <summary>
    /// Gets or sets the selection model state on the canvas.
    /// </summary>
    public SelectionModel Selection { get; set; }

    /// <summary>
    /// Gets or sets the active dithering pattern for brushes and gradients.
    /// </summary>
    public DitherPattern ActiveDitherPattern { get; set; } = DitherPattern.None;

    /// <summary>
    /// Gets or sets the dithering threshold/intensity (0.0 to 1.0).
    /// </summary>
    public float DitherIntensity { get; set; } = 0.5f;

    /// <summary>
    /// Gets or sets color difference threshold for flood fill (0 to 255).
    /// </summary>
    public int FillTolerance { get; set; } = 0;

    /// <summary>
    /// Gets or sets whether flood fill operates contiguously (BFS) or globally replaces color across the layer.
    /// </summary>
    public bool FillContiguous { get; set; } = true;

    /// <summary>
    /// Gets or sets whether pixel-perfect line cleanup is enabled.
    /// </summary>
    public bool IsPixelPerfect { get; set; } = false;

    /// <summary>
    /// Gets or sets the spray radius in pixels (1 to 16).
    /// </summary>
    public int SprayRadius { get; set; } = 4;

    /// <summary>
    /// Gets or sets the spray particle density probability (0.0 to 1.0).
    /// </summary>
    public float SprayDensity { get; set; } = 0.25f;

    /// <summary>
    /// Gets or sets the active color ramp or palette for shading transitions.
    /// </summary>
    public IReadOnlyList<PixelColor>? ActiveColorRamp { get; set; }

    /// <summary>
    /// Event triggered when the primary color is modified by a tool (e.g., eyedropper).
    /// </summary>
    public event Action<PixelColor>? PrimaryColorChanged;

    /// <summary>
    /// Event triggered when the secondary color is modified.
    /// </summary>
    public event Action<PixelColor>? SecondaryColorChanged;

    public ToolContext(
        PixelCanvas canvas,
        Layer? activeLayer = null,
        UndoRedoService? history = null,
        PixelColor? primaryColor = null,
        PixelColor? secondaryColor = null,
        bool symmetryX = false,
        bool symmetryY = false,
        int? symmetryAxisX = null,
        int? symmetryAxisY = null,
        SelectionModel? selection = null,
        bool isPixelPerfect = false,
        int sprayRadius = 4,
        float sprayDensity = 0.25f,
        IReadOnlyList<PixelColor>? activeColorRamp = null)
    {
        Canvas = canvas ?? throw new ArgumentNullException(nameof(canvas));
        ActiveLayer = activeLayer ?? canvas.ActiveLayer ?? (canvas.Layers.Count > 0 ? canvas.Layers[0] : throw new InvalidOperationException("Canvas has no layers."));
        History = history ?? new UndoRedoService();
        _primaryColor = primaryColor ?? PixelColor.Black;
        _secondaryColor = secondaryColor ?? PixelColor.White;
        SymmetryX = symmetryX;
        SymmetryY = symmetryY;
        SymmetryAxisX = symmetryAxisX ?? (canvas.Width / 2);
        SymmetryAxisY = symmetryAxisY ?? (canvas.Height / 2);
        Selection = selection ?? new SelectionModel();
        IsPixelPerfect = isPixelPerfect;
        SprayRadius = sprayRadius;
        SprayDensity = sprayDensity;
        ActiveColorRamp = activeColorRamp;
    }

    /// <summary>
    /// Calculates the reflected X coordinate according to the vertical symmetry axis.
    /// </summary>
    public int GetSymmetricX(int x)
    {
        return (Canvas.Width & 1) == 0
            ? 2 * SymmetryAxisX - 1 - x
            : 2 * SymmetryAxisX - x;
    }

    /// <summary>
    /// Calculates the reflected Y coordinate according to the horizontal symmetry axis.
    /// </summary>
    public int GetSymmetricY(int y)
    {
        return (Canvas.Height & 1) == 0
            ? 2 * SymmetryAxisY - 1 - y
            : 2 * SymmetryAxisY - y;
    }

    /// <summary>
    /// Invokes the action for the given coordinate and all valid reflected symmetry coordinates,
    /// validating canvas bounds independently per point.
    /// </summary>
    public void ForEachSymmetricPoint(int x, int y, Action<int, int> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        Span<(int X, int Y)> points = stackalloc (int, int)[4];
        int count = GetSymmetricPoints(x, y, points);
        for (int i = 0; i < count; i++)
        {
            action(points[i].X, points[i].Y);
        }
    }

    /// <summary>
    /// Invokes the handler with a mutable state struct for the given coordinate and all valid reflected symmetry coordinates
    /// without heap allocations.
    /// </summary>
    public void ForEachSymmetricPoint<TState>(int x, int y, ref TState state, SymmetricPointHandler<TState> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        Span<(int X, int Y)> points = stackalloc (int, int)[4];
        int count = GetSymmetricPoints(x, y, points);
        for (int i = 0; i < count; i++)
        {
            action(ref state, points[i].X, points[i].Y);
        }
    }

    /// <summary>
    /// Populates <paramref name="destination"/> (length >= 4) with the given coordinate and all valid reflected symmetry coordinates,
    /// validating canvas bounds independently per point, and returns the number of points written.
    /// </summary>
    public int GetSymmetricPoints(int x, int y, Span<(int X, int Y)> destination)
    {
        int w = Canvas.Width;
        int h = Canvas.Height;

        bool validX = (uint)x < (uint)w;
        bool validY = (uint)y < (uint)h;

        int sx = SymmetryX ? GetSymmetricX(x) : x;
        int sy = SymmetryY ? GetSymmetricY(y) : y;

        bool validSx = SymmetryX && (uint)sx < (uint)w && sx != x;
        bool validSy = SymmetryY && (uint)sy < (uint)h && sy != y;

        int count = 0;
        if (validX && validY && count < destination.Length)
        {
            destination[count++] = (x, y);
        }

        if (validSx && validY && count < destination.Length)
        {
            destination[count++] = (sx, y);
        }

        if (validX && validSy && count < destination.Length)
        {
            destination[count++] = (x, sy);
        }

        if (validSx && validSy && count < destination.Length)
        {
            destination[count++] = (sx, sy);
        }

        return count;
    }

    /// <summary>
    /// Enumerates the given coordinate and all active symmetry counterpart coordinates.
    /// </summary>
    public IEnumerable<(int X, int Y)> GetSymmetricPoints(int x, int y)
    {
        int w = Canvas.Width;
        int h = Canvas.Height;

        bool validX = (uint)x < (uint)w;
        bool validY = (uint)y < (uint)h;

        if (validX && validY)
        {
            yield return (x, y);
        }

        int sx = SymmetryX ? GetSymmetricX(x) : x;
        int sy = SymmetryY ? GetSymmetricY(y) : y;

        bool validSx = SymmetryX && (uint)sx < (uint)w && sx != x;
        bool validSy = SymmetryY && (uint)sy < (uint)h && sy != y;

        if (validSx && validY)
        {
            yield return (sx, y);
        }

        if (validX && validSy)
        {
            yield return (x, sy);
        }

        if (validSx && validSy)
        {
            yield return (sx, sy);
        }
    }
}
