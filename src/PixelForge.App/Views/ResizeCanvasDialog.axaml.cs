using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using PixelForge.App.Utils;
using PixelForge.Core.Localization;
using PixelForge.Core.Models;

namespace PixelForge.App.Views;

/// <summary>
/// Result data returned when the user applies canvas resizing.
/// </summary>
public sealed record ResizeCanvasResult(int Width, int Height, CanvasAnchor Anchor, ResizeMode Mode);

/// <summary>
/// Interactive dialog for resizing canvas dimensions with 3x3 anchor positioning,
/// nearest-neighbor pixel scaling, and quick presets.
/// </summary>
public partial class ResizeCanvasDialog : Window
{
    private const int MinDimension = 1;
    private const int MaxDimension = 4096;

    public LocalizationService Loc => LocalizationService.Instance;

    private readonly int _initialWidth;
    private readonly int _initialHeight;
    private CanvasAnchor _selectedAnchor = CanvasAnchor.Center;
    private bool _isUpdatingAspect;

    public ResizeCanvasResult? Result { get; private set; }

    public ResizeCanvasDialog() : this(32, 32)
    {
    }

    public ResizeCanvasDialog(int initialWidth, int initialHeight)
    {
        DataContext = this;
        _initialWidth = Math.Clamp(initialWidth, MinDimension, MaxDimension);
        _initialHeight = Math.Clamp(initialHeight, MinDimension, MaxDimension);

        InitializeComponent();

        CurrentDimensionsText.Text = string.Format(Loc["Dlg_ResizeCurrent"], _initialWidth, _initialHeight);
        WidthInput.Value = _initialWidth;
        HeightInput.Value = _initialHeight;

        // Wire Presets
        Preset16Button.Click += (_, _) => SetDimensions(16, 16);
        Preset32Button.Click += (_, _) => SetDimensions(32, 32);
        Preset48Button.Click += (_, _) => SetDimensions(48, 48);
        Preset64Button.Click += (_, _) => SetDimensions(64, 64);
        Preset128Button.Click += (_, _) => SetDimensions(128, 128);
        Preset256Button.Click += (_, _) => SetDimensions(256, 256);
        Preset512Button.Click += (_, _) => SetDimensions(512, 512);
        Preset1024Button.Click += (_, _) => SetDimensions(1024, 1024);

        ScaleHalfButton.Click += (_, _) => SetDimensions(Math.Max(MinDimension, _initialWidth / 2), Math.Max(MinDimension, _initialHeight / 2));
        ScaleDoubleButton.Click += (_, _) => SetDimensions(Math.Min(MaxDimension, _initialWidth * 2), Math.Min(MaxDimension, _initialHeight * 2));

        // Aspect ratio tracking & real-time validation
        WidthInput.ValueChanged += OnWidthChanged;
        HeightInput.ValueChanged += OnHeightChanged;
        WidthInput.PropertyChanged += OnDimensionInputPropertyChanged;
        HeightInput.PropertyChanged += OnDimensionInputPropertyChanged;

        // Mode radios
        AnchorModeRadio.IsCheckedChanged += OnModeChanged;
        ScaleModeRadio.IsCheckedChanged += OnModeChanged;

        // Anchor buttons
        AnchorTopLeft.Click += (_, _) => SelectAnchor(CanvasAnchor.TopLeft);
        AnchorTopCenter.Click += (_, _) => SelectAnchor(CanvasAnchor.TopCenter);
        AnchorTopRight.Click += (_, _) => SelectAnchor(CanvasAnchor.TopRight);

        AnchorMiddleLeft.Click += (_, _) => SelectAnchor(CanvasAnchor.MiddleLeft);
        AnchorCenter.Click += (_, _) => SelectAnchor(CanvasAnchor.Center);
        AnchorMiddleRight.Click += (_, _) => SelectAnchor(CanvasAnchor.MiddleRight);

        AnchorBottomLeft.Click += (_, _) => SelectAnchor(CanvasAnchor.BottomLeft);
        AnchorBottomCenter.Click += (_, _) => SelectAnchor(CanvasAnchor.BottomCenter);
        AnchorBottomRight.Click += (_, _) => SelectAnchor(CanvasAnchor.BottomRight);

        // Action buttons & Escape handling
        CancelButton.Click += (_, _) =>
        {
            Result = null;
            Close(null);
        };
        ApplyButton.Click += OnApplyClick;
        AddHandler(InputElement.KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        ActualThemeVariantChanged += OnActualThemeVariantChanged;

        UpdateAnchorVisuals();
        ValidateDimensions();
    }

    protected override void OnClosed(EventArgs e)
    {
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        base.OnClosed(e);
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        UpdateAnchorVisuals();
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Result = null;
            Close(null);
        }
    }

