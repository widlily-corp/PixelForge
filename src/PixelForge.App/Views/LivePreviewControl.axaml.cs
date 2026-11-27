using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using PixelForge.App.Services;
using PixelForge.App.ViewModels;
using PixelForge.Core.Models;

namespace PixelForge.App.Views;

public partial class LivePreviewControl : UserControl
{
    private WriteableBitmap? _previewBitmap;
    private PixelColor[]? _compositeBuffer;
    private int _scale = 1;
    private PixelCanvas? _currentCanvas;
    private CanvasViewModel? _observedCanvasVm;
    private MainViewModel? _observedMainVm;
    private readonly DispatcherTimer _refreshTimer;
    private bool _needsRefresh;

    public static readonly StyledProperty<PixelCanvas?> CanvasSourceProperty =
        AvaloniaProperty.Register<LivePreviewControl, PixelCanvas?>(nameof(CanvasSource));

    public PixelCanvas? CanvasSource
    {
        get => GetValue(CanvasSourceProperty);
        set => SetValue(CanvasSourceProperty, value);
    }

    public LivePreviewControl()
    {
        InitializeComponent();

        Scale1xButton.Click += OnScale1Click;
        Scale2xButton.Click += OnScale2Click;
        Scale4xButton.Click += OnScale4Click;

        _refreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(33) // ~30 fps live preview refresh
        };
        _refreshTimer.Tick += OnRefreshTimerTick;
    }

    private void OnScale1Click(object? sender, RoutedEventArgs e) => SetScale(1);
    private void OnScale2Click(object? sender, RoutedEventArgs e) => SetScale(2);
    private void OnScale4Click(object? sender, RoutedEventArgs e) => SetScale(4);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ActualThemeVariantChanged += OnActualThemeVariantChanged;

        HookTypedDataContext();
        AttachCanvas(CanvasSource ?? ResolveCanvasFromDataContext());
        UpdateCheckerboardPattern();
        ApplyScaleButtonStyles();

        if (_currentCanvas != null)
        {
            ReinitializeBitmap(_currentCanvas.Width, _currentCanvas.Height);
            _needsRefresh = true;
            RenderPreview();
        }

        _refreshTimer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _refreshTimer.Stop();
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        UnhookTypedDataContext();
        DetachCanvas();
        PreviewRenderHelper.DisposeBitmap(ref _previewBitmap, PreviewImage);
        _compositeBuffer = null;
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        UpdateCheckerboardPattern();
        ApplyScaleButtonStyles();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == CanvasSourceProperty)
        {
            AttachCanvas(change.GetNewValue<PixelCanvas?>() ?? ResolveCanvasFromDataContext());
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        HookTypedDataContext();

        if (CanvasSource == null)
        {
            AttachCanvas(ResolveCanvasFromDataContext());
        }
    }

    private void HookTypedDataContext()
    {
        UnhookTypedDataContext();

        switch (DataContext)
        {
            case CanvasViewModel cvm:
                _observedCanvasVm = cvm;
                _observedCanvasVm.PropertyChanged += OnCanvasVmPropertyChanged;
                break;
            case MainViewModel mvm:
                _observedMainVm = mvm;
                _observedMainVm.PropertyChanged += OnMainVmPropertyChanged;
                if (mvm.CanvasViewModel != null)
                {
                    _observedCanvasVm = mvm.CanvasViewModel;
                    _observedCanvasVm.PropertyChanged += OnCanvasVmPropertyChanged;
                }
                break;
        }
    }

    private void UnhookTypedDataContext()
    {
        if (_observedCanvasVm != null)
        {
            _observedCanvasVm.PropertyChanged -= OnCanvasVmPropertyChanged;
            _observedCanvasVm = null;
        }

        if (_observedMainVm != null)
        {
            _observedMainVm.PropertyChanged -= OnMainVmPropertyChanged;
            _observedMainVm = null;
        }
    }

    private void OnMainVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.CanvasViewModel) && _observedMainVm != null)
        {
            if (_observedCanvasVm != null)
            {
                _observedCanvasVm.PropertyChanged -= OnCanvasVmPropertyChanged;
            }

            _observedCanvasVm = _observedMainVm.CanvasViewModel;
            if (_observedCanvasVm != null)
            {
                _observedCanvasVm.PropertyChanged += OnCanvasVmPropertyChanged;
            }

            if (CanvasSource == null)
            {
                AttachCanvas(ResolveCanvasFromDataContext());
            }
        }
    }

    private void OnCanvasVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CanvasViewModel.Canvas) && CanvasSource == null)
        {
            AttachCanvas(_observedCanvasVm?.Canvas);
        }
    }

    private PixelCanvas? ResolveCanvasFromDataContext()
    {
        return DataContext switch
        {
            PixelCanvas canvas => canvas,
            CanvasViewModel cvm => cvm.Canvas,
            MainViewModel mvm => mvm.CanvasViewModel?.Canvas,
            TimelineViewModel tvm => tvm.Canvas,
            _ => null
        };
    }

    public void AttachCanvas(PixelCanvas? canvas)
    {
        if (_currentCanvas == canvas)
        {
            return;
        }

        DetachCanvas();
        _currentCanvas = canvas;

        if (_currentCanvas != null)
        {
            _currentCanvas.PropertyChanged += OnCanvasPropertyChanged;
            _currentCanvas.PixelsChanged += RequestRefresh;
            ReinitializeBitmap(_currentCanvas.Width, _currentCanvas.Height);
            RequestRefresh();
        }
        else
        {
            PreviewRenderHelper.DisposeBitmap(ref _previewBitmap, PreviewImage);
            _compositeBuffer = null;
        }
    }

    private void DetachCanvas()
    {
        if (_currentCanvas != null)
        {
            _currentCanvas.PropertyChanged -= OnCanvasPropertyChanged;
            _currentCanvas.PixelsChanged -= RequestRefresh;
            _currentCanvas = null;
        }
    }

    private void OnCanvasPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        RequestRefresh();
    }

    public void RequestRefresh()
    {
        _needsRefresh = true;
    }

    private void OnRefreshTimerTick(object? sender, EventArgs e)
    {
        if (_currentCanvas == null)
        {
            var resolved = CanvasSource ?? ResolveCanvasFromDataContext();
            if (resolved != null)
            {
                AttachCanvas(resolved);
            }
        }

        if (_needsRefresh && _currentCanvas != null)
        {
            _needsRefresh = false;
            RenderPreview();
        }
    }

    private void ReinitializeBitmap(int width, int height)
    {
        DimensionBadge.Text = $"{width} × {height}";

        if (PreviewRenderHelper.EnsureBitmap(ref _previewBitmap, width, height, PreviewImage))
        {
            int needed = width * height;
            if (_compositeBuffer == null || _compositeBuffer.Length != needed)
            {
                _compositeBuffer = new PixelColor[needed];
            }
        }

        UpdateCheckerboardPattern();
        UpdateDisplaySize();
    }

    private void SetScale(int scale)
    {
        _scale = scale;
        ApplyScaleButtonStyles();
        UpdateDisplaySize();
        UpdateCheckerboardPattern();
    }

    private void ApplyScaleButtonStyles()
    {
        var accent = PreviewRenderHelper.ResolveBrush(this, "AccentPrimaryBrush", Brushes.DodgerBlue);
        var panel = PreviewRenderHelper.ResolveBrush(this, "SurfacePanelBrush", new SolidColorBrush(Color.Parse("#202330")));
        var textOnAccent = PreviewRenderHelper.ResolveBrush(this, "TextOnAccentBrush", Brushes.Black);
        var textSec = PreviewRenderHelper.ResolveBrush(this, "TextSecondaryBrush", Brushes.LightGray);

        Scale1xButton.Background = _scale == 1 ? accent : panel;
        Scale1xButton.Foreground = _scale == 1 ? textOnAccent : textSec;

        Scale2xButton.Background = _scale == 2 ? accent : panel;
        Scale2xButton.Foreground = _scale == 2 ? textOnAccent : textSec;

        Scale4xButton.Background = _scale == 4 ? accent : panel;
        Scale4xButton.Foreground = _scale == 4 ? textOnAccent : textSec;
    }

    private void UpdateDisplaySize()
    {
        if (_currentCanvas == null)
        {
            return;
        }

        double displayWidth = _currentCanvas.Width * _scale;
        double displayHeight = _currentCanvas.Height * _scale;

        CheckerContainer.Width = displayWidth;
        CheckerContainer.Height = displayHeight;

        PreviewImage.Width = displayWidth;
        PreviewImage.Height = displayHeight;
    }

    private void UpdateCheckerboardPattern()
    {
        double cellSize = Math.Max(4.0, 6.0 * Math.Min(_scale, 2));
        CheckerBackground.Background = PreviewRenderHelper.CreateCheckerboardBrush(this, cellSize);
    }

    private void RenderPreview()
    {
        if (_currentCanvas == null)
        {
            return;
        }

        int width = _currentCanvas.Width;
        int height = _currentCanvas.Height;

        if (_previewBitmap == null || _previewBitmap.PixelSize.Width != width || _previewBitmap.PixelSize.Height != height)
        {
            ReinitializeBitmap(width, height);
        }

        PreviewRenderHelper.RenderComposite(_currentCanvas, null, ref _previewBitmap, ref _compositeBuffer, PreviewImage);
    }
}
