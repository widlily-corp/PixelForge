using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PixelForge.App.Services;
using PixelForge.App.ViewModels;
using PixelForge.Core.Models;

namespace PixelForge.App.Views;

public partial class TimelineControl : UserControl
{
    public static IMultiValueConverter FrameLabelConverter { get; } = new FrameNumberLabelConverter();

    private TimelineViewModel? _boundVm;
    private PixelCanvas? _boundCanvas;
    private readonly Dictionary<Guid, WriteableBitmap> _thumbnailBitmaps = new();
    private PixelColor[]? _thumbnailBuffer;
    private bool _pendingThumbnailRefresh;
    private bool _isAttached;

    public TimelineControl()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        ActualThemeVariantChanged += OnActualThemeVariantChanged;

        if (FramesItemsControl != null)
        {
            FramesItemsControl.ContainerPrepared += OnFrameContainerPrepared;
            FramesItemsControl.ContainerClearing += OnFrameContainerClearing;
        }

        BindViewModel(DataContext as TimelineViewModel);
        UpdateCardHighlights();
        RefreshAllThumbnails();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _isAttached = false;
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;

        if (FramesItemsControl != null)
        {
            FramesItemsControl.ContainerPrepared -= OnFrameContainerPrepared;
            FramesItemsControl.ContainerClearing -= OnFrameContainerClearing;
        }

