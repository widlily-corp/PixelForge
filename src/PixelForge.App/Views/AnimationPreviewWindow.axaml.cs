using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using PixelForge.App.Services;
using PixelForge.App.ViewModels;
using PixelForge.Core.Models;

namespace PixelForge.App.Views;

/// <summary>
/// Floating tool window providing concurrent real-time animated preview of the timeline.
/// Supports zooming from 1x to 8x with nearest-neighbor interpolation, playback speed controls, and frame stepping.
/// </summary>
public partial class AnimationPreviewWindow : Window
{
    private WriteableBitmap? _bitmap;
    private PixelColor[]? _compositeBuffer;
    private AnimationPreviewViewModel? _viewModel;

    public AnimationPreviewViewModel? ViewModel => DataContext as AnimationPreviewViewModel;

    public AnimationPreviewWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        UpdateCheckerboardBrush();
    }

    public AnimationPreviewWindow(AnimationPreviewViewModel viewModel) : this()
    {
        DataContext = viewModel;
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        UpdateCheckerboardBrush();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel != null)
        {
            _viewModel.RenderRequested -= OnRenderRequested;
        }

        _viewModel = DataContext as AnimationPreviewViewModel;

        if (_viewModel != null)
        {
            _viewModel.RenderRequested += OnRenderRequested;
            RenderPreview();
        }
        else
        {
            PreviewRenderHelper.DisposeBitmap(ref _bitmap, PreviewImage);
            _compositeBuffer = null;
        }
    }

    private void OnRenderRequested()
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            RenderPreview();
        }
        else
        {
            Dispatcher.UIThread.Post(RenderPreview);
        }
    }

    private void RenderPreview()
    {
        var vm = ViewModel;
        if (vm?.Canvas == null)
        {
            PreviewRenderHelper.DisposeBitmap(ref _bitmap, PreviewImage);
            _compositeBuffer = null;
            return;
        }

        var canvas = vm.Canvas;
        int width = canvas.Width;
        int height = canvas.Height;
        int frameIndex = vm.CurrentPreviewFrameIndex;

        if (frameIndex < 0 || frameIndex >= canvas.Frames.Count)
        {
            return;
        }

        int scale = vm.Scale;
        if (CheckerContainer.Width != width * scale || CheckerContainer.Height != height * scale)
        {
            UpdateDisplaySize(width, height, scale);
            UpdateCheckerboardBrush();
        }

        PreviewRenderHelper.RenderComposite(canvas, frameIndex, ref _bitmap, ref _compositeBuffer, PreviewImage);
    }

    private void UpdateCheckerboardBrush()
    {
        CheckerBackground.Background = PreviewRenderHelper.CreateCheckerboardBrush(this, cellSize: 8);
    }

    private void UpdateDisplaySize(int width, int height, int scale)
    {
        double displayWidth = width * scale;
        double displayHeight = height * scale;

        CheckerContainer.Width = displayWidth;
        CheckerContainer.Height = displayHeight;

        PreviewImage.Width = displayWidth;
        PreviewImage.Height = displayHeight;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (ViewModel == null)
        {
            return;
        }

        if (e.Key == Key.Space)
        {
            ViewModel.TogglePlay();
            e.Handled = true;
        }
        else if (e.Key is Key.OemComma or Key.Left)
        {
            ViewModel.StepBackward();
            e.Handled = true;
        }
        else if (e.Key is Key.OemPeriod or Key.Right)
        {
            ViewModel.StepForward();
            e.Handled = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);

        DataContextChanged -= OnDataContextChanged;
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;

        if (_viewModel != null)
        {
            _viewModel.RenderRequested -= OnRenderRequested;
            _viewModel.Dispose();
            _viewModel = null;
        }

        PreviewRenderHelper.DisposeBitmap(ref _bitmap, PreviewImage);
        _compositeBuffer = null;
    }
}
