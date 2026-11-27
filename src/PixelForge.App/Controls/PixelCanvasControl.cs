using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using PixelForge.App.Services;
using PixelForge.App.ViewModels;
using PixelForge.Core.Models;
using PixelForge.Core.Tools;
using PixelForge.Core.Transforms;
using SkiaSharp;

namespace PixelForge.App.Controls;

/// <summary>
/// Hardware-accelerated SkiaSharp canvas control for pixel art creation with 60+ FPS rendering,
/// zero-allocation draw cycles, nearest-neighbor scaling, adaptive pixel grid, symmetry axes, tool overlays,
/// and seamless 3x3 tiled mode.
/// </summary>
public class PixelCanvasControl : Control, ICustomDrawOperation
{
    private CanvasViewModel? _canvasViewModel;
    private ToolViewModel? _toolViewModel;
    private PaletteViewModel? _paletteViewModel;
    private HistoryViewModel? _historyViewModel;

    public static readonly DirectProperty<PixelCanvasControl, CanvasViewModel?> CanvasViewModelProperty =
        AvaloniaProperty.RegisterDirect<PixelCanvasControl, CanvasViewModel?>(
            nameof(CanvasViewModel),
            o => o.CanvasViewModel,
            (o, v) => o.CanvasViewModel = v);

    public static readonly DirectProperty<PixelCanvasControl, ToolViewModel?> ToolViewModelProperty =
        AvaloniaProperty.RegisterDirect<PixelCanvasControl, ToolViewModel?>(
            nameof(ToolViewModel),
            o => o.ToolViewModel,
            (o, v) => o.ToolViewModel = v);

    public static readonly DirectProperty<PixelCanvasControl, PaletteViewModel?> PaletteViewModelProperty =
        AvaloniaProperty.RegisterDirect<PixelCanvasControl, PaletteViewModel?>(
            nameof(PaletteViewModel),
            o => o.PaletteViewModel,
            (o, v) => o.PaletteViewModel = v);

    public static readonly DirectProperty<PixelCanvasControl, HistoryViewModel?> HistoryViewModelProperty =
        AvaloniaProperty.RegisterDirect<PixelCanvasControl, HistoryViewModel?>(
            nameof(HistoryViewModel),
            o => o.HistoryViewModel,
            (o, v) => o.HistoryViewModel = v);

    public static readonly DirectProperty<PixelCanvasControl, bool> IsTiledModeProperty =
        AvaloniaProperty.RegisterDirect<PixelCanvasControl, bool>(
            nameof(IsTiledMode),
            o => o.IsTiledMode,
            (o, v) => o.IsTiledMode = v);

    private bool _isTiledMode;

    /// <summary>
    /// Gets or sets whether seamless 3x3 tiled view mode is enabled.
    /// When active, 3x3 repetitions of the composite are rendered and draw operations wrap periodically.
    /// </summary>
    public bool IsTiledMode
    {
        get => _isTiledMode;
        set
        {
            if (SetAndRaise(IsTiledModeProperty, ref _isTiledMode, value))
            {
                InvalidateVisual();
            }
        }
    }

    public static readonly DirectProperty<PixelCanvasControl, bool> IsPlayingProperty =
        AvaloniaProperty.RegisterDirect<PixelCanvasControl, bool>(
            nameof(IsPlaying),
            o => o.IsPlaying,
            (o, v) => o.IsPlaying = v);

    private bool _isPlaying;

    /// <summary>
    /// Gets or sets whether animation playback is currently running on the canvas.
    /// When playing, pointer interactions pause playback rather than drawing strokes.
    /// </summary>
    public bool IsPlaying
    {
        get => _isPlaying;
        set => SetAndRaise(IsPlayingProperty, ref _isPlaying, value);
    }

    public CanvasViewModel? CanvasViewModel
    {
        get => _canvasViewModel;
        set
        {
            if (SetAndRaise(CanvasViewModelProperty, ref _canvasViewModel, value))
            {
                OnCanvasViewModelChanged();
            }
        }
    }

    public ToolViewModel? ToolViewModel
    {
        get => _toolViewModel;
        set
        {
            if (SetAndRaise(ToolViewModelProperty, ref _toolViewModel, value))
            {
                OnToolViewModelChanged();
            }
        }
    }

    public PaletteViewModel? PaletteViewModel
    {
        get => _paletteViewModel;
        set
        {
            if (SetAndRaise(PaletteViewModelProperty, ref _paletteViewModel, value))
            {
                OnPaletteViewModelChanged();
            }
        }
    }

    public HistoryViewModel? HistoryViewModel
    {
        get => _historyViewModel;
        set
        {
            if (SetAndRaise(HistoryViewModelProperty, ref _historyViewModel, value))
            {
                SubscribeToHistory(_historyViewModel);
                SyncToolContext();
            }
        }
    }

    // Cached cursors to prevent allocations during pointer interactions
    private static Cursor? _panHandCursor;
    private static Cursor? _crossCursor;
    private static Cursor? _topLeftCornerCursor;
    private static Cursor? _topRightCornerCursor;
    private static Cursor? _sizeNorthSouthCursor;
    private static Cursor? _sizeWestEastCursor;
    private static Cursor? _sizeAllCursor;

    private static Cursor? TryCreateCursor(StandardCursorType type)
    {
        try
        {
            return new Cursor(type);
        }
        catch
        {
            // Fallback for headless test environments without ICursorFactory
            return null;
        }
    }

    private static Cursor? PanHandCursor => _panHandCursor ??= TryCreateCursor(StandardCursorType.Hand);
    private static Cursor? CrossCursor => _crossCursor ??= TryCreateCursor(StandardCursorType.Cross);
    private static Cursor? TopLeftCornerCursor => _topLeftCornerCursor ??= TryCreateCursor(StandardCursorType.TopLeftCorner);
    private static Cursor? TopRightCornerCursor => _topRightCornerCursor ??= TryCreateCursor(StandardCursorType.TopRightCorner);
    private static Cursor? SizeNorthSouthCursor => _sizeNorthSouthCursor ??= TryCreateCursor(StandardCursorType.SizeNorthSouth);
    private static Cursor? SizeWestEastCursor => _sizeWestEastCursor ??= TryCreateCursor(StandardCursorType.SizeWestEast);
    private static Cursor? SizeAllCursor => _sizeAllCursor ??= TryCreateCursor(StandardCursorType.SizeAll);

    // Viewport transform
    private float _panX;
    private float _panY;
    private bool _hasInitializedViewport;

    // Pointer interaction & tool routing states
    private bool _isPanning;
    private Point _lastPanPointerPos;
    private bool _isSpacePressed;
    private bool _isDrawing;
    private bool _strokeIsPrimary = true;
    private ITool? _activeGestureTool;
    private int _currentHoverPixelX = -1;
    private int _currentHoverPixelY = -1;
    private bool _isHovering;

    // Shared ToolContext synced to ToolViewModel
    private ToolContext? _toolContext;
    private bool _isSyncingToolContext;
    private bool _hasLoggedRenderError;

    // Pre-allocated Skia resources for Zero-Allocation rendering (recreated on attach, disposed on detach)
    private SKPaint? _checkerboardPaint;
    private SKShader? _checkerboardShader;
    private SKPaint? _bitmapPaint;
    private SKPaint? _tiledNeighborPaint;
    private SKPaint? _tiledBorderPaint;
    private SKPaint? _gridPaint;
    private SKPaint? _tileGridPaint;
    private SKPaint? _symmetryPaint;
    private SKPathEffect? _symmetryDashEffect;
    private SKPaint? _previewFillPaint;
    private SKPaint? _selectionPaint;
    private SKPathEffect? _selectionDashEffect;
    private SKPath? _selectionMarqueePath;
    private SKPaint? _cursorHoverPaint;
    private SKPaint? _referenceOverlayPaint;

    // Zero-Alloc Free Transform Skia resources
    private SKPaint? _transformOutlinePaint;
    private SKPathEffect? _transformOutlineDashEffect;
    private SKPath? _transformOutlinePath;
    private SKPaint? _transformHandleFillPaint;
    private SKPaint? _transformHandleStrokePaint;
    private SKPaint? _transformStemPaint;
    private SKPaint? _transformPivotPaint;
    private SKBitmap? _transformPreviewBitmap;

    // Large tool preview offscreen buffer
    private SKBitmap? _toolPreviewBitmap;
    private PixelColor[]? _toolPreviewPixels;

    // Zero-Alloc Onion Skinning Skia resources
    private SKPaint? _prevOnionPaint;
    private SKPaint? _nextOnionPaint;
    private SKColorFilter? _prevColorFilter;
    private SKColorFilter? _nextColorFilter;
    private PixelColor _cachedPrevTint;
    private PixelColor _cachedNextTint;

    private const int InitialOnionBitmapCapacity = 10;
    private SKBitmap?[] _onionBitmaps = new SKBitmap?[InitialOnionBitmapCapacity];
    private PixelColor[]? _onionPixelBuffer;
    private int _onionBufferWidth;
    private int _onionBufferHeight;

    // Offscreen layer composite buffer
    private SKBitmap? _compositeBitmap;
    private PixelColor[]? _compositePixels;
    private bool _isDirtyComposite = true;

    // Tracked subscriptions for leak-free lifecycle
    private MainViewModel? _subscribedMainViewModel;
    private CanvasViewModel? _subscribedCanvasViewModel;
    private PixelCanvas? _subscribedCanvas;
    private readonly List<Layer> _subscribedLayers = new();
    private ReferenceImageOverlay? _subscribedReferenceOverlay;
    private SelectionModel? _subscribedSelection;
    private Core.History.UndoRedoService? _subscribedHistoryService;
    private ToolViewModel? _subscribedToolViewModel;
    private PaletteViewModel? _subscribedPaletteViewModel;

    // ICustomDrawOperation bounds
    Rect ICustomDrawOperation.Bounds => new(0, 0, Bounds.Width, Bounds.Height);

    public PixelCanvasControl()
    {
        ClipToBounds = true;
        Focusable = true;

        EnsureSkiaResources();
    }