    private void OnDimensionInputPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == NumericUpDown.TextProperty)
        {
            ValidateDimensions();
        }
    }

    private void SetDimensions(int w, int h)
    {
        _isUpdatingAspect = true;
        try
        {
            int clampedW = Math.Clamp(w, MinDimension, MaxDimension);
            int clampedH = Math.Clamp(h, MinDimension, MaxDimension);
            WidthInput.Value = clampedW;
            HeightInput.Value = clampedH;
            WidthInput.Text = clampedW.ToString(CultureInfo.InvariantCulture);
            HeightInput.Text = clampedH.ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            _isUpdatingAspect = false;
        }

        ValidateDimensions();
    }

    private void OnWidthChanged(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (!_isUpdatingAspect && KeepAspectCheckBox?.IsChecked == true && WidthInput.Value != null)
        {
            _isUpdatingAspect = true;
            try
            {
                float ratio = (float)_initialHeight / _initialWidth;
                int scaledH = Math.Clamp((int)Math.Round((double)WidthInput.Value.Value * ratio), MinDimension, MaxDimension);
                HeightInput.Value = scaledH;
                HeightInput.Text = scaledH.ToString(CultureInfo.InvariantCulture);
            }
            finally
            {
                _isUpdatingAspect = false;
            }
        }

        ValidateDimensions();
    }

    private void OnHeightChanged(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (!_isUpdatingAspect && KeepAspectCheckBox?.IsChecked == true && HeightInput.Value != null)
        {
            _isUpdatingAspect = true;
            try
            {
                float ratio = (float)_initialWidth / _initialHeight;
                int scaledW = Math.Clamp((int)Math.Round((double)HeightInput.Value.Value * ratio), MinDimension, MaxDimension);
                WidthInput.Value = scaledW;
                WidthInput.Text = scaledW.ToString(CultureInfo.InvariantCulture);
            }
            finally
            {
                _isUpdatingAspect = false;
            }
        }

        ValidateDimensions();
    }

    private void OnModeChanged(object? sender, RoutedEventArgs e)
    {
        bool isAnchorMode = AnchorModeRadio.IsChecked == true;
        AnchorPanel.Opacity = isAnchorMode ? 1.0 : 0.4;
        AnchorPanel.IsEnabled = isAnchorMode;
    }

    private void SelectAnchor(CanvasAnchor anchor)
    {
        _selectedAnchor = anchor;
        UpdateAnchorVisuals();
    }

    private void UpdateAnchorVisuals()
    {
        AnchorDescriptionText.Text = _selectedAnchor switch
        {
            CanvasAnchor.TopLeft => Loc["Dlg_ResizeAnchor_TopLeft"],
            CanvasAnchor.TopCenter => Loc["Dlg_ResizeAnchor_TopCenter"],
            CanvasAnchor.TopRight => Loc["Dlg_ResizeAnchor_TopRight"],
            CanvasAnchor.MiddleLeft => Loc["Dlg_ResizeAnchor_MiddleLeft"],
            CanvasAnchor.Center => Loc["Dlg_ResizeAnchor_Center"],
            CanvasAnchor.MiddleRight => Loc["Dlg_ResizeAnchor_MiddleRight"],
            CanvasAnchor.BottomLeft => Loc["Dlg_ResizeAnchor_BottomLeft"],
            CanvasAnchor.BottomCenter => Loc["Dlg_ResizeAnchor_BottomCenter"],
            CanvasAnchor.BottomRight => Loc["Dlg_ResizeAnchor_BottomRight"],
            _ => Loc["Dlg_ResizeAnchor_Center"]
        };

        var highlightBrush = ResourceBrushHelper.GetBrush(this, "AccentPrimaryBrush", Brushes.DodgerBlue);
        var cardBrush = ResourceBrushHelper.GetBrush(this, "SurfaceCardBrush", Brushes.DarkSlateGray);
        var primaryTextBrush = ResourceBrushHelper.GetBrush(this, "TextPrimaryBrush", Brushes.White);
        var activeTextBrush = ResourceBrushHelper.GetBrush(this, "TextOnAccentBrush", Brushes.White);

        UpdateButtonHighlight(AnchorTopLeft, _selectedAnchor == CanvasAnchor.TopLeft, highlightBrush, cardBrush, activeTextBrush, primaryTextBrush);
        UpdateButtonHighlight(AnchorTopCenter, _selectedAnchor == CanvasAnchor.TopCenter, highlightBrush, cardBrush, activeTextBrush, primaryTextBrush);
        UpdateButtonHighlight(AnchorTopRight, _selectedAnchor == CanvasAnchor.TopRight, highlightBrush, cardBrush, activeTextBrush, primaryTextBrush);

        UpdateButtonHighlight(AnchorMiddleLeft, _selectedAnchor == CanvasAnchor.MiddleLeft, highlightBrush, cardBrush, activeTextBrush, primaryTextBrush);
        UpdateButtonHighlight(AnchorCenter, _selectedAnchor == CanvasAnchor.Center, highlightBrush, cardBrush, activeTextBrush, primaryTextBrush);
        UpdateButtonHighlight(AnchorMiddleRight, _selectedAnchor == CanvasAnchor.MiddleRight, highlightBrush, cardBrush, activeTextBrush, primaryTextBrush);

        UpdateButtonHighlight(AnchorBottomLeft, _selectedAnchor == CanvasAnchor.BottomLeft, highlightBrush, cardBrush, activeTextBrush, primaryTextBrush);
        UpdateButtonHighlight(AnchorBottomCenter, _selectedAnchor == CanvasAnchor.BottomCenter, highlightBrush, cardBrush, activeTextBrush, primaryTextBrush);
        UpdateButtonHighlight(AnchorBottomRight, _selectedAnchor == CanvasAnchor.BottomRight, highlightBrush, cardBrush, activeTextBrush, primaryTextBrush);
    }

    private static void UpdateButtonHighlight(Button btn, bool isSelected, IBrush activeBg, IBrush defaultBg, IBrush activeFg, IBrush defaultFg)
    {
        if (isSelected)
        {
            btn.Background = activeBg;
            btn.Foreground = activeFg;
            btn.BorderBrush = activeBg;
        }
        else
        {
            btn.Background = defaultBg;
            btn.Foreground = defaultFg;
            btn.BorderBrush = Brushes.Transparent;
        }
    }

    private bool ValidateDimensions()
    {
        bool isValid = TryGetValidatedDimensions(out _, out _);
        ErrorText.Text = isValid ? string.Empty : Loc["Error_InvalidDimensions"];
        ApplyButton.IsEnabled = isValid;
        return isValid;
    }

    private bool TryGetValidatedDimensions(out int width, out int height)
    {
        height = 0;
        return TryParseDimension(WidthInput, out width) &&
               TryParseDimension(HeightInput, out height);
    }

    private static bool TryParseDimension(NumericUpDown input, out int dimension)
    {
        dimension = 0;

        if (input.Text != null)
        {
            if (string.IsNullOrWhiteSpace(input.Text))
            {
                return false;
            }

            if (!int.TryParse(input.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out int parsed) &&
                !int.TryParse(input.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                return false;
            }

            if (parsed < MinDimension || parsed > MaxDimension)
            {
                return false;
            }

            dimension = parsed;
            return true;
        }

        if (input.Value is not decimal value || value != Math.Truncate(value))
        {
            return false;
        }

        if (value < MinDimension || value > MaxDimension)
        {
            return false;
        }

        dimension = (int)value;
        return true;
    }

    private void OnApplyClick(object? sender, RoutedEventArgs e)
    {
        if (!TryGetValidatedDimensions(out int width, out int height))
        {
            ErrorText.Text = Loc["Error_InvalidDimensions"];
            ApplyButton.IsEnabled = false;
            return;
        }

        var mode = ScaleModeRadio.IsChecked == true ? ResizeMode.ScaleNearestNeighbor : ResizeMode.Anchor;
        Result = new ResizeCanvasResult(width, height, _selectedAnchor, mode);
        Close(Result);
    }
}
