using PixelForge.Core.Models;
using SkiaSharp;

namespace PixelForge.Core.History;

/// <summary>
/// Reversible command that flips floating selection pixels horizontally or vertically.
/// </summary>
public class FlipFloatingSelectionCommand : IUndoableCommand
{
    private readonly SelectionModel _selection;
    private readonly FlipDirection _direction;
    private readonly PixelColor[] _oldPixels;
    private readonly PixelColor[] _newPixels;
    private readonly bool[]? _oldMask;
    private readonly bool[]? _newMask;
    private readonly Action? _onChanged;

    public string Description => $"Flip Floating Selection {(_direction == FlipDirection.Horizontal ? "Horizontal" : "Vertical")}";

    public FlipFloatingSelectionCommand(SelectionModel selection, FlipDirection direction, Action? onChanged = null)
    {
        _selection = selection ?? throw new ArgumentNullException(nameof(selection));
        _direction = direction;
        _onChanged = onChanged;

        int w = selection.Bounds.Width;
        int h = selection.Bounds.Height;
        if (w <= 0 || h <= 0 || selection.Pixels.Length != w * h)
        {
            throw new ArgumentException("Selection pixels length must match positive selection bounds.", nameof(selection));
        }

        _oldPixels = (PixelColor[])selection.Pixels.Clone();
        _newPixels = SelectionModel.FlipGrid(_oldPixels, w, h, direction);

        if (selection.Mask != null && selection.Mask.Length == w * h)
        {
            _oldMask = (bool[])selection.Mask.Clone();
            _newMask = SelectionModel.FlipGrid(_oldMask, w, h, direction);
        }
    }

    public void Execute()
    {
        _selection.Pixels = (PixelColor[])_newPixels.Clone();
        if (_newMask != null)
        {
            _selection.Mask = (bool[])_newMask.Clone();
        }
        _onChanged?.Invoke();
    }

    public void Undo()
    {
        _selection.Pixels = (PixelColor[])_oldPixels.Clone();
        if (_oldMask != null)
        {
            _selection.Mask = (bool[])_oldMask.Clone();
        }
        _onChanged?.Invoke();
    }
}

/// <summary>
/// Reversible command that rotates floating selection pixels by 90 CW, 90 CCW, or 180 degrees, updating bounds dimensions.
/// </summary>
public class RotateFloatingSelectionCommand : IUndoableCommand
{
    private readonly SelectionModel _selection;
    private readonly RotationAngle _angle;
    private readonly PixelColor[] _oldPixels;
    private readonly SKRectI _oldBounds;
    private readonly PixelColor[] _newPixels;
    private readonly SKRectI _newBounds;
    private readonly bool[]? _oldMask;
    private readonly bool[]? _newMask;
    private readonly Action? _onChanged;

    public string Description => $"Rotate Floating Selection {_angle switch
    {
        RotationAngle.Rotate90CW => "90° CW",
        RotationAngle.Rotate90CCW => "90° CCW",
        RotationAngle.Rotate180 => "180°",
        _ => ""
    }}";

    public RotateFloatingSelectionCommand(SelectionModel selection, RotationAngle angle, Action? onChanged = null)
    {
        _selection = selection ?? throw new ArgumentNullException(nameof(selection));
        _angle = angle;
        _onChanged = onChanged;

        _oldBounds = selection.Bounds;
        int w = _oldBounds.Width;
        int h = _oldBounds.Height;
        if (w <= 0 || h <= 0 || selection.Pixels.Length != w * h)
        {
            throw new ArgumentException("Selection pixels length must match positive selection bounds.", nameof(selection));
        }

        _oldPixels = (PixelColor[])selection.Pixels.Clone();
        var (newW, newH, rotatedPixels) = SelectionModel.RotateGrid(_oldPixels, w, h, angle);
        _newPixels = rotatedPixels;
        _newBounds = newW == w && newH == h
            ? _oldBounds
            : new SKRectI(_oldBounds.Left, _oldBounds.Top, _oldBounds.Left + newW, _oldBounds.Top + newH);

        if (selection.Mask != null && selection.Mask.Length == w * h)
        {
            _oldMask = (bool[])selection.Mask.Clone();
            var (_, _, rotatedMask) = SelectionModel.RotateGrid(_oldMask, w, h, angle);
            _newMask = rotatedMask;
        }
    }

    public void Execute()
    {
        _selection.Bounds = _newBounds;
        _selection.Pixels = (PixelColor[])_newPixels.Clone();
        if (_newMask != null)
        {
            _selection.Mask = (bool[])_newMask.Clone();
        }
        _onChanged?.Invoke();
    }

    public void Undo()
    {
        _selection.Bounds = _oldBounds;
        _selection.Pixels = (PixelColor[])_oldPixels.Clone();
        if (_oldMask != null)
        {
            _selection.Mask = (bool[])_oldMask.Clone();
        }
        _onChanged?.Invoke();
    }
}
