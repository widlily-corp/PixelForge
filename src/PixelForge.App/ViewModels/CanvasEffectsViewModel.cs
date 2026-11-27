using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PixelForge.App.Services;
using PixelForge.Core.History;
using PixelForge.Core.Models;
using SkiaSharp;

namespace PixelForge.App.ViewModels;

/// <summary>
/// ViewModel managing canvas/layer transforms, smart pixel effects, tiled mode, selection, and clipboard actions.
/// </summary>
public partial class CanvasEffectsViewModel : ViewModelBase
{
    private readonly CanvasViewModel _canvasViewModel;
    private readonly LayerViewModel _layerViewModel;
    private readonly PaletteViewModel _paletteViewModel;
    private readonly ToolViewModel _toolViewModel;
    private readonly UndoRedoService _undoRedoService;
    private readonly IClipboardService _clipboardService;
    private bool _disposed;

    [ObservableProperty]
    private bool _isTiledMode;

    /// <summary>
    /// Occurs when an effect or clipboard operation requests a status bar message.
    /// </summary>
    public event EventHandler<string>? StatusRequested;

    /// <summary>
    /// Occurs when a command mutates canvas state outside normal history listeners.
    /// </summary>
    public event EventHandler? CanvasMutated;

    public CanvasEffectsViewModel(
        CanvasViewModel canvasViewModel,
        LayerViewModel layerViewModel,
        PaletteViewModel paletteViewModel,
        ToolViewModel toolViewModel,
        UndoRedoService undoRedoService,
        IClipboardService clipboardService)
    {
        _canvasViewModel = canvasViewModel ?? throw new ArgumentNullException(nameof(canvasViewModel));
        _layerViewModel = layerViewModel ?? throw new ArgumentNullException(nameof(layerViewModel));
        _paletteViewModel = paletteViewModel ?? throw new ArgumentNullException(nameof(paletteViewModel));
        _toolViewModel = toolViewModel ?? throw new ArgumentNullException(nameof(toolViewModel));
        _undoRedoService = undoRedoService ?? throw new ArgumentNullException(nameof(undoRedoService));
        _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));
    }

    /// <summary>
    /// Resets transient canvas effect modes for a newly created or loaded project.
    /// </summary>
    public void ResetSessionState()
    {
        IsTiledMode = false;
    }

    /// <summary>
    /// Resizes the active canvas with undo/redo support.
    /// </summary>
    public void ResizeCanvas(int newWidth, int newHeight, CanvasAnchor anchor = CanvasAnchor.Center, ResizeMode mode = ResizeMode.Anchor)
    {
        if (newWidth <= 0 || newHeight <= 0)
        {
            return;
        }

        if (newWidth == _canvasViewModel.CanvasWidth && newHeight == _canvasViewModel.CanvasHeight)
        {
            return;
        }

        var cmd = new ResizeCanvasCommand(
            _canvasViewModel.Canvas,
            newWidth,
            newHeight,
            anchor,
            mode,
            () =>
            {
                _canvasViewModel.NotifyDimensionsChanged();
                CanvasMutated?.Invoke(this, EventArgs.Empty);
            });

        _undoRedoService.ExecuteCommand(cmd);
        StatusRequested?.Invoke(this, Loc.Format("Msg_ResizeSuccess", newWidth, newHeight));
    }

    [RelayCommand]
    public void FlipActiveLayerHorizontal() => FlipActiveLayer(FlipDirection.Horizontal);

    [RelayCommand]
    public void FlipActiveLayerVertical() => FlipActiveLayer(FlipDirection.Vertical);

    public void FlipActiveLayer(FlipDirection direction)
    {
        if (_canvasViewModel.Selection.IsFloating)
        {
            var floatingCmd = new FlipFloatingSelectionCommand(
                _canvasViewModel.Selection,
                direction,
                () => CanvasMutated?.Invoke(this, EventArgs.Empty));

            _undoRedoService.ExecuteCommand(floatingCmd);
            string selKey = direction == FlipDirection.Horizontal ? "Msg_LayerFlippedH" : "Msg_LayerFlippedV";
            StatusRequested?.Invoke(this, Loc.Format(selKey, "Selection"));
            return;
        }

        var activeLayer = _canvasViewModel.Canvas.ActiveLayer;
        if (activeLayer == null)
        {
            return;
        }

        var selectionRect = _canvasViewModel.Selection.IsActive ? _canvasViewModel.Selection.Bounds : (SKRectI?)null;
        var cmd = new FlipLayerCommand(
            activeLayer,
            direction,
            () => CanvasMutated?.Invoke(this, EventArgs.Empty),
            selectionRect);

        _undoRedoService.ExecuteCommand(cmd);
        string key = direction == FlipDirection.Horizontal ? "Msg_LayerFlippedH" : "Msg_LayerFlippedV";
        StatusRequested?.Invoke(this, Loc.Format(key, activeLayer.Name));
    }

    [RelayCommand]
    public void RotateActiveLayerCW() => RotateActiveLayer(RotationAngle.Rotate90CW);

    [RelayCommand]
    public void RotateActiveLayerCCW() => RotateActiveLayer(RotationAngle.Rotate90CCW);

    [RelayCommand]
    public void RotateActiveLayer180() => RotateActiveLayer(RotationAngle.Rotate180);

    public void RotateActiveLayer(RotationAngle angle)
    {
        string angleStr = FormatRotationAngle(angle);

        if (_canvasViewModel.Selection.IsFloating)
        {
            var floatingCmd = new RotateFloatingSelectionCommand(
                _canvasViewModel.Selection,
                angle,
                () => CanvasMutated?.Invoke(this, EventArgs.Empty));

            _undoRedoService.ExecuteCommand(floatingCmd);
            StatusRequested?.Invoke(this, Loc.Format("Msg_LayerRotated", "Selection", angleStr));
            return;
        }

        var activeLayer = _canvasViewModel.Canvas.ActiveLayer;
        if (activeLayer == null)
        {
            return;
        }

        var selectionRect = _canvasViewModel.Selection.IsActive ? _canvasViewModel.Selection.Bounds : (SKRectI?)null;
        var cmd = new RotateLayerCommand(
            activeLayer,
            angle,
            () => CanvasMutated?.Invoke(this, EventArgs.Empty),
            selectionRect);

        _undoRedoService.ExecuteCommand(cmd);
        StatusRequested?.Invoke(this, Loc.Format("Msg_LayerRotated", activeLayer.Name, angleStr));
    }

    [RelayCommand]
    public void FlipCanvasHorizontal() => FlipCanvas(FlipDirection.Horizontal);

    [RelayCommand]
    public void FlipCanvasVertical() => FlipCanvas(FlipDirection.Vertical);

    public void FlipCanvas(FlipDirection direction)
    {
        var cmd = new FlipCanvasCommand(
            _canvasViewModel.Canvas,
            direction,
            () => CanvasMutated?.Invoke(this, EventArgs.Empty));

        _undoRedoService.ExecuteCommand(cmd);
        StatusRequested?.Invoke(this, Loc.Get(direction == FlipDirection.Horizontal ? "Msg_CanvasFlippedH" : "Msg_CanvasFlippedV"));
    }

    [RelayCommand]
    public void RotateCanvasCW() => RotateCanvas(RotationAngle.Rotate90CW);

    [RelayCommand]
    public void RotateCanvasCCW() => RotateCanvas(RotationAngle.Rotate90CCW);

    [RelayCommand]
    public void RotateCanvas180() => RotateCanvas(RotationAngle.Rotate180);

    public void RotateCanvas(RotationAngle angle)
    {
        var cmd = new RotateCanvasCommand(
            _canvasViewModel.Canvas,
            angle,
            () => CanvasMutated?.Invoke(this, EventArgs.Empty));

        _undoRedoService.ExecuteCommand(cmd);
        StatusRequested?.Invoke(this, Loc.Format("Msg_CanvasRotated", "Canvas", FormatRotationAngle(angle)));
    }

    /// <summary>
    /// Clears all non-transparent pixels on the active layer using a two-pass exact delta allocation.
    /// </summary>
    [RelayCommand]
    public void ClearActiveLayer()
    {
        var layer = _canvasViewModel.Canvas.ActiveLayer;
        if (layer == null)
        {
            return;
        }

        var deltas = BuildClearRegionDeltas(layer, new SKRectI(0, 0, layer.Width, layer.Height));
        if (deltas.Length > 0)
        {
            var cmd = new DrawPixelsCommand(layer, deltas, $"Clear {layer.Name}");
            _undoRedoService.ExecuteCommand(cmd);
            StatusRequested?.Invoke(this, Loc.Format("Msg_LayerCleared", layer.Name));
        }
    }

    [RelayCommand]
    public async Task CopyAsync()
    {
        var selection = _canvasViewModel.Selection;
        var layer = _layerViewModel.ActiveLayer;
        if (layer == null)
        {
            return;
        }

        try
        {
            if (selection.IsActive && selection.Bounds.Width > 0 && selection.Bounds.Height > 0)
            {
                int w = selection.Bounds.Width;
                int h = selection.Bounds.Height;
                var pixels = new PixelColor[w * h];

                if (selection.IsFloating && selection.Pixels.Length == w * h)
                {
                    Array.Copy(selection.Pixels, pixels, pixels.Length);
                }
                else
                {
                    for (int y = 0; y < h; y++)
                    {
                        for (int x = 0; x < w; x++)
                        {
                            pixels[y * w + x] = layer.GetPixel(selection.Bounds.Left + x, selection.Bounds.Top + y);
                        }
                    }
                }

                await _clipboardService.SetPixelsAsync(pixels, w, h);
                StatusRequested?.Invoke(this, $"Copied {w}x{h} selection");
            }
            else
            {
                await _clipboardService.SetPixelsAsync(layer.Pixels, layer.Width, layer.Height);
                StatusRequested?.Invoke(this, $"Copied entire layer ({layer.Name})");
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("CanvasEffectsViewModel", "Clipboard copy failed", ex);
            StatusRequested?.Invoke(this, Loc.Format("Error_OperationFailed", ex.Message));
        }
    }

    [RelayCommand]
    public async Task CutAsync()
    {
        var selection = _canvasViewModel.Selection;
        var layer = _layerViewModel.ActiveLayer;
        if (layer == null)
        {
            return;
        }

        try
        {
            await CopyAsync();

            if (selection.IsActive && selection.Bounds.Width > 0 && selection.Bounds.Height > 0)
            {
                var deltas = BuildClearRegionDeltas(layer, selection.Bounds);
                if (deltas.Length > 0)
                {
                    var command = new DrawPixelsCommand(layer, deltas, "Cut Selection");
                    _undoRedoService.ExecuteCommand(command);
                }

                selection.Clear();
                StatusRequested?.Invoke(this, "Cut selection to clipboard");
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("CanvasEffectsViewModel", "Clipboard cut failed", ex);
            StatusRequested?.Invoke(this, Loc.Format("Error_OperationFailed", ex.Message));
        }
    }

    [RelayCommand]
    public async Task PasteAsync()
    {
        try
        {
            var result = await _clipboardService.GetPixelsAsync();
            if (result == null)
            {
                StatusRequested?.Invoke(this, "Clipboard is empty");
                return;
            }

            var (pixels, w, h) = result.Value;
            var selection = _canvasViewModel.Selection;

            int startX = Math.Max(0, (_canvasViewModel.CanvasWidth - w) / 2);
            int startY = Math.Max(0, (_canvasViewModel.CanvasHeight - h) / 2);

            selection.Select(new SKRectI(startX, startY, startX + w, startY + h), pixels);
            selection.IsFloating = true;

            StatusRequested?.Invoke(this, $"Pasted {w}x{h} pixels as floating selection");
        }
        catch (Exception ex)
        {
            AppLogger.LogError("CanvasEffectsViewModel", "Clipboard paste failed", ex);
            StatusRequested?.Invoke(this, Loc.Format("Error_OperationFailed", ex.Message));
        }
    }

    [RelayCommand]
    public void SelectAll()
    {
        var layer = _canvasViewModel.Canvas.ActiveLayer;
        if (layer == null)
        {
            return;
        }

        _canvasViewModel.Selection.Select(new SKRectI(0, 0, layer.Width, layer.Height));
        StatusRequested?.Invoke(this, Loc["Msg_SelectAll"]);
    }

    [RelayCommand]
    public void Deselect()
    {
        _canvasViewModel.Selection.Clear();
        StatusRequested?.Invoke(this, Loc["Msg_Deselect"]);
    }

    [RelayCommand]
    public void DeleteSelectionOrClearLayer()
    {
        var selection = _canvasViewModel.Selection;
        var layer = _canvasViewModel.Canvas.ActiveLayer;
        if (layer == null)
        {
            return;
        }

        if (selection.IsActive && selection.Bounds.Width > 0 && selection.Bounds.Height > 0)
        {
            var deltas = BuildClearRegionDeltas(layer, selection.Bounds);
            if (deltas.Length > 0)
            {
                var command = new DrawPixelsCommand(layer, deltas, "Delete Selection");
                _undoRedoService.ExecuteCommand(command);
            }

            selection.Clear();
            StatusRequested?.Invoke(this, Loc["Msg_DeleteSelection"]);
        }
        else
        {
            ClearActiveLayer();
        }
    }

    /// <summary>
    /// Toggles the seamless 3x3 tiled mode.
    /// </summary>
    [RelayCommand]
    public void ToggleTiledMode()
    {
        IsTiledMode = !IsTiledMode;
        StatusRequested?.Invoke(this, IsTiledMode ? "Бесшовный режим (Tiled Mode) включен" : "Бесшовный режим выключен");
    }

    /// <summary>
    /// Generates an outline around non-transparent pixels on the active layer or selection.
    /// </summary>
    [RelayCommand]
    public void AddOutline()
    {
        var layer = _canvasViewModel.Canvas.ActiveLayer;
        if (layer == null)
        {
            return;
        }

        var selection = _canvasViewModel.Selection.IsActive ? _canvasViewModel.Selection : null;
        var color = _paletteViewModel.PrimaryColor;
        int thickness = Math.Max(1, _toolViewModel.BrushSize);

        var cmd = new OutlineCommand(layer, color, is8Way: false, thickness: thickness, selection: selection);
        _undoRedoService.ExecuteCommand(cmd);
        CanvasMutated?.Invoke(this, EventArgs.Empty);
        StatusRequested?.Invoke(this, $"Добавлен контур толщиной {thickness} px");
    }

    /// <summary>
    /// Generates a drop shadow for non-transparent pixels on the active layer or selection.
    /// </summary>
    [RelayCommand]
    public void AddShadow()
    {
        var layer = _canvasViewModel.Canvas.ActiveLayer;
        if (layer == null)
        {
            return;
        }

        var selection = _canvasViewModel.Selection.IsActive ? _canvasViewModel.Selection : null;
        var shadowColor = new PixelColor(0, 0, 0, 180);

        var cmd = new ShadowCommand(layer, shadowColor, dx: 1, dy: 1, opacity: 0.5f, selection: selection);
        _undoRedoService.ExecuteCommand(cmd);
        CanvasMutated?.Invoke(this, EventArgs.Empty);
        StatusRequested?.Invoke(this, "Добавлена тень (смещение 1, 1)");
    }

    /// <summary>
    /// Replaces occurrences of the secondary color with the primary color on the active layer or selection.
    /// </summary>
    [RelayCommand]
    public void ReplaceColor()
    {
        var layer = _canvasViewModel.Canvas.ActiveLayer;
        if (layer == null)
        {
            return;
        }

        var selection = _canvasViewModel.Selection.IsActive ? _canvasViewModel.Selection : null;
        var targetColor = _paletteViewModel.SecondaryColor;
        var replacementColor = _paletteViewModel.PrimaryColor;
        int tolerance = (int)(_toolViewModel.FillTolerance * 2.55f);

        var cmd = new ReplaceColorCommand(layer, targetColor, replacementColor, tolerance, selection);
        _undoRedoService.ExecuteCommand(cmd);
        CanvasMutated?.Invoke(this, EventArgs.Empty);
        StatusRequested?.Invoke(this, $"Заменен цвет на слое '{layer.Name}'");
    }

    private static PixelDelta[] BuildClearRegionDeltas(Layer layer, SKRectI bounds)
    {
        int left = Math.Max(0, bounds.Left);
        int top = Math.Max(0, bounds.Top);
        int right = Math.Min(layer.Width, bounds.Right);
        int bottom = Math.Min(layer.Height, bounds.Bottom);
        if (left >= right || top >= bottom)
        {
            return Array.Empty<PixelDelta>();
        }

        var pixels = layer.Pixels;
        int stride = layer.Width;
        int count = 0;

        for (int y = top; y < bottom; y++)
        {
            int rowOffset = y * stride;
            for (int x = left; x < right; x++)
            {
                if (pixels[rowOffset + x].A > 0)
                {
                    count++;
                }
            }
        }

        if (count == 0)
        {
            return Array.Empty<PixelDelta>();
        }

        var deltas = new PixelDelta[count];
        int index = 0;
        for (int y = top; y < bottom; y++)
        {
            int rowOffset = y * stride;
            for (int x = left; x < right; x++)
            {
                var oldColor = pixels[rowOffset + x];
                if (oldColor.A > 0)
                {
                    deltas[index++] = new PixelDelta(x, y, oldColor, PixelColor.Transparent);
                }
            }
        }

        return deltas;
    }

    private static string FormatRotationAngle(RotationAngle angle) => angle switch
    {
        RotationAngle.Rotate90CW => "90° CW",
        RotationAngle.Rotate90CCW => "90° CCW",
        RotationAngle.Rotate180 => "180°",
        _ => string.Empty
    };

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            _disposed = true;
            StatusRequested = null;
            CanvasMutated = null;
        }

        base.Dispose(disposing);
    }
}