    private void EnsureSkiaResources()
    {
        if (_checkerboardPaint != null)
        {
            return;
        }

        _checkerboardPaint = new SKPaint { IsAntialias = false };
        _bitmapPaint = new SKPaint { FilterQuality = SKFilterQuality.None, IsAntialias = false };
        _tiledNeighborPaint = new SKPaint
        {
            FilterQuality = SKFilterQuality.None,
            IsAntialias = false,
            Color = new SKColor(255, 255, 255, 102)
        };
        _tiledBorderPaint = new SKPaint
        {
            Color = new SKColor(0, 210, 255, 75),
            StrokeWidth = 1f,
            IsAntialias = false,
            Style = SKPaintStyle.Stroke
        };
        _gridPaint = new SKPaint
        {
            Color = new SKColor(255, 255, 255, 40),
            StrokeWidth = 1f,
            IsAntialias = false,
            Style = SKPaintStyle.Stroke
        };
        _tileGridPaint = new SKPaint
        {
            Color = new SKColor(0, 210, 255, 65),
            StrokeWidth = 1.2f,
            IsAntialias = false,
            Style = SKPaintStyle.Stroke
        };

        _symmetryDashEffect = SKPathEffect.CreateDash([6f, 4f], 0f);
        _symmetryPaint = new SKPaint
        {
            Color = new SKColor(0, 210, 255, 180),
            StrokeWidth = 1.5f,
            IsAntialias = false,
            PathEffect = _symmetryDashEffect,
            Style = SKPaintStyle.Stroke
        };

        _previewFillPaint = new SKPaint
        {
            IsAntialias = false,
            Style = SKPaintStyle.Fill
        };

        _selectionDashEffect = SKPathEffect.CreateDash([4f, 4f], 0f);
        _selectionPaint = new SKPaint
        {
            Color = new SKColor(255, 255, 255, 220),
            StrokeWidth = 1.5f,
            IsAntialias = false,
            PathEffect = _selectionDashEffect,
            Style = SKPaintStyle.Stroke
        };
        _selectionMarqueePath = new SKPath();

        _cursorHoverPaint = new SKPaint
        {
            Color = new SKColor(255, 255, 255, 120),
            StrokeWidth = 1f,
            IsAntialias = false,
            Style = SKPaintStyle.Stroke
        };
        _referenceOverlayPaint = new SKPaint
        {
            IsAntialias = true,
            FilterQuality = SKFilterQuality.Low
        };

        _transformOutlineDashEffect = SKPathEffect.CreateDash([4f, 4f], 0f);
        _transformOutlinePaint = new SKPaint
        {
            Color = new SKColor(0, 200, 255, 230),
            StrokeWidth = 1.5f,
            IsAntialias = false,
            PathEffect = _transformOutlineDashEffect,
            Style = SKPaintStyle.Stroke
        };
        _transformOutlinePath = new SKPath();

        _transformHandleFillPaint = new SKPaint
        {
            Color = new SKColor(255, 255, 255, 255),
            IsAntialias = true,
            Style = SKPaintStyle.Fill
        };
        _transformHandleStrokePaint = new SKPaint
        {
            Color = new SKColor(0, 0, 0, 220),
            StrokeWidth = 1.5f,
            IsAntialias = true,
            Style = SKPaintStyle.Stroke
        };
        _transformStemPaint = new SKPaint
        {
            Color = new SKColor(0, 200, 255, 200),
            StrokeWidth = 1f,
            IsAntialias = false,
            Style = SKPaintStyle.Stroke
        };
        _transformPivotPaint = new SKPaint
        {
            Color = new SKColor(255, 100, 0, 230),
            StrokeWidth = 1.5f,
            IsAntialias = true,
            Style = SKPaintStyle.Stroke
        };

        _prevOnionPaint = new SKPaint
        {
            FilterQuality = SKFilterQuality.None,
            IsAntialias = false
        };
        _nextOnionPaint = new SKPaint
        {
            FilterQuality = SKFilterQuality.None,
            IsAntialias = false
        };

        InitializeCheckerboardShader();
    }

    private void DisposeSkiaResources()
    {
        if (_checkerboardPaint != null)
        {
            _checkerboardPaint.Shader = null;
            _checkerboardPaint.Dispose();
            _checkerboardPaint = null;
        }
        _checkerboardShader?.Dispose();
        _checkerboardShader = null;

        _bitmapPaint?.Dispose();
        _bitmapPaint = null;
        _tiledNeighborPaint?.Dispose();
        _tiledNeighborPaint = null;
        _tiledBorderPaint?.Dispose();
        _tiledBorderPaint = null;
        _gridPaint?.Dispose();
        _gridPaint = null;
        _tileGridPaint?.Dispose();
        _tileGridPaint = null;

        if (_symmetryPaint != null)
        {
            _symmetryPaint.PathEffect = null;
            _symmetryPaint.Dispose();
            _symmetryPaint = null;
        }
        _symmetryDashEffect?.Dispose();
        _symmetryDashEffect = null;

        _previewFillPaint?.Dispose();
        _previewFillPaint = null;

        if (_selectionPaint != null)
        {
            _selectionPaint.PathEffect = null;
            _selectionPaint.Dispose();
            _selectionPaint = null;
        }
        _selectionDashEffect?.Dispose();
        _selectionDashEffect = null;
        _selectionMarqueePath?.Dispose();
        _selectionMarqueePath = null;

        _cursorHoverPaint?.Dispose();
        _cursorHoverPaint = null;
        _referenceOverlayPaint?.Dispose();
        _referenceOverlayPaint = null;

        if (_transformOutlinePaint != null)
        {
            _transformOutlinePaint.PathEffect = null;
            _transformOutlinePaint.Dispose();
            _transformOutlinePaint = null;
        }
        _transformOutlineDashEffect?.Dispose();
        _transformOutlineDashEffect = null;
        _transformOutlinePath?.Dispose();
        _transformOutlinePath = null;

        _transformHandleFillPaint?.Dispose();
        _transformHandleFillPaint = null;
        _transformHandleStrokePaint?.Dispose();
        _transformHandleStrokePaint = null;
        _transformStemPaint?.Dispose();
        _transformStemPaint = null;
        _transformPivotPaint?.Dispose();
        _transformPivotPaint = null;

        _transformPreviewBitmap?.Dispose();
        _transformPreviewBitmap = null;

        _toolPreviewBitmap?.Dispose();
        _toolPreviewBitmap = null;
        _toolPreviewPixels = null;

        _compositeBitmap?.Dispose();
        _compositeBitmap = null;
        _compositePixels = null;
        _isDirtyComposite = true;

        DisposeOnionSkinResources();
    }

    private void InitializeCheckerboardShader()
    {
        if (_checkerboardPaint == null) return;

        int checkerSize = CanvasViewModel?.CheckerSize ?? 16;
        if (checkerSize < 2) checkerSize = 16;
        int halfSize = Math.Max(1, checkerSize / 2);

        SKColor lightColor = SKColor.TryParse(CanvasViewModel?.ColorCheckerLight, out var cl) ? cl : new SKColor(42, 46, 64);
        SKColor darkColor = SKColor.TryParse(CanvasViewModel?.ColorCheckerDark, out var cd) ? cd : new SKColor(31, 35, 50);

        using var tileBitmap = new SKBitmap(checkerSize, checkerSize, SKColorType.Rgba8888, SKAlphaType.Premul);
        for (int y = 0; y < checkerSize; y++)
        {
            for (int x = 0; x < checkerSize; x++)
            {
                bool isLight = ((x / halfSize) + (y / halfSize)) % 2 == 0;
                tileBitmap.SetPixel(x, y, isLight ? lightColor : darkColor);
            }
        }

        var shader = SKShader.CreateBitmap(tileBitmap, SKShaderTileMode.Repeat, SKShaderTileMode.Repeat);
        _checkerboardPaint.Shader = null;
        _checkerboardShader?.Dispose();
        _checkerboardShader = shader;
        _checkerboardPaint.Shader = _checkerboardShader;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        SubscribeToMainViewModel(DataContext as MainViewModel);
        if (DataContext is MainViewModel mainVm)
        {
            CanvasViewModel = mainVm.CanvasViewModel;
            ToolViewModel = mainVm.ToolViewModel;
            PaletteViewModel = mainVm.PaletteViewModel;
            HistoryViewModel = mainVm.HistoryViewModel;
            IsTiledMode = mainVm.IsTiledMode;
        }
    }

    private void SubscribeToMainViewModel(MainViewModel? mainVm)
    {
        if (ReferenceEquals(_subscribedMainViewModel, mainVm))
        {
            return;
        }

        if (_subscribedMainViewModel != null)
        {
            _subscribedMainViewModel.PropertyChanged -= OnMainViewModelPropertyChanged;
            _subscribedMainViewModel = null;
        }

        if (mainVm != null)
        {
            _subscribedMainViewModel = mainVm;
            _subscribedMainViewModel.PropertyChanged += OnMainViewModelPropertyChanged;
        }
    }