        UnbindViewModel();
        DisposeAllThumbnails();
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        RefreshAllThumbnails();
    }

    private void OnFrameCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Border border && border.Tag is AnimationFrame frame && DataContext is TimelineViewModel vm)
        {
            int index = vm.Frames.IndexOf(frame);
            if (index >= 0)
            {
                vm.SelectFrame(index);
                UpdateCardHighlights();
            }
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        UnbindViewModel();
        DisposeAllThumbnails();

        if (DataContext is TimelineViewModel vm)
        {
            BindViewModel(vm);
            UpdateCardHighlights();
            RefreshAllThumbnails();
        }
    }

    private void BindViewModel(TimelineViewModel? vm)
    {
        if (vm == null || _boundVm == vm)
        {
            return;
        }

        _boundVm = vm;
        _boundVm.PropertyChanged += OnViewModelPropertyChanged;
        _boundVm.PreviewWindowFactory ??= CreatePreviewWindow;
        BindCanvas(vm.Canvas);
    }

    private void UnbindViewModel()
    {
        BindCanvas(null);

        if (_boundVm != null)
        {
            _boundVm.PropertyChanged -= OnViewModelPropertyChanged;
            if (_boundVm.PreviewWindowFactory == CreatePreviewWindow)
            {
                _boundVm.PreviewWindowFactory = null;
            }
            _boundVm = null;
        }
    }

    private void BindCanvas(PixelCanvas? canvas)
    {
        if (_boundCanvas == canvas)
        {
            return;
        }

        if (_boundCanvas != null)
        {
            _boundCanvas.FrameChanged -= OnCanvasFrameChanged;
            _boundCanvas.PixelsChanged -= OnCanvasPixelsChanged;
            _boundCanvas.Frames.CollectionChanged -= OnFramesCollectionChanged;
        }

        _boundCanvas = canvas;

        if (_boundCanvas != null)
        {
            _boundCanvas.FrameChanged += OnCanvasFrameChanged;
            _boundCanvas.PixelsChanged += OnCanvasPixelsChanged;
            _boundCanvas.Frames.CollectionChanged += OnFramesCollectionChanged;
        }
    }

    private static Window? CreatePreviewWindow(CanvasViewModel? canvasVm)
    {
        if (canvasVm == null)
        {
            return null;
        }

        return new AnimationPreviewWindow(new AnimationPreviewViewModel(canvasVm));
    }

    private void OnCanvasFrameChanged(int _)
    {
        UpdateCardHighlights();
    }

    private void OnCanvasPixelsChanged()
    {
        if (!_isAttached || _pendingThumbnailRefresh || _boundVm == null)
        {
            return;
        }

        _pendingThumbnailRefresh = true;
        Dispatcher.UIThread.Post(FlushActiveThumbnailRefresh, DispatcherPriority.Background);
    }

    private void FlushActiveThumbnailRefresh()
    {
        _pendingThumbnailRefresh = false;
        if (!_isAttached || _boundVm == null)
        {
            return;
        }

        RefreshFrameThumbnailAt(_boundVm.CurrentFrameIndex);
    }

    private void OnFramesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
        {
            foreach (var item in e.OldItems)
            {
                if (item is AnimationFrame removed && _thumbnailBitmaps.Remove(removed.Id, out var oldBmp))
                {
                    oldBmp.Dispose();
                }
            }
        }

        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            DisposeAllThumbnails();
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!_isAttached) return;
            UpdateCardHighlights();
            RefreshAllThumbnails();
        }, DispatcherPriority.Loaded);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TimelineViewModel.IsCollapsed))
        {
            if (Parent is Grid grid && grid.RowDefinitions.Count > 3)
            {
                // Reset row height to Auto so collapsing/expanding recalculates natural height cleanly
                grid.RowDefinitions[3].Height = GridLength.Auto;
            }
        }
        else if (e.PropertyName == nameof(TimelineViewModel.Canvas) && _boundVm != null)
        {
            DisposeAllThumbnails();
            BindCanvas(_boundVm.Canvas);
            UpdateCardHighlights();
            RefreshAllThumbnails();
        }
        else if (e.PropertyName == nameof(TimelineViewModel.CurrentFrameIndex))
        {
            UpdateCardHighlights();
        }
    }

    private void OnFrameContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (e.Container is not Control container)
        {
            return;
        }

        UpdateContainerVisuals(container, e.Index);
    }

    private void OnFrameContainerClearing(object? sender, ContainerClearingEventArgs e)
    {
        if (e.Container is not Control container)
        {
            return;
        }

        var image = FindDescendant<Image>(container, "FrameThumbnailImage");
        if (image != null)
        {
            image.Source = null;
        }
    }

    private void RefreshAllThumbnails()
    {
        if (!_isAttached || FramesItemsControl == null || _boundVm == null)
        {
            return;
        }

        for (int i = 0; i < FramesItemsControl.ItemCount; i++)
        {
            if (FramesItemsControl.ContainerFromIndex(i) is Control container)
            {
                UpdateContainerVisuals(container, i);
            }
        }
    }

    private void RefreshFrameThumbnailAt(int index)
    {
        if (!_isAttached || FramesItemsControl == null || _boundVm == null || index < 0 || index >= FramesItemsControl.ItemCount)
        {
            return;
        }

        if (FramesItemsControl.ContainerFromIndex(index) is Control container)
        {
            UpdateContainerVisuals(container, index);
        }
    }

    private void UpdateContainerVisuals(Control container, int index)
    {
        if (_boundVm == null)
        {
            return;
        }

        var card = container as Border ?? (container as ContentPresenter)?.Child as Border;
        if (card != null)
        {
            card.Classes.Set("active", index == _boundVm.CurrentFrameIndex);
        }

        var thumbHost = FindDescendant<Border>(container, "ThumbnailHost");
        if (thumbHost != null)
        {
            thumbHost.Background = PreviewRenderHelper.CreateCheckerboardBrush(this, cellSize: 5);
        }

        var image = FindDescendant<Image>(container, "FrameThumbnailImage");
        var canvas = _boundVm.Canvas;
        if (image == null || canvas == null || index < 0 || index >= canvas.Frames.Count)
        {
            return;
        }

        var frame = canvas.Frames[index];
        _thumbnailBitmaps.TryGetValue(frame.Id, out var bmp);

        if (PreviewRenderHelper.RenderComposite(canvas, index, ref bmp, ref _thumbnailBuffer, image) && bmp != null)
        {
            _thumbnailBitmaps[frame.Id] = bmp;
        }
    }

    private void DisposeAllThumbnails()
    {
        if (FramesItemsControl != null)
        {
            for (int i = 0; i < FramesItemsControl.ItemCount; i++)
            {
                if (FramesItemsControl.ContainerFromIndex(i) is Control container)
                {
                    var image = FindDescendant<Image>(container, "FrameThumbnailImage");
                    if (image != null)
                    {
                        image.Source = null;
                    }
                }
            }
        }

        foreach (var bmp in _thumbnailBitmaps.Values)
        {
            bmp.Dispose();
        }
        _thumbnailBitmaps.Clear();
        _thumbnailBuffer = null;
    }

    private static T? FindDescendant<T>(Control root, string name) where T : Control
    {
        foreach (var visual in root.GetVisualDescendants())
        {
            if (visual is T match && match.Name == name)
            {
                return match;
            }
        }

        return null;
    }

    private void UpdateCardHighlights()
    {
        if (DataContext is not TimelineViewModel vm || FramesItemsControl == null)
        {
            return;
        }

        int activeIdx = vm.CurrentFrameIndex;
        for (int i = 0; i < FramesItemsControl.ItemCount; i++)
        {
            var container = FramesItemsControl.ContainerFromIndex(i);
            if (container != null)
            {
                var card = container as Border ?? (container as ContentPresenter)?.Child as Border;
                card?.Classes.Set("active", i == activeIdx);
            }
        }
    }

    private sealed class FrameNumberLabelConverter : IMultiValueConverter
    {
        public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
        {
            if (values.Count < 2 || values[0] is not int frameNumber)
            {
                return string.Empty;
            }

            string format = values[1] as string ?? "Frame {0}";
            try
            {
                return string.Format(culture, format, frameNumber);
            }
            catch (FormatException)
            {
                return $"Frame {frameNumber}";
            }
        }
    }
}
