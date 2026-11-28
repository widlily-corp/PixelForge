using Avalonia.Controls;
using Avalonia.Interactivity;
using PixelForge.Core.Localization;
using PixelForge.Core.Services;

namespace PixelForge.App.Views;

/// <summary>
/// Dialog allowing the artist to either open a large image 1:1 (up to 4096 px) or downscale it for pixel art editing.
/// </summary>
public partial class ImageImportDialog : Window
{
    private readonly int _sourceWidth;
    private readonly int _sourceHeight;
    private readonly bool _allowOriginal;
    private bool _updatingAspect;

    public ImageImportDialog() : this(new ImageMetadata(1024, 1024, ".png", true))
    {
    }

    public ImageImportDialog(ImageMetadata metadata)
    {
        InitializeComponent();

        _sourceWidth = Math.Max(1, metadata.Width);
        _sourceHeight = Math.Max(1, metadata.Height);
        _allowOriginal = _sourceWidth <= ImageImportService.MaxCanvasDimension &&
                         _sourceHeight <= ImageImportService.MaxCanvasDimension;

        var loc = LocalizationService.Instance;
        DataContext = loc;

        SourceInfoText.Text = loc.Format("Dlg_ImageImportSourceInfo", _sourceWidth, _sourceHeight, metadata.SourceExtension.TrimStart('.').ToUpperInvariant());
        OriginalModeRadio.Content = loc.Format("Dlg_ImageImportOriginalMode", _sourceWidth, _sourceHeight);

        if (_allowOriginal)
        {
            OriginalModeRadio.IsEnabled = true;
            OriginalModeRadio.IsChecked = true;
            OriginalModeHintText.Text = loc["Dlg_ImageImportOriginalHint"];
        }
        else
        {
            OriginalModeRadio.IsEnabled = false;
            ScaleModeRadio.IsChecked = true;
            OriginalModeHintText.Text = loc.Format("Dlg_ImageImportTooLargeHint", ImageImportService.MaxCanvasDimension);
        }

        int suggestedMax = Math.Min(ImageImportService.MaxCanvasDimension, _allowOriginal ? 256 : ImageImportService.MaxCanvasDimension);
        var (fitW, fitH) = ImageImportService.ComputeFitDimensions(_sourceWidth, _sourceHeight, suggestedMax);

        _updatingAspect = true;
        WidthInput.Value = fitW;
        HeightInput.Value = fitH;
        _updatingAspect = false;

        UpdateScaleInputsEnabled();

        OriginalModeRadio.IsCheckedChanged += OnModeChanged;
        ScaleModeRadio.IsCheckedChanged += OnModeChanged;
        WidthInput.ValueChanged += OnWidthValueChanged;
        HeightInput.ValueChanged += OnHeightValueChanged;
        KeepAspectCheckBox.IsCheckedChanged += OnKeepAspectChanged;
        CancelButton.Click += OnCancelClick;
        ConfirmButton.Click += OnConfirmClick;
    }

    private void OnModeChanged(object? sender, RoutedEventArgs e)
    {
        UpdateScaleInputsEnabled();
    }

    private void UpdateScaleInputsEnabled()
    {
        bool scaleEnabled = ScaleModeRadio.IsChecked == true;
        WidthInput.IsEnabled = scaleEnabled;
        HeightInput.IsEnabled = scaleEnabled;
        KeepAspectCheckBox.IsEnabled = scaleEnabled;
        ResampleCombo.IsEnabled = scaleEnabled;
    }

    private void OnKeepAspectChanged(object? sender, RoutedEventArgs e)
    {
        if (KeepAspectCheckBox.IsChecked == true)
        {
            ApplyWidthAspectRatio();
        }
    }

    private void OnWidthValueChanged(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (_updatingAspect || KeepAspectCheckBox.IsChecked != true || !e.NewValue.HasValue)
        {
            return;
        }

        ApplyWidthAspectRatio();
    }

    private void OnHeightValueChanged(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (_updatingAspect || KeepAspectCheckBox.IsChecked != true || !e.NewValue.HasValue)
        {
            return;
        }

        _updatingAspect = true;
        try
        {
            int h = Math.Clamp((int)Math.Round(e.NewValue.Value), 1, ImageImportService.MaxCanvasDimension);
            int w = Math.Clamp((int)Math.Round((double)h * _sourceWidth / _sourceHeight), 1, ImageImportService.MaxCanvasDimension);
            WidthInput.Value = w;
        }
        finally
        {
            _updatingAspect = false;
        }
    }

    private void ApplyWidthAspectRatio()
    {
        if (!WidthInput.Value.HasValue)
        {
            return;
        }

        _updatingAspect = true;
        try
        {
            int w = Math.Clamp((int)Math.Round(WidthInput.Value.Value), 1, ImageImportService.MaxCanvasDimension);
            int h = Math.Clamp((int)Math.Round((double)w * _sourceHeight / _sourceWidth), 1, ImageImportService.MaxCanvasDimension);
            HeightInput.Value = h;
        }
        finally
        {
            _updatingAspect = false;
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Close(null);
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        if (OriginalModeRadio.IsChecked == true && _allowOriginal)
        {
            Close(new ImageImportOptions(_sourceWidth, _sourceHeight, ImageImportScaleMode.NearestNeighbor));
            return;
        }

        int targetW = Math.Clamp((int)Math.Round(WidthInput.Value ?? _sourceWidth), 1, ImageImportService.MaxCanvasDimension);
        int targetH = Math.Clamp((int)Math.Round(HeightInput.Value ?? _sourceHeight), 1, ImageImportService.MaxCanvasDimension);
        var mode = ResampleCombo.SelectedIndex == 1
            ? ImageImportScaleMode.SmoothPixelArt
            : ImageImportScaleMode.NearestNeighbor;

        Close(new ImageImportOptions(targetW, targetH, mode));
    }
}