    private void OnMainViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsTiledMode) && _subscribedMainViewModel != null)
        {
            IsTiledMode = _subscribedMainViewModel.IsTiledMode;
        }
    }

    private void SubscribeToHistory(HistoryViewModel? historyVm)
    {
        var nextService = historyVm?.Service;
        if (ReferenceEquals(_subscribedHistoryService, nextService))
        {
            return;
        }

        if (_subscribedHistoryService != null)
        {
            _subscribedHistoryService.HistoryChanged -= MarkCompositeDirty;
            _subscribedHistoryService = null;
        }

        if (nextService != null)
        {
            _subscribedHistoryService = nextService;
            _subscribedHistoryService.HistoryChanged += MarkCompositeDirty;
        }
    }

    private void OnToolViewModelChanged()
    {
        if (_subscribedToolViewModel != null)
        {
            _subscribedToolViewModel.PropertyChanged -= OnToolViewModelPropertyChanged;
            _subscribedToolViewModel = null;
        }

        if (_toolViewModel != null)
        {
            _subscribedToolViewModel = _toolViewModel;
            _subscribedToolViewModel.PropertyChanged += OnToolViewModelPropertyChanged;
            SyncToolContext();
        }

        InvalidateVisual();
    }

    private void OnToolViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        SyncToolContext();
        if (e.PropertyName == nameof(ToolViewModel.ActiveTool) &&
            ToolViewModel?.ActiveTool != CanvasToolType.Transform &&
            !_isPanning &&
            !_isSpacePressed)
        {
            SetCursorSafe(Cursor.Default);
        }

        if (e.PropertyName is nameof(ToolViewModel.ActiveTool)
            or nameof(ToolViewModel.BrushSize)
            or nameof(ToolViewModel.SelectedDitherPattern)
            or nameof(ToolViewModel.SelectedPatternPreset)
            or nameof(ToolViewModel.SelectedGradientPreset)
            or nameof(ToolViewModel.GradientType)
            or nameof(ToolViewModel.IsShapeFilled)
            or nameof(ToolViewModel.SprayRadius)
            or nameof(ToolViewModel.SprayDensity))
        {
            InvalidateVisual();
        }
    }

    private void OnPaletteViewModelChanged()
    {
        if (_subscribedPaletteViewModel != null)
        {
            _subscribedPaletteViewModel.PropertyChanged -= OnPaletteViewModelPropertyChanged;
            _subscribedPaletteViewModel = null;
        }

        if (_paletteViewModel != null)
        {
            _subscribedPaletteViewModel = _paletteViewModel;
            _subscribedPaletteViewModel.PropertyChanged += OnPaletteViewModelPropertyChanged;
            SyncToolContext();
        }
    }

    private void OnPaletteViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PaletteViewModel.PrimaryColor) or nameof(PaletteViewModel.SecondaryColor))
        {
            SyncToolContext();
        }
    }

    private void OnCanvasViewModelChanged()
    {
        UnsubscribeCanvasViewModel();

        _isDirtyComposite = true;
        _hasInitializedViewport = false;

        if (CanvasViewModel != null)
        {
            _subscribedCanvasViewModel = CanvasViewModel;
            _subscribedCanvasViewModel.PropertyChanged += OnCanvasViewModelPropertyChanged;

            SubscribeToCanvas(CanvasViewModel.Canvas);
            SubscribeToReferenceOverlay(CanvasViewModel.ReferenceOverlay);
            SubscribeToSelection(CanvasViewModel.Selection);
            SyncToolContext();
        }

        InvalidateVisual();
    }

    private void UnsubscribeCanvasViewModel()
    {
        if (_subscribedCanvasViewModel != null)
        {
            _subscribedCanvasViewModel.PropertyChanged -= OnCanvasViewModelPropertyChanged;
            _subscribedCanvasViewModel = null;
        }

        SubscribeToCanvas(null);
        SubscribeToReferenceOverlay(null);
        SubscribeToSelection(null);
    }

    private void SubscribeToCanvas(PixelCanvas? canvas)
    {
        if (ReferenceEquals(_subscribedCanvas, canvas))
        {
            return;
        }

        if (_subscribedCanvas != null)
        {
            _subscribedCanvas.PixelsChanged -= MarkCompositeDirty;
            _subscribedCanvas.FrameChanged -= OnFrameChanged;
            _subscribedCanvas.OnionSkin.PropertyChanged -= OnOnionSkinPropertyChanged;
            _subscribedCanvas.PropertyChanged -= OnPixelCanvasPropertyChanged;
            _subscribedCanvas.Layers.CollectionChanged -= OnLayersCollectionChanged;
            UnhookAllLayers();
            _subscribedCanvas = null;
        }

        if (canvas != null)
        {
            _subscribedCanvas = canvas;
            _subscribedCanvas.PixelsChanged += MarkCompositeDirty;
            _subscribedCanvas.FrameChanged += OnFrameChanged;
            _subscribedCanvas.OnionSkin.PropertyChanged += OnOnionSkinPropertyChanged;
            _subscribedCanvas.PropertyChanged += OnPixelCanvasPropertyChanged;
            _subscribedCanvas.Layers.CollectionChanged += OnLayersCollectionChanged;
            HookCurrentLayers(canvas.Layers);
        }
    }

    private void HookCurrentLayers(IList<Layer> layers)
    {
        for (int i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            if (!_subscribedLayers.Contains(layer))
            {
                layer.PropertyChanged += OnLayerPropertyChanged;
                _subscribedLayers.Add(layer);
            }
        }
    }

    private void UnhookAllLayers()
    {
        for (int i = 0; i < _subscribedLayers.Count; i++)
        {
            _subscribedLayers[i].PropertyChanged -= OnLayerPropertyChanged;
        }
        _subscribedLayers.Clear();
    }

    private void OnLayersCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            UnhookAllLayers();
            if (_subscribedCanvas != null)
            {
                HookCurrentLayers(_subscribedCanvas.Layers);
            }
        }
        else
        {
            if (e.OldItems != null)
            {
                foreach (var item in e.OldItems)
                {
                    if (item is Layer oldLayer)
                    {
                        oldLayer.PropertyChanged -= OnLayerPropertyChanged;
                        _subscribedLayers.Remove(oldLayer);
                    }
                }
            }

            if (e.NewItems != null)
            {
                foreach (var item in e.NewItems)
                {
                    if (item is Layer newLayer && !_subscribedLayers.Contains(newLayer))
                    {
                        newLayer.PropertyChanged += OnLayerPropertyChanged;
                        _subscribedLayers.Add(newLayer);
                    }
                }
            }
        }

        SyncToolContext();
        MarkCompositeDirty();
    }

    private void OnLayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        MarkCompositeDirty();
    }

    private void OnPixelCanvasPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PixelCanvas.ActiveLayer))
        {
            SyncToolContext();
        }
        MarkCompositeDirty();
    }

    private void SubscribeToReferenceOverlay(ReferenceImageOverlay? overlay)
    {
        if (ReferenceEquals(_subscribedReferenceOverlay, overlay))
        {
            return;
        }

        if (_subscribedReferenceOverlay != null)
        {
            _subscribedReferenceOverlay.PropertyChanged -= OnReferenceOverlayPropertyChanged;
            _subscribedReferenceOverlay = null;
        }

        if (overlay != null)
        {
            _subscribedReferenceOverlay = overlay;
            _subscribedReferenceOverlay.PropertyChanged += OnReferenceOverlayPropertyChanged;
        }
    }

    private void OnReferenceOverlayPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        InvalidateVisual();
    }

    private void SubscribeToSelection(SelectionModel? selection)
    {
        if (ReferenceEquals(_subscribedSelection, selection))
        {
            return;
        }

        if (_subscribedSelection != null)
        {
            _subscribedSelection.PropertyChanged -= OnSelectionPropertyChanged;
            _subscribedSelection = null;
        }

        if (selection != null)
        {
            _subscribedSelection = selection;
            _subscribedSelection.PropertyChanged += OnSelectionPropertyChanged;
        }
    }

    private void OnSelectionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        InvalidateVisual();
    }

    private void OnCanvasViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CanvasViewModel.Canvas) && CanvasViewModel != null)
        {
            SubscribeToCanvas(CanvasViewModel.Canvas);
            SyncToolContext();
            MarkCompositeDirty();
            return;
        }

        if (e.PropertyName == nameof(CanvasViewModel.ReferenceOverlay) && CanvasViewModel != null)
        {
            SubscribeToReferenceOverlay(CanvasViewModel.ReferenceOverlay);
            InvalidateVisual();
            return;
        }

        if (e.PropertyName == nameof(CanvasViewModel.Selection) && CanvasViewModel != null)
        {
            SubscribeToSelection(CanvasViewModel.Selection);
            SyncToolContext();
            InvalidateVisual();
            return;
        }

        if (e.PropertyName is nameof(CanvasViewModel.CheckerSize) or nameof(CanvasViewModel.ColorCheckerLight) or nameof(CanvasViewModel.ColorCheckerDark))
        {
            InitializeCheckerboardShader();
        }

        if (e.PropertyName == nameof(CanvasViewModel.IsPlaying) && CanvasViewModel != null)
        {
            IsPlaying = CanvasViewModel.IsPlaying;
        }

        if (e.PropertyName is nameof(CanvasViewModel.ShowSymmetryX)
            or nameof(CanvasViewModel.ShowSymmetryY)
            or nameof(CanvasViewModel.SymmetryAxisX)
            or nameof(CanvasViewModel.SymmetryAxisY))
        {
            SyncToolContext();
        }

        InvalidateVisual();
    }

    private void OnFrameChanged(int newFrameIndex)
    {
        MarkCompositeDirty();
    }

    private void OnOnionSkinPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        MarkCompositeDirty();
    }

    public void MarkCompositeDirty()
    {
        _isDirtyComposite = true;
        if (Dispatcher.UIThread.CheckAccess())
        {
            InvalidateVisual();
        }
        else
        {
            Dispatcher.UIThread.Post(InvalidateVisual, DispatcherPriority.Render);
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (!_hasInitializedViewport && CanvasViewModel != null && Bounds.Width > 0 && Bounds.Height > 0)
        {
            CenterCanvasInViewport();
            _hasInitializedViewport = true;
        }
    }

    private void CenterCanvasInViewport()
    {
        if (CanvasViewModel == null) return;
        float cw = CanvasViewModel.CanvasWidth * CanvasViewModel.Zoom;
        float ch = CanvasViewModel.CanvasHeight * CanvasViewModel.Zoom;
        float scale = GetRenderScale();
        _panX = SnapToDevicePixel((float)(Bounds.Width - cw) / 2f, scale);
        _panY = SnapToDevicePixel((float)(Bounds.Height - ch) / 2f, scale);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        context.Custom(this);
    }

    bool ICustomDrawOperation.HitTest(Point p) => Bounds.Contains(p);

    bool IEquatable<ICustomDrawOperation>.Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);

    void IDisposable.Dispose()
    {
        // Reusable Skia paints and composite buffers are retained across frames for the lifetime
        // of PixelCanvasControl. Avalonia calls ICustomDrawOperation.Dispose() at the conclusion
        // of every frame; disposing them here causes an AccessViolationException on frame 2.
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        EnsureSkiaResources();
        _hasLoggedRenderError = false;

        SubscribeToMainViewModel(DataContext as MainViewModel);
        if (_canvasViewModel != null)
        {
            _subscribedCanvasViewModel = _canvasViewModel;
            _subscribedCanvasViewModel.PropertyChanged += OnCanvasViewModelPropertyChanged;
            SubscribeToCanvas(_canvasViewModel.Canvas);
            SubscribeToReferenceOverlay(_canvasViewModel.ReferenceOverlay);
            SubscribeToSelection(_canvasViewModel.Selection);
        }

        if (_toolViewModel != null)
        {
            _subscribedToolViewModel = _toolViewModel;
            _subscribedToolViewModel.PropertyChanged += OnToolViewModelPropertyChanged;
        }

        if (_paletteViewModel != null)
        {
            _subscribedPaletteViewModel = _paletteViewModel;
            _subscribedPaletteViewModel.PropertyChanged += OnPaletteViewModelPropertyChanged;
        }

        SubscribeToHistory(_historyViewModel);
        SyncToolContext();
        _isDirtyComposite = true;
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);

        if (_isPanning)
        {
            _isPanning = false;
        }

        if (_isDrawing)
        {
            CancelActiveTool();
        }

        SubscribeToMainViewModel(null);
        UnsubscribeCanvasViewModel();
        SubscribeToHistory(null);

        if (_subscribedToolViewModel != null)
        {
            _subscribedToolViewModel.PropertyChanged -= OnToolViewModelPropertyChanged;
            _subscribedToolViewModel = null;
        }

        if (_subscribedPaletteViewModel != null)
        {
            _subscribedPaletteViewModel.PropertyChanged -= OnPaletteViewModelPropertyChanged;
            _subscribedPaletteViewModel = null;
        }

        if (_toolContext != null)
        {
            _toolContext.PrimaryColorChanged -= OnToolContextPrimaryColorChanged;
            _toolContext = null;
        }

        DisposeSkiaResources();
    }

    void ICustomDrawOperation.Render(ImmediateDrawingContext context)
    {
        var leaseFeature = context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) as ISkiaSharpApiLeaseFeature;
        if (leaseFeature == null) return;

        using var lease = leaseFeature.Lease();
        var canvas = lease.SkCanvas;
        var vm = CanvasViewModel;
        if (vm == null || vm.Canvas == null) return;

        EnsureSkiaResources();

        float scale = GetRenderScale(canvas);
        GetSnappedViewportOrigin(scale, out float panX, out float panY);
        UpdateStrokeWidthsForScale(scale);

        float zoom = vm.Zoom;
        int canvasW = vm.CanvasWidth;
        int canvasH = vm.CanvasHeight;
        float destW = canvasW * zoom;
        float destH = canvasH * zoom;
        var destRect = new SKRect(panX, panY, panX + destW, panY + destH);

        int saveCount = canvas.Save();
        try
        {
            EnsureCompositeUpdated(vm.Canvas);

            // 1 & 2. Background and Composite Layers (Seamless 3x3 Tiled Mode or Single View)
            if (IsTiledMode)
            {
                // 3x3 repetition of composite
                // Central tile (tx=0, ty=0) at 100%, 8 neighboring tiles at ~40% opacity with subtle separator border
                for (int ty = -1; ty <= 1; ty++)
                {
                    for (int tx = -1; tx <= 1; tx++)
                    {
                        float offsetX = SnapToDevicePixel(panX + (tx * destW), scale);
                        float offsetY = SnapToDevicePixel(panY + (ty * destH), scale);
                        var tileRect = new SKRect(offsetX, offsetY, offsetX + destW, offsetY + destH);

                        // Checkerboard
                        canvas.DrawRect(tileRect, _checkerboardPaint!);

                        // Onion skinning on central tile
                        if (tx == 0 && ty == 0 && vm.Canvas.OnionSkin.IsEnabled && vm.Canvas.Frames.Count > 1)
                        {
                            RenderOnionSkinPass(canvas, tileRect, vm.Canvas);
                        }

                        if (_compositeBitmap != null)
                        {
                            if (tx == 0 && ty == 0)
                            {
                                canvas.DrawBitmap(_compositeBitmap, tileRect, _bitmapPaint);
                            }
                            else
                            {
                                canvas.DrawBitmap(_compositeBitmap, tileRect, _tiledNeighborPaint);
                            }
                        }

                        // Boundary separator grid between tiles
                        var borderRect = SnapRectStrokeToDevicePixel(tileRect, scale);
                        canvas.DrawRect(borderRect, _tiledBorderPaint!);
                    }
                }
            }
            else
            {
                // 1. Checkerboard transparency background
                canvas.DrawRect(destRect, _checkerboardPaint!);

                // Onion skinning pass (Pass 1: Prev frames, Pass 2: Next frames)
                if (vm.Canvas.OnionSkin.IsEnabled && vm.Canvas.Frames.Count > 1)
                {
                    RenderOnionSkinPass(canvas, destRect, vm.Canvas);
                }

                // 2. Offscreen composite of layers with SKFilterQuality.None (Nearest Neighbor)
                if (_compositeBitmap != null)
                {
                    canvas.DrawBitmap(_compositeBitmap, destRect, _bitmapPaint);
                }
            }

            // 2.5. Reference Image Overlay
            RenderReferenceOverlay(canvas, destRect, vm.ReferenceOverlay);

            // 3. Tool live preview overlay (routed to ITool.GetPreviewPixels)
            RenderToolPreview(canvas, destRect, canvasW, canvasH, zoom);

            // 3.5. Free Transform Overlay
            if (ToolViewModel?.ActiveTool == CanvasToolType.Transform && ToolViewModel.TransformTool.ActiveSession != null)
            {
                RenderTransformOverlay(canvas, destRect, zoom, ToolViewModel.TransformTool.ActiveSession);
            }

            // 4. Adaptive pixel grid when zoom >= 4x
            if (vm.ShowGrid && zoom >= vm.PixelGridMinZoom)
            {
                RenderPixelGrid(canvas, destRect, canvasW, canvasH, zoom, scale);
            }

            // 4.5. Tile grid overlay
            if (vm.ShowTileGrid && vm.TileGridSize > 1)
            {
                RenderTileGrid(canvas, destRect, canvasW, canvasH, zoom, vm.TileGridSize, scale);
            }

            // 5. Symmetry axes X / Y
            if (vm.ShowSymmetryX || vm.ShowSymmetryY)
            {
                RenderSymmetryAxes(canvas, destRect, canvasW, canvasH, zoom, vm, scale);
            }

            // 6. Selection outline (marching ants, supporting SelectionModel.Mask)
            if (vm.Selection.IsActive)
            {
                RenderSelectionMarquee(canvas, destRect, zoom, vm.Selection, scale);
            }

            // 7. Hover cursor pixel outline
            if (_isHovering && _currentHoverPixelX >= 0 && _currentHoverPixelX < canvasW &&
                _currentHoverPixelY >= 0 && _currentHoverPixelY < canvasH && !_isDrawing)
            {
                RenderCursorHover(canvas, destRect, zoom, scale);
            }

            _hasLoggedRenderError = false;
        }
        catch (Exception ex)
        {
            if (!_hasLoggedRenderError)
            {
                _hasLoggedRenderError = true;
                AppLogger.LogError("PixelCanvasControl", "Exception occurred during Skia canvas render pass", ex);
            }
        }
        finally
        {
            canvas.RestoreToCount(saveCount);
        }
    }

    private void UpdateStrokeWidthsForScale(float scale)
    {
        float onePx = 1f / scale;
        float oneHalfPx = MathF.Max(1f, MathF.Round(1.5f * scale)) / scale;
        float tilePx = MathF.Max(1f, MathF.Round(1.2f * scale)) / scale;

        if (_gridPaint != null) _gridPaint.StrokeWidth = onePx;
        if (_tiledBorderPaint != null) _tiledBorderPaint.StrokeWidth = onePx;
        if (_cursorHoverPaint != null) _cursorHoverPaint.StrokeWidth = onePx;
        if (_transformStemPaint != null) _transformStemPaint.StrokeWidth = onePx;
        if (_tileGridPaint != null) _tileGridPaint.StrokeWidth = tilePx;
        if (_selectionPaint != null) _selectionPaint.StrokeWidth = oneHalfPx;
        if (_symmetryPaint != null) _symmetryPaint.StrokeWidth = oneHalfPx;
        if (_transformOutlinePaint != null) _transformOutlinePaint.StrokeWidth = oneHalfPx;
    }

    private void EnsureCompositeUpdated(PixelCanvas pixelCanvas)
    {
        int w = pixelCanvas.Width;
        int h = pixelCanvas.Height;
        int total = w * h;

        if (_compositeBitmap == null || _compositeBitmap.Width != w || _compositeBitmap.Height != h)
        {
            _compositeBitmap?.Dispose();
            _compositeBitmap = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            _compositePixels = new PixelColor[total];

            _isDirtyComposite = true;
        }

        if (_isDirtyComposite && _compositePixels != null)
        {
            pixelCanvas.GetCompositePixels(_compositePixels);

            unsafe
            {
                fixed (PixelColor* src = _compositePixels)
                {
                    Buffer.MemoryCopy(src, (void*)_compositeBitmap.GetPixels(), (long)total * 4, (long)total * 4);
                }
            }
            _compositeBitmap.NotifyPixelsChanged();

            _isDirtyComposite = false;
        }
    }

    private void RenderOnionSkinPass(SKCanvas canvas, SKRect destRect, PixelCanvas canvasModel)
    {
        var onion = canvasModel.OnionSkin;
        if (!onion.IsEnabled || canvasModel.Frames.Count <= 1 || _prevOnionPaint == null || _nextOnionPaint == null)
        {
            return;
        }

        UpdateOnionSkinFilters(onion);

        int w = canvasModel.Width;
        int h = canvasModel.Height;
        EnsureOnionPixelBuffer(w, h);
        int total = w * h;

        int currentFrame = canvasModel.CurrentFrameIndex;
        int totalFrames = canvasModel.Frames.Count;
        Guid? singleLayerId = onion.ActiveLayerOnly ? canvasModel.ActiveLayer?.Id : null;
        int slotIndex = 0;

        // Pass 1: Previous Frames
        int prevCount = onion.PrevFramesCount;
        for (int k = 1; k <= prevCount; k++)
        {
            int frameIdx = currentFrame - k;
            if (frameIdx >= 0)
            {
                var bitmap = GetOrCreateOnionBitmap(slotIndex++, w, h);
                canvasModel.GetFrameCompositePixels(frameIdx, _onionPixelBuffer, singleLayerId);

                unsafe
                {
                    fixed (PixelColor* src = _onionPixelBuffer)
                    {
                        Buffer.MemoryCopy(src, (void*)bitmap.GetPixels(), (long)total * 4, (long)total * 4);
                    }
                }
                bitmap.NotifyPixelsChanged();

                float fade = 1.0f - ((float)(k - 1) / prevCount);
                float alpha = Math.Clamp(onion.MaxOpacity * fade, 0.0f, 1.0f);
                byte byteAlpha = (byte)(alpha * 255f);

                _prevOnionPaint.Color = new SKColor(255, 255, 255, byteAlpha);
                canvas.DrawBitmap(bitmap, destRect, _prevOnionPaint);
            }
        }

        // Pass 2: Next Frames
        int nextCount = onion.NextFramesCount;
        for (int k = 1; k <= nextCount; k++)
        {
            int frameIdx = currentFrame + k;
            if (frameIdx < totalFrames)
            {
                var bitmap = GetOrCreateOnionBitmap(slotIndex++, w, h);
                canvasModel.GetFrameCompositePixels(frameIdx, _onionPixelBuffer, singleLayerId);

                unsafe
                {
                    fixed (PixelColor* src = _onionPixelBuffer)
                    {
                        Buffer.MemoryCopy(src, (void*)bitmap.GetPixels(), (long)total * 4, (long)total * 4);
                    }
                }
                bitmap.NotifyPixelsChanged();

                float fade = 1.0f - ((float)(k - 1) / nextCount);
                float alpha = Math.Clamp(onion.MaxOpacity * fade, 0.0f, 1.0f);
                byte byteAlpha = (byte)(alpha * 255f);

                _nextOnionPaint.Color = new SKColor(255, 255, 255, byteAlpha);
                canvas.DrawBitmap(bitmap, destRect, _nextOnionPaint);
            }
        }
    }

    private void UpdateOnionSkinFilters(OnionSkinSettings settings)
    {
        if (_prevOnionPaint == null || _nextOnionPaint == null) return;

        if (_prevColorFilter == null || settings.PrevFrameTint != _cachedPrevTint)
        {
            _prevOnionPaint.ColorFilter = null;
            _prevColorFilter?.Dispose();
            _cachedPrevTint = settings.PrevFrameTint;
            var skColor = new SKColor(_cachedPrevTint.R, _cachedPrevTint.G, _cachedPrevTint.B, _cachedPrevTint.A);
            _prevColorFilter = SKColorFilter.CreateBlendMode(skColor, SKBlendMode.SrcATop);
            _prevOnionPaint.ColorFilter = _prevColorFilter;
        }

        if (_nextColorFilter == null || settings.NextFrameTint != _cachedNextTint)
        {
            _nextOnionPaint.ColorFilter = null;
            _nextColorFilter?.Dispose();
            _cachedNextTint = settings.NextFrameTint;
            var skColor = new SKColor(_cachedNextTint.R, _cachedNextTint.G, _cachedNextTint.B, _cachedNextTint.A);
            _nextColorFilter = SKColorFilter.CreateBlendMode(skColor, SKBlendMode.SrcATop);
            _nextOnionPaint.ColorFilter = _nextColorFilter;
        }
    }

    private SKBitmap GetOrCreateOnionBitmap(int slotIndex, int width, int height)
    {
        if (slotIndex < 0)
        {
            slotIndex = 0;
        }

        if (slotIndex >= _onionBitmaps.Length)
        {
            Array.Resize(ref _onionBitmaps, slotIndex + 1);
        }

        var existing = _onionBitmaps[slotIndex];
        if (existing == null || existing.Width != width || existing.Height != height)
        {
            existing?.Dispose();
            existing = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            _onionBitmaps[slotIndex] = existing;
        }

        return existing;
    }

    private void EnsureOnionPixelBuffer(int width, int height)
    {
        int total = width * height;
        if (_onionPixelBuffer == null || _onionPixelBuffer.Length != total || _onionBufferWidth != width || _onionBufferHeight != height)
        {
            _onionPixelBuffer = new PixelColor[total];
            _onionBufferWidth = width;
            _onionBufferHeight = height;
        }
    }

    private void DisposeOnionSkinResources()
    {
        if (_prevOnionPaint != null)
        {
            _prevOnionPaint.ColorFilter = null;
            _prevOnionPaint.Dispose();
            _prevOnionPaint = null;
        }

        if (_nextOnionPaint != null)
        {
            _nextOnionPaint.ColorFilter = null;
            _nextOnionPaint.Dispose();
            _nextOnionPaint = null;
        }

        _prevColorFilter?.Dispose();
        _prevColorFilter = null;
        _nextColorFilter?.Dispose();
        _nextColorFilter = null;

        for (int i = 0; i < _onionBitmaps.Length; i++)
        {
            _onionBitmaps[i]?.Dispose();
            _onionBitmaps[i] = null;
        }
    }

    private void RenderTransformOverlay(SKCanvas canvas, SKRect destRect, float zoom, TransformSession session)
    {
        int origW = session.OriginalBounds.Width;
        int origH = session.OriginalBounds.Height;
        if (origW <= 0 || origH <= 0 || session.OriginalPixels.Length < origW * origH) return;

        // 1. Draw transformed preview bitmap (safe pinned copy into native SKBitmap memory)
        if (_transformPreviewBitmap == null || _transformPreviewBitmap.Width != origW || _transformPreviewBitmap.Height != origH)
        {
            _transformPreviewBitmap?.Dispose();
            _transformPreviewBitmap = new SKBitmap(origW, origH, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        }

        long byteCount = (long)origW * origH * 4;
        unsafe
        {
            fixed (PixelColor* src = session.OriginalPixels)
            {
                Buffer.MemoryCopy(src, (void*)_transformPreviewBitmap.GetPixels(), byteCount, byteCount);
            }
        }
        _transformPreviewBitmap.NotifyPixelsChanged();

        canvas.Save();
        canvas.Translate(destRect.Left, destRect.Top);
        canvas.Scale(zoom);

        var matrix = session.ComputeMatrix();
        canvas.Concat(ref matrix);

        var srcRect = new SKRect(session.OriginalBounds.Left, session.OriginalBounds.Top, session.OriginalBounds.Right, session.OriginalBounds.Bottom);
        canvas.DrawBitmap(_transformPreviewBitmap, srcRect, _bitmapPaint);
        canvas.Restore();

        // 2. Draw transformed bounding box outline & handles in screen coordinates
        float left = session.OriginalBounds.Left;
        float top = session.OriginalBounds.Top;
        float right = session.OriginalBounds.Right;
        float bottom = session.OriginalBounds.Bottom;
        float midX = left + origW / 2.0f;
        float midY = top + origH / 2.0f;

        SKPoint ToScreen(SKPoint pt)
        {
            var mapped = matrix.MapPoint(pt);
            return new SKPoint(destRect.Left + mapped.X * zoom, destRect.Top + mapped.Y * zoom);
        }

        var scrTL = ToScreen(new SKPoint(left, top));
        var scrTR = ToScreen(new SKPoint(right, top));
        var scrBR = ToScreen(new SKPoint(right, bottom));
        var scrBL = ToScreen(new SKPoint(left, bottom));

        var scrTM = ToScreen(new SKPoint(midX, top));
        var scrRM = ToScreen(new SKPoint(right, midY));
        var scrBM = ToScreen(new SKPoint(midX, bottom));
        var scrLM = ToScreen(new SKPoint(left, midY));

        var scrRot = ToScreen(new SKPoint(midX, top - 20.0f));
        var scrPivot = ToScreen(session.Pivot);

        _transformOutlinePath ??= new SKPath();
        _transformOutlinePath.Rewind();
        _transformOutlinePath.MoveTo(scrTL);
        _transformOutlinePath.LineTo(scrTR);
        _transformOutlinePath.LineTo(scrBR);
        _transformOutlinePath.LineTo(scrBL);
        _transformOutlinePath.Close();
        canvas.DrawPath(_transformOutlinePath, _transformOutlinePaint!);

        // Rotation stem line & circle handle
        canvas.DrawLine(scrTM, scrRot, _transformStemPaint!);
        canvas.DrawCircle(scrRot, 6.0f, _transformHandleFillPaint!);
        canvas.DrawCircle(scrRot, 6.0f, _transformHandleStrokePaint!);

        // 8 handles (square 8x8)
        DrawTransformHandle(canvas, scrTL);
        DrawTransformHandle(canvas, scrTR);
        DrawTransformHandle(canvas, scrBR);
        DrawTransformHandle(canvas, scrBL);
        DrawTransformHandle(canvas, scrTM);
        DrawTransformHandle(canvas, scrRM);
        DrawTransformHandle(canvas, scrBM);
        DrawTransformHandle(canvas, scrLM);

        // Pivot crosshair
        canvas.DrawLine(scrPivot.X - 5, scrPivot.Y, scrPivot.X + 5, scrPivot.Y, _transformPivotPaint!);
        canvas.DrawLine(scrPivot.X, scrPivot.Y - 5, scrPivot.X, scrPivot.Y + 5, _transformPivotPaint!);
    }

    private void DrawTransformHandle(SKCanvas canvas, SKPoint center, float size = 8.0f)
    {
        float half = size / 2.0f;
        var rect = new SKRect(center.X - half, center.Y - half, center.X + half, center.Y + half);
        canvas.DrawRect(rect, _transformHandleFillPaint!);
        canvas.DrawRect(rect, _transformHandleStrokePaint!);
    }

    private void UpdateTransformCursor(TransformHandle handle)
    {
        Cursor? targetCursor = handle switch
        {
            TransformHandle.Rotate => CrossCursor,
            TransformHandle.TopLeft or TransformHandle.BottomRight => TopLeftCornerCursor,
            TransformHandle.TopRight or TransformHandle.BottomLeft => TopRightCornerCursor,
            TransformHandle.Top or TransformHandle.Bottom => SizeNorthSouthCursor,
            TransformHandle.Left or TransformHandle.Right => SizeWestEastCursor,
            TransformHandle.Move => SizeAllCursor,
            _ => Cursor.Default
        };

        SetCursorSafe(targetCursor);
    }

    private void SetCursorSafe(Cursor? cursor)
    {
        if (cursor != null && !ReferenceEquals(Cursor, cursor))
        {
            Cursor = cursor;
        }
    }

    private void RenderReferenceOverlay(SKCanvas canvas, SKRect destRect, ReferenceImageOverlay? overlay)
    {
        if (overlay == null || !overlay.IsVisible || !overlay.HasImage || overlay.Bitmap == null || _referenceOverlayPaint == null) return;

        byte alpha = (byte)Math.Clamp((int)(overlay.Opacity * 255f), 0, 255);
        if (alpha == 0) return;

        _referenceOverlayPaint.Color = new SKColor(255, 255, 255, alpha);
        canvas.DrawBitmap(overlay.Bitmap, destRect, _referenceOverlayPaint);
    }

    private void RenderPixelGrid(SKCanvas canvas, SKRect destRect, int canvasW, int canvasH, float zoom, float scale)
    {
        if (_gridPaint == null) return;

        float left = destRect.Left;
        float top = destRect.Top;
        float right = destRect.Right;
        float bottom = destRect.Bottom;

        // Viewport culling: only draw grid lines within the visible clip bounds to guarantee 60+ FPS on large canvases
        var clip = canvas.LocalClipBounds;
        float visibleLeft = Math.Max(left, clip.Left);
        float visibleRight = Math.Min(right, clip.Right);
        float visibleTop = Math.Max(top, clip.Top);
        float visibleBottom = Math.Min(bottom, clip.Bottom);

        if (visibleLeft >= visibleRight || visibleTop >= visibleBottom)
        {
            return;
        }

        int startX = Math.Max(0, (int)Math.Floor((visibleLeft - left) / zoom));
        int endX = Math.Min(canvasW, (int)Math.Ceiling((visibleRight - left) / zoom));

        // Vertical lines
        for (int x = startX; x <= endX; x++)
        {
            float posX = SnapStrokeCenter(left + (x * zoom), scale);
            canvas.DrawLine(posX, visibleTop, posX, visibleBottom, _gridPaint);
        }

        int startY = Math.Max(0, (int)Math.Floor((visibleTop - top) / zoom));
        int endY = Math.Min(canvasH, (int)Math.Ceiling((visibleBottom - top) / zoom));

        // Horizontal lines
        for (int y = startY; y <= endY; y++)
        {
            float posY = SnapStrokeCenter(top + (y * zoom), scale);
            canvas.DrawLine(visibleLeft, posY, visibleRight, posY, _gridPaint);
        }
    }

    /// <summary>
    /// Renders the tile grid overlay with viewport clip culling to guarantee 60+ FPS performance on canvases of any size.
    /// </summary>
    public void RenderTileGrid(SKCanvas canvas, SKRect destRect, int canvasW, int canvasH, float zoom, int tileSize)
    {
        RenderTileGrid(canvas, destRect, canvasW, canvasH, zoom, tileSize, GetRenderScale(canvas));
    }

    private void RenderTileGrid(SKCanvas canvas, SKRect destRect, int canvasW, int canvasH, float zoom, int tileSize, float scale)
    {
        if (tileSize <= 0 || _tileGridPaint == null) return;

        float tileSpan = tileSize * zoom;
        if (tileSpan < 1f) return;

        float left = destRect.Left;
        float top = destRect.Top;
        float right = destRect.Right;
        float bottom = destRect.Bottom;

        // Viewport clipping via canvas.LocalClipBounds to guarantee 60+ FPS on any canvas size
        var clip = canvas.LocalClipBounds;
        float visibleLeft = Math.Max(left, clip.Left);
        float visibleRight = Math.Min(right, clip.Right);
        float visibleTop = Math.Max(top, clip.Top);
        float visibleBottom = Math.Min(bottom, clip.Bottom);

        if (visibleLeft >= visibleRight || visibleTop >= visibleBottom)
        {
            return;
        }

        if (CanvasViewModel?.TileGridSettings != null)
        {
            _tileGridPaint.Color = CanvasViewModel.TileGridSettings.GridColor;
        }

        int startTileX = Math.Max(0, (int)Math.Floor((visibleLeft - left) / tileSpan));
        int endTileX = (int)Math.Ceiling((visibleRight - left) / tileSpan);

        // Vertical tile boundary lines
        for (int t = startTileX; t <= endTileX; t++)
        {
            int px = t * tileSize;
            if (px > canvasW) break;

            float posX = SnapStrokeCenter(left + (px * zoom), scale);
            canvas.DrawLine(posX, visibleTop, posX, visibleBottom, _tileGridPaint);
        }

        int startTileY = Math.Max(0, (int)Math.Floor((visibleTop - top) / tileSpan));
        int endTileY = (int)Math.Ceiling((visibleBottom - top) / tileSpan);

        // Horizontal tile boundary lines
        for (int t = startTileY; t <= endTileY; t++)
        {
            int py = t * tileSize;
            if (py > canvasH) break;

            float posY = SnapStrokeCenter(top + (py * zoom), scale);
            canvas.DrawLine(visibleLeft, posY, visibleRight, posY, _tileGridPaint);
        }
    }

    private void RenderSymmetryAxes(SKCanvas canvas, SKRect destRect, int canvasW, int canvasH, float zoom, CanvasViewModel vm, float scale)
    {
        if (_symmetryPaint == null) return;

        if (vm.ShowSymmetryX)
        {
            float logicalX = (canvasW & 1) == 0 ? vm.SymmetryAxisX : vm.SymmetryAxisX + 0.5f;
            float axisX = SnapStrokeCenter(destRect.Left + (logicalX * zoom), scale);
            canvas.DrawLine(axisX, destRect.Top, axisX, destRect.Bottom, _symmetryPaint);
        }

        if (vm.ShowSymmetryY)
        {
            float logicalY = (canvasH & 1) == 0 ? vm.SymmetryAxisY : vm.SymmetryAxisY + 0.5f;
            float axisY = SnapStrokeCenter(destRect.Top + (logicalY * zoom), scale);
            canvas.DrawLine(destRect.Left, axisY, destRect.Right, axisY, _symmetryPaint);
        }
    }

    private void RenderSelectionMarquee(SKCanvas canvas, SKRect destRect, float zoom, SelectionModel selection, float scale)
    {
        if (_selectionPaint == null) return;

        var b = selection.Bounds;
        if (b.Width <= 0 || b.Height <= 0) return;

        int ox = selection.IsFloating ? selection.OffsetX : 0;
        int oy = selection.IsFloating ? selection.OffsetY : 0;

        if (selection.Mask == null || selection.Mask.Length != b.Width * b.Height)
        {
            float selLeft = SnapStrokeCenter(destRect.Left + ((b.Left + ox) * zoom), scale);
            float selTop = SnapStrokeCenter(destRect.Top + ((b.Top + oy) * zoom), scale);
            float selRight = SnapStrokeCenter(destRect.Left + ((b.Right + ox) * zoom), scale);
            float selBottom = SnapStrokeCenter(destRect.Top + ((b.Bottom + oy) * zoom), scale);

            canvas.DrawRect(new SKRect(selLeft, selTop, selRight, selBottom), _selectionPaint);
            return;
        }

        _selectionMarqueePath ??= new SKPath();
        _selectionMarqueePath.Rewind();

        int w = b.Width;
        int h = b.Height;
        var mask = selection.Mask;
        float originX = destRect.Left + ((b.Left + ox) * zoom);
        float originY = destRect.Top + ((b.Top + oy) * zoom);

        // Merge horizontal boundary edges per row
        for (int y = 0; y < h; y++)
        {
            int rowOffset = y * w;
            float pyTop = SnapStrokeCenter(originY + (y * zoom), scale);
            float pyBottom = SnapStrokeCenter(originY + ((y + 1) * zoom), scale);

            int x = 0;
            while (x < w)
            {
                if (mask[rowOffset + x] && (y == 0 || !mask[(y - 1) * w + x]))
                {
                    int startX = x;
                    while (x < w && mask[rowOffset + x] && (y == 0 || !mask[(y - 1) * w + x]))
                    {
                        x++;
                    }
                    _selectionMarqueePath.MoveTo(SnapStrokeCenter(originX + (startX * zoom), scale), pyTop);
                    _selectionMarqueePath.LineTo(SnapStrokeCenter(originX + (x * zoom), scale), pyTop);
                }
                else
                {
                    x++;
                }
            }

            x = 0;
            while (x < w)
            {
                if (mask[rowOffset + x] && (y == h - 1 || !mask[(y + 1) * w + x]))
                {
                    int startX = x;
                    while (x < w && mask[rowOffset + x] && (y == h - 1 || !mask[(y + 1) * w + x]))
                    {
                        x++;
                    }
                    _selectionMarqueePath.MoveTo(SnapStrokeCenter(originX + (startX * zoom), scale), pyBottom);
                    _selectionMarqueePath.LineTo(SnapStrokeCenter(originX + (x * zoom), scale), pyBottom);
                }
                else
                {
                    x++;
                }
            }
        }

        // Merge vertical boundary edges per column
        for (int x = 0; x < w; x++)
        {
            float pxLeft = SnapStrokeCenter(originX + (x * zoom), scale);
            float pxRight = SnapStrokeCenter(originX + ((x + 1) * zoom), scale);

            int y = 0;
            while (y < h)
            {
                if (mask[y * w + x] && (x == 0 || !mask[y * w + (x - 1)]))
                {
                    int startY = y;
                    while (y < h && mask[y * w + x] && (x == 0 || !mask[y * w + (x - 1)]))
                    {
                        y++;
                    }
                    _selectionMarqueePath.MoveTo(pxLeft, SnapStrokeCenter(originY + (startY * zoom), scale));
                    _selectionMarqueePath.LineTo(pxLeft, SnapStrokeCenter(originY + (y * zoom), scale));
                }
                else
                {
                    y++;
                }
            }

            y = 0;
            while (y < h)
            {
                if (mask[y * w + x] && (x == w - 1 || !mask[y * w + (x + 1)]))
                {
                    int startY = y;
                    while (y < h && mask[y * w + x] && (x == w - 1 || !mask[y * w + (x + 1)]))
                    {
                        y++;
                    }
                    _selectionMarqueePath.MoveTo(pxRight, SnapStrokeCenter(originY + (startY * zoom), scale));
                    _selectionMarqueePath.LineTo(pxRight, SnapStrokeCenter(originY + (y * zoom), scale));
                }
                else
                {
                    y++;
                }
            }
        }

        canvas.DrawPath(_selectionMarqueePath, _selectionPaint);
    }

    private void RenderCursorHover(SKCanvas canvas, SKRect destRect, float zoom, float scale)
    {
        if (_cursorHoverPaint == null) return;

        int brushSize = ToolViewModel?.BrushSize ?? 1;
        int half = brushSize / 2;
        int startX = _currentHoverPixelX - half;
        int startY = _currentHoverPixelY - half;

        float hoverLeft = destRect.Left + (startX * zoom);
        float hoverTop = destRect.Top + (startY * zoom);
        float hoverW = brushSize * zoom;
        float hoverH = brushSize * zoom;

        var rawRect = new SKRect(hoverLeft, hoverTop, hoverLeft + hoverW, hoverTop + hoverH);
        canvas.DrawRect(SnapRectStrokeToDevicePixel(rawRect, scale), _cursorHoverPaint);
    }

    private void RenderToolPreview(SKCanvas canvas, SKRect destRect, int canvasW, int canvasH, float zoom)
    {
        if (ToolViewModel == null || _toolContext == null || _previewFillPaint == null) return;

        ITool? activeTool = _activeGestureTool;
        if (activeTool == null)
        {
            ToolViewModel.Tools.TryGetValue(ToolViewModel.ActiveTool, out activeTool);
        }

        if (activeTool == null) return;

        var previewPixels = activeTool.GetPreviewPixels(_toolContext);
        if (previewPixels.Count == 0 &&
            CanvasViewModel?.Selection.IsFloating == true &&
            ToolViewModel.ActiveTool != CanvasToolType.Selection &&
            ToolViewModel.ActiveTool != CanvasToolType.Transform &&
            ToolViewModel.Tools.TryGetValue(CanvasToolType.Selection, out var selectionTool))
        {
            previewPixels = selectionTool.GetPreviewPixels(_toolContext);
        }

        int count = previewPixels.Count;
        if (count == 0) return;

        if (count <= 1024)
        {
            for (int i = 0; i < count; i++)
            {
                var (px, py, color) = previewPixels[i];
                if (color.A == 0) continue;

                _previewFillPaint.Color = new SKColor(color.R, color.G, color.B, color.A);
                float left = destRect.Left + (px * zoom);
                float top = destRect.Top + (py * zoom);
                canvas.DrawRect(new SKRect(left, top, left + zoom, top + zoom), _previewFillPaint);
            }
            return;
        }

        // Batch large previews (e.g., full-canvas GradientTool) into a reusable SKBitmap
        int total = canvasW * canvasH;
        if (total <= 0) return;

        if (_toolPreviewBitmap == null || _toolPreviewBitmap.Width != canvasW || _toolPreviewBitmap.Height != canvasH)
        {
            _toolPreviewBitmap?.Dispose();
            _toolPreviewBitmap = new SKBitmap(canvasW, canvasH, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            _toolPreviewPixels = new PixelColor[total];
        }
        else if (_toolPreviewPixels == null || _toolPreviewPixels.Length != total)
        {
            _toolPreviewPixels = new PixelColor[total];
        }

        Array.Clear(_toolPreviewPixels, 0, total);
        for (int i = 0; i < count; i++)
        {
            var (px, py, color) = previewPixels[i];
            if ((uint)px < (uint)canvasW && (uint)py < (uint)canvasH)
            {
                _toolPreviewPixels[py * canvasW + px] = color;
            }
        }

        long byteCount = (long)total * 4;
        unsafe
        {
            fixed (PixelColor* src = _toolPreviewPixels)
            {
                Buffer.MemoryCopy(src, (void*)_toolPreviewBitmap.GetPixels(), byteCount, byteCount);
            }
        }
        _toolPreviewBitmap.NotifyPixelsChanged();
        canvas.DrawBitmap(_toolPreviewBitmap, destRect, _bitmapPaint);
    }

    #region Input Event Handling & Tool Routing

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (CanvasViewModel == null) return;

        var pos = e.GetPosition(this);
        float oldZoom = CanvasViewModel.Zoom;
        float factor = e.Delta.Y > 0 ? 1.25f : (1f / 1.25f);
        float newZoom = Math.Clamp(oldZoom * factor, CanvasViewModel.MinZoom, CanvasViewModel.MaxZoom);

        if (Math.Abs(newZoom - oldZoom) > 0.001f)
        {
            // Zoom focused on cursor point
            float mouseX = (float)pos.X;
            float mouseY = (float)pos.Y;

            float canvasX = (mouseX - _panX) / oldZoom;
            float canvasY = (mouseY - _panY) / oldZoom;

            float scale = GetRenderScale();
            _panX = SnapToDevicePixel(mouseX - (canvasX * newZoom), scale);
            _panY = SnapToDevicePixel(mouseY - (canvasY * newZoom), scale);

            CanvasViewModel.Zoom = newZoom;
            InvalidateVisual();
        }

        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();

        // Concurrency / Playback guard: if playback is running on the main canvas,
        // any pointer press immediately stops playback and selects the clicked frame.
        if (IsPlaying || (CanvasViewModel != null && CanvasViewModel.IsPlaying))
        {
            IsPlaying = false;
            if (CanvasViewModel != null)
            {
                CanvasViewModel.StopPlayback();
                if (CanvasViewModel.Canvas != null)
                {
                    CanvasViewModel.Canvas.SwitchToFrame(CanvasViewModel.Canvas.CurrentFrameIndex);
                }
            }
            e.Handled = true;
            return;
        }

        var point = e.GetCurrentPoint(this);
        _lastPanPointerPos = point.Position;

        // Middle button or Space+LeftDrag = Pan
        if (point.Properties.IsMiddleButtonPressed || (_isSpacePressed && point.Properties.IsLeftButtonPressed))
        {
            if (_isDrawing)
            {
                CancelActiveTool();
            }

            _isPanning = true;
            SetCursorSafe(PanHandCursor);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        bool isLeft = point.Properties.IsLeftButtonPressed;
        bool isRight = point.Properties.IsRightButtonPressed;
        if (!isLeft && !isRight)
        {
            return;
        }

        // Mid-gesture cancel: pressing the opposite mouse button during an active drag cancels the gesture cleanly
        if (_isDrawing)
        {
            CancelActiveTool();
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }

        if (CanvasViewModel == null || ToolViewModel == null)
        {
            return;
        }

        if (!ToolViewModel.Tools.TryGetValue(ToolViewModel.ActiveTool, out var activeTool))
        {
            return;
        }

        if (ToolViewModel.ActiveTool == CanvasToolType.Transform)
        {
            if (!isLeft)
            {
                return;
            }

            var ctx = SyncToolContext();
            if (ctx == null) return;

            var (tx, ty) = ScreenToTransformCoord(point.Position);
            _isDrawing = true;
            _strokeIsPrimary = true;
            _activeGestureTool = activeTool;
            e.Pointer.Capture(this);
            activeTool.OnPointerDown(ctx, tx, ty);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        var (px, py, isInside) = ScreenToCanvasPixel(point.Position);
        if (!isInside)
        {
            return;
        }

        bool swapColors = !isLeft && activeTool is not (ShadeBrushTool or SprayBrushTool or EyedropperTool);
        var toolCtx = SyncToolContext(useSecondaryAsPrimary: swapColors);
        if (toolCtx == null)
        {
            return;
        }

        _isDrawing = true;
        _strokeIsPrimary = isLeft;
        _activeGestureTool = activeTool;
        e.Pointer.Capture(this);

        if (activeTool is ShadeBrushTool shadeBrush)
        {
            shadeBrush.OnPointerDown(toolCtx, px, py, isLeft);
        }
        else if (activeTool is SprayBrushTool sprayBrush)
        {
            sprayBrush.OnPointerDown(toolCtx, px, py, isLeft);
        }
        else
        {
            activeTool.OnPointerDown(toolCtx, px, py);
        }

        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);

        if (_isPanning)
        {
            float dx = (float)(pos.X - _lastPanPointerPos.X);
            float dy = (float)(pos.Y - _lastPanPointerPos.Y);
            _panX += dx;
            _panY += dy;
            _lastPanPointerPos = pos;
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (ToolViewModel?.ActiveTool == CanvasToolType.Transform && CanvasViewModel != null)
        {
            var transformCtx = SyncToolContext();
            if (transformCtx != null)
            {
                var (tx, ty) = ScreenToTransformCoord(pos);
                var prevHandle = ToolViewModel.TransformTool.HoveredHandle;
                ToolViewModel.TransformTool.OnPointerMove(transformCtx, tx, ty);
                UpdateTransformCursor(ToolViewModel.TransformTool.HoveredHandle);

                if (_isDrawing)
                {
                    InvalidateVisual();
                    e.Handled = true;
                    return;
                }

                if (ToolViewModel.TransformTool.HoveredHandle != prevHandle)
                {
                    InvalidateVisual();
                }
            }
        }

        var (px, py, isInside) = ScreenToCanvasPixel(pos);
        bool hoverChanged = px != _currentHoverPixelX || py != _currentHoverPixelY || isInside != _isHovering;
        _currentHoverPixelX = px;
        _currentHoverPixelY = py;
        _isHovering = isInside;

        PixelColor hoveredColor = (isInside && CanvasViewModel?.Canvas.ActiveLayer != null)
            ? CanvasViewModel.Canvas.ActiveLayer.GetPixel(px, py)
            : PixelColor.Transparent;

        CanvasViewModel?.UpdateCursor(px, py, isInside, hoveredColor);

        if (_isDrawing && _activeGestureTool != null && ToolViewModel != null)
        {
            bool swapColors = !_strokeIsPrimary && _activeGestureTool is not (ShadeBrushTool or SprayBrushTool or EyedropperTool);
            var ctx = SyncToolContext(useSecondaryAsPrimary: swapColors);
            if (ctx != null)
            {
                _activeGestureTool.OnPointerMove(ctx, px, py);
                if (hoverChanged)
                {
                    InvalidateVisual();
                }
            }
            e.Handled = true;
        }
        else if (hoverChanged)
        {
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (_isPanning)
        {
            _isPanning = false;
            float scale = GetRenderScale();
            _panX = SnapToDevicePixel(_panX, scale);
            _panY = SnapToDevicePixel(_panY, scale);
            SetCursorSafe(_isSpacePressed ? PanHandCursor : Cursor.Default);
            e.Pointer.Capture(null);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (_isDrawing && _activeGestureTool != null)
        {
            var tool = _activeGestureTool;
            bool swapColors = !_strokeIsPrimary && tool is not (ShadeBrushTool or SprayBrushTool or EyedropperTool);
            _isDrawing = false;
            _activeGestureTool = null;
            e.Pointer.Capture(null);

            var ctx = SyncToolContext(useSecondaryAsPrimary: swapColors);
            if (ctx != null)
            {
                if (tool is TransformTool)
                {
                    var (tx, ty) = ScreenToTransformCoord(e.GetPosition(this));
                    tool.OnPointerUp(ctx, tx, ty);
                }
                else
                {
                    var (px, py, _) = ScreenToCanvasPixel(e.GetPosition(this));
                    tool.OnPointerUp(ctx, px, py);
                }

                if (swapColors)
                {
                    SyncToolContext(useSecondaryAsPrimary: false);
                }
            }

            MarkCompositeDirty();
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);

        if (_isPanning)
        {
            _isPanning = false;
            SetCursorSafe(_isSpacePressed ? PanHandCursor : Cursor.Default);
        }

        if (_isDrawing)
        {
            CancelActiveTool();
        }

        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is Key.LeftShift or Key.RightShift)
        {
            if (ToolViewModel?.TransformTool != null) ToolViewModel.TransformTool.IsShiftDown = true;
        }
        else if (e.Key is Key.LeftCtrl or Key.RightCtrl)
        {
            if (ToolViewModel?.TransformTool != null) ToolViewModel.TransformTool.IsCtrlDown = true;
        }

        if (_isDrawing && (e.Key == Key.Escape || e.PhysicalKey == PhysicalKey.Escape))
        {
            CancelActiveTool();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Space || e.PhysicalKey == PhysicalKey.Space)
        {
            _isSpacePressed = true;
            if (!_isDrawing)
            {
                SetCursorSafe(PanHandCursor);
            }
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key is Key.LeftShift or Key.RightShift)
        {
            if (ToolViewModel?.TransformTool != null) ToolViewModel.TransformTool.IsShiftDown = false;
        }
        else if (e.Key is Key.LeftCtrl or Key.RightCtrl)
        {
            if (ToolViewModel?.TransformTool != null) ToolViewModel.TransformTool.IsCtrlDown = false;
        }

        if (e.Key == Key.Space || e.PhysicalKey == PhysicalKey.Space)
        {
            _isSpacePressed = false;
            if (!_isPanning)
            {
                SetCursorSafe(Cursor.Default);
            }
        }
    }

    #endregion

    #region Tool Context Synchronization & Helpers

    private ToolContext? SyncToolContext(bool useSecondaryAsPrimary = false)
    {
        var canvas = CanvasViewModel?.Canvas;
        if (canvas == null || ToolViewModel == null)
        {
            return null;
        }

        var activeLayer = canvas.ActiveLayer ?? (canvas.Layers.Count > 0 ? canvas.Layers[0] : null);
        if (activeLayer == null)
        {
            return null;
        }

        if (_toolContext == null)
        {
            _toolContext = new ToolContext(
                canvas,
                activeLayer,
                HistoryViewModel?.Service,
                PaletteViewModel?.PrimaryColor,
                PaletteViewModel?.SecondaryColor,
                CanvasViewModel!.ShowSymmetryX,
                CanvasViewModel.ShowSymmetryY,
                CanvasViewModel.SymmetryAxisX,
                CanvasViewModel.SymmetryAxisY,
                CanvasViewModel.Selection,
                ToolViewModel.IsPixelPerfect,
                ToolViewModel.SprayRadius,
                ToolViewModel.SprayDensity,
                ToolViewModel.ActiveColorRamp);
            _toolContext.PrimaryColorChanged += OnToolContextPrimaryColorChanged;
        }

        _isSyncingToolContext = true;
        try
        {
            _toolContext.Canvas = canvas;
            _toolContext.ActiveLayer = activeLayer;
            if (HistoryViewModel != null)
            {
                _toolContext.History = HistoryViewModel.Service;
            }
            _toolContext.Selection = CanvasViewModel!.Selection;
            _toolContext.SymmetryX = CanvasViewModel.ShowSymmetryX;
            _toolContext.SymmetryY = CanvasViewModel.ShowSymmetryY;
            _toolContext.SymmetryAxisX = CanvasViewModel.SymmetryAxisX;
            _toolContext.SymmetryAxisY = CanvasViewModel.SymmetryAxisY;
            _toolContext.ActiveDitherPattern = ToolViewModel.SelectedDitherPattern;
            _toolContext.FillTolerance = (int)(ToolViewModel.FillTolerance * 2.55f);
            _toolContext.FillContiguous = ToolViewModel.FillContiguous;
            _toolContext.IsPixelPerfect = ToolViewModel.IsPixelPerfect;
            _toolContext.SprayRadius = ToolViewModel.SprayRadius;
            _toolContext.SprayDensity = ToolViewModel.SprayDensity;
            _toolContext.ActiveColorRamp = ToolViewModel.ActiveColorRamp;

            var primary = PaletteViewModel?.PrimaryColor ?? PixelColor.Black;
            var secondary = PaletteViewModel?.SecondaryColor ?? PixelColor.White;
            if (useSecondaryAsPrimary)
            {
                _toolContext.PrimaryColor = secondary;
                _toolContext.SecondaryColor = primary;
            }
            else
            {
                _toolContext.PrimaryColor = primary;
                _toolContext.SecondaryColor = secondary;
            }
        }
        finally
        {
            _isSyncingToolContext = false;
        }

        if (ToolViewModel.Tools.TryGetValue(CanvasToolType.Rectangle, out var rectObj) && rectObj is RectangleTool rectTool)
        {
            rectTool.IsFilled = ToolViewModel.IsShapeFilled;
        }
        if (ToolViewModel.Tools.TryGetValue(CanvasToolType.Ellipse, out var ellipseObj) && ellipseObj is EllipseTool ellipseTool)
        {
            ellipseTool.IsFilled = ToolViewModel.IsShapeFilled;
        }
        ToolViewModel.GradientTool.Type = ToolViewModel.GradientType;
        ToolViewModel.GradientTool.Stops = ToolViewModel.SelectedGradientPreset?.Stops ?? Array.Empty<PixelForge.Core.Tools.GradientStop>();
        ToolViewModel.PatternBrushTool.Pattern = ToolViewModel.SelectedPatternPreset;
        ToolViewModel.PatternBrushTool.BrushSize = ToolViewModel.BrushSize;
        ToolViewModel.PatternBrushTool.PixelPerfect = ToolViewModel.IsPixelPerfect;
        ToolViewModel.PatternBrushTool.StabilizerStrength = ToolViewModel.StabilizerStrength;
        ToolViewModel.MagicWandTool.Tolerance = _toolContext.FillTolerance;
        ToolViewModel.MagicWandTool.Contiguous = _toolContext.FillContiguous;
        ToolViewModel.SprayBrushTool.Radius = ToolViewModel.SprayRadius;
        ToolViewModel.SprayBrushTool.Density = ToolViewModel.SprayDensity;

        if (!ReferenceEquals(ToolViewModel.ToolContext, _toolContext))
        {
            ToolViewModel.ToolContext = _toolContext;
        }

        return _toolContext;
    }

    private void OnToolContextPrimaryColorChanged(PixelColor picked)
    {
        if (_isSyncingToolContext)
        {
            return;
        }

        if (PaletteViewModel != null)
        {
            PaletteViewModel.PrimaryColor = picked;
        }

        if (DataContext is MainViewModel mainVm)
        {
            mainVm.StatusMessage = mainVm.Loc.Format("Msg_EyedropperPicked", picked.ToHex(picked.A < 255));
        }
    }

    private void CancelActiveTool()
    {
        var tool = _activeGestureTool;
        bool swapColors = !_strokeIsPrimary && tool is not (ShadeBrushTool or SprayBrushTool or EyedropperTool);
        _isDrawing = false;
        _activeGestureTool = null;

        if (tool != null)
        {
            var ctx = SyncToolContext(useSecondaryAsPrimary: swapColors);
            if (ctx != null)
            {
                tool.OnCanceled(ctx);
            }

            if (swapColors)
            {
                SyncToolContext(useSecondaryAsPrimary: false);
            }
        }

        MarkCompositeDirty();
    }

    private float GetRenderScale(SKCanvas? canvas = null)
    {
        if (VisualRoot is { RenderScaling: > 0 } root)
        {
            return (float)root.RenderScaling;
        }

        if (canvas != null)
        {
            float sx = canvas.TotalMatrix.ScaleX;
            if (sx > 0.01f && !float.IsNaN(sx) && !float.IsInfinity(sx))
            {
                return sx;
            }
        }

        return 1.0f;
    }

    private void GetSnappedViewportOrigin(float scale, out float panX, out float panY)
    {
        panX = SnapToDevicePixel(_panX, scale);
        panY = SnapToDevicePixel(_panY, scale);
    }

    internal static float SnapToDevicePixel(float dip, float scale)
    {
        if (scale <= 0.01f) return dip;
        return MathF.Round(dip * scale) / scale;
    }

    internal static float SnapStrokeCenter(float dip, float scale)
    {
        if (scale <= 0.01f) return dip;
        return (MathF.Round(dip * scale) + 0.5f) / scale;
    }

    private static SKRect SnapRectStrokeToDevicePixel(SKRect rect, float scale)
    {
        if (scale <= 0.01f) return rect;

        float widthPx = (rect.Right - rect.Left) * scale;
        float heightPx = (rect.Bottom - rect.Top) * scale;
        float halfPx = 0.5f / scale;

        float left = widthPx >= 2f ? SnapToDevicePixel(rect.Left, scale) + halfPx : SnapStrokeCenter(rect.Left, scale);
        float top = heightPx >= 2f ? SnapToDevicePixel(rect.Top, scale) + halfPx : SnapStrokeCenter(rect.Top, scale);
        float right = widthPx >= 2f ? SnapToDevicePixel(rect.Right, scale) - halfPx : SnapStrokeCenter(rect.Right, scale);
        float bottom = heightPx >= 2f ? SnapToDevicePixel(rect.Bottom, scale) - halfPx : SnapStrokeCenter(rect.Bottom, scale);

        return new SKRect(left, top, right, bottom);
    }

    private (int X, int Y) ScreenToTransformCoord(Point screenPos)
    {
        if (CanvasViewModel == null) return (0, 0);

        float scale = GetRenderScale();
        GetSnappedViewportOrigin(scale, out float panX, out float panY);
        float canvasX = (float)((screenPos.X - panX) / CanvasViewModel.Zoom);
        float canvasY = (float)((screenPos.Y - panY) / CanvasViewModel.Zoom);
        return ((int)MathF.Round(canvasX), (int)MathF.Round(canvasY));
    }

    private (int X, int Y, bool IsInside) ScreenToCanvasPixel(Point screenPos)
    {
        if (CanvasViewModel == null) return (-1, -1, false);

        float scale = GetRenderScale();
        GetSnappedViewportOrigin(scale, out float panX, out float panY);
        float zoom = CanvasViewModel.Zoom;
        int rawX = (int)Math.Floor((screenPos.X - panX) / zoom);
        int rawY = (int)Math.Floor((screenPos.Y - panY) / zoom);

        int cw = CanvasViewModel.CanvasWidth;
        int ch = CanvasViewModel.CanvasHeight;

        if (IsTiledMode)
        {
            bool isInside = rawX >= -cw && rawX < 2 * cw && rawY >= -ch && rawY < 2 * ch;
            int wrappedX = (rawX % cw + cw) % cw;
            int wrappedY = (rawY % ch + ch) % ch;
            return (wrappedX, wrappedY, isInside);
        }
        else
        {
            bool isInside = rawX >= 0 && rawX < cw && rawY >= 0 && rawY < ch;
            return (rawX, rawY, isInside);
        }
    }

    #endregion
}
