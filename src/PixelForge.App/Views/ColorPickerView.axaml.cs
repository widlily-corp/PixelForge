using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using PixelForge.App.Services;
using PixelForge.App.ViewModels;
using PixelForge.Core.Localization;
using PixelForge.Core.Models;
using PixelForge.Core.Palettes;

namespace PixelForge.App.Views;

/// <summary>
/// Active editing target for sliders and hex input.
/// </summary>
public enum ActiveColorTarget
{
    /// <summary>
    /// Editing the primary (LMB) color.
    /// </summary>
    Primary,

    /// <summary>
    /// Editing the secondary (RMB) color.
    /// </summary>
    Secondary
}

/// <summary>
/// Display mode for the color picker content area.
/// </summary>
public enum ColorPickerViewMode
{
    /// <summary>
    /// Displays HSV color wheel.
    /// </summary>
    Wheel,

    /// <summary>
    /// Displays palette swatches grid.
    /// </summary>
    Palette,

    /// <summary>
    /// Displays RGBA sliders.
    /// </summary>
    Sliders
}

/// <summary>
/// UserControl providing color picking, RGBA sliders, hex input, and palette preset management.
/// </summary>
public partial class ColorPickerView : UserControl
{
    public LocalizationService Loc => LocalizationService.Instance;

    private bool _isUpdating;
    private PixelColor _primaryColor = PixelColor.Black;
    private PixelColor _secondaryColor = PixelColor.White;
    private ActiveColorTarget _activeTarget = ActiveColorTarget.Primary;
    private ColorPickerViewMode _viewMode = ColorPickerViewMode.Wheel;
    private readonly List<PixelColor> _currentPalette = new();
    private PaletteViewModel? _boundPaletteVm;
    private MainViewModel? _boundMainVm;
    private bool _isSyncingPreset;

    public static readonly StyledProperty<PixelColor> PrimaryColorProperty =
        AvaloniaProperty.Register<ColorPickerView, PixelColor>(nameof(PrimaryColor), PixelColor.Black);

    public static readonly StyledProperty<PixelColor> SecondaryColorProperty =
        AvaloniaProperty.Register<ColorPickerView, PixelColor>(nameof(SecondaryColor), PixelColor.White);

    /// <summary>
    /// Gets or sets the primary (LMB) drawing color.
    /// </summary>
    public PixelColor PrimaryColor
    {
        get => GetValue(PrimaryColorProperty);
        set => SetValue(PrimaryColorProperty, value);
    }

    /// <summary>
    /// Gets or sets the secondary (RMB) drawing color.
    /// </summary>
    public PixelColor SecondaryColor
    {
        get => GetValue(SecondaryColorProperty);
        set => SetValue(SecondaryColorProperty, value);
    }

    /// <summary>
    /// Gets the current active color editing target (Primary or Secondary).
    /// </summary>
    public ActiveColorTarget ActiveTarget => _activeTarget;

    /// <summary>
    /// Gets the current view mode (Palette swatches or RGB sliders).
    /// </summary>
    public ColorPickerViewMode ViewMode => _viewMode;

    /// <summary>
    /// Gets the inner ColorWheelControl.
    /// </summary>
    public Controls.ColorWheelControl WheelControl => ColorWheel;

    /// <summary>
    /// Gets the WheelContainer grid.
    /// </summary>
    public Grid WheelPanel => WheelContainer;

    /// <summary>
    /// Gets the PaletteContainer grid.
    /// </summary>
    public Grid PalettePanel => PaletteContainer;

    /// <summary>
    /// Gets the SlidersContainer stack panel.
    /// </summary>
    public StackPanel SlidersPanel => SlidersContainer;

    /// <summary>
    /// Occurs when the primary color has changed.
    /// </summary>
    public event EventHandler<PixelColor>? PrimaryColorChanged;

    /// <summary>
    /// Occurs when the secondary color has changed.
    /// </summary>
    public event EventHandler<PixelColor>? SecondaryColorChanged;

    /// <summary>
    /// Initializes a new instance of the <see cref="ColorPickerView"/> class.
    /// </summary>
    public ColorPickerView()
    {
        InitializeComponent();

        RedSlider.ValueChanged += (_, _) => OnSliderChanged();
        GreenSlider.ValueChanged += (_, _) => OnSliderChanged();
        BlueSlider.ValueChanged += (_, _) => OnSliderChanged();
        AlphaSlider.ValueChanged += (_, _) => OnSliderChanged();

        HexTextBox.LostFocus += (_, _) => OnHexCommitted();
        HexTextBox.KeyDown += (s, e) =>
        {
            if (e.Key == Key.Enter)
            {
                OnHexCommitted();
            }
        };

        SwapColorsButton.Click += (_, _) => SwapColors();
        AddColorButton.Click += (_, _) => AddCurrentColorToPalette();
        RemoveColorButton.Click += (_, _) => RemoveCurrentColorFromPalette();
        PresetComboBox.SelectionChanged += OnPresetSelectionChanged;

        // View mode tabs
        WheelTabButton.Click += (_, _) => SetViewMode(ColorPickerViewMode.Wheel);
        ColorWheel.ColorChanged += OnColorWheelChanged;
        PaletteTabButton.Click += (_, _) => SetViewMode(ColorPickerViewMode.Palette);
        SlidersTabButton.Click += (_, _) => SetViewMode(ColorPickerViewMode.Sliders);

        // Color plates selection
        PrimaryPlate.PointerPressed += (_, _) => SetActiveTarget(ActiveColorTarget.Primary);
        PrimaryColorBox.PointerPressed += (_, _) => SetActiveTarget(ActiveColorTarget.Primary);

        SecondaryPlate.PointerPressed += (_, _) => SetActiveTarget(ActiveColorTarget.Secondary);
        SecondaryColorBox.PointerPressed += (_, _) => SetActiveTarget(ActiveColorTarget.Secondary);

        // Load default palette
        LoadPalette(PalettePresets.Default32);
        SetPrimaryColor(_primaryColor);
        SetSecondaryColor(_secondaryColor);
        SetActiveTarget(ActiveColorTarget.Primary);
        SetViewMode(ColorPickerViewMode.Wheel);
    }

    /// <summary>
    /// Switches the content view between Palette swatches and RGB sliders.
    /// </summary>
    public void SetViewMode(ColorPickerViewMode mode)
    {
        _viewMode = mode;
        WheelTabButton.Classes.Set("active", mode == ColorPickerViewMode.Wheel);
        PaletteTabButton.Classes.Set("active", mode == ColorPickerViewMode.Palette);
        SlidersTabButton.Classes.Set("active", mode == ColorPickerViewMode.Sliders);

        WheelContainer.IsVisible = mode == ColorPickerViewMode.Wheel;
        PaletteContainer.IsVisible = mode == ColorPickerViewMode.Palette;
        SlidersContainer.IsVisible = mode == ColorPickerViewMode.Sliders;

        if (mode == ColorPickerViewMode.Wheel)
        {
            UpdateWheelFromColor(_activeTarget == ActiveColorTarget.Primary ? _primaryColor : _secondaryColor);
        }
    }

    /// <summary>
    /// Sets whether sliders and hex inputs currently target the primary or secondary color.
    /// </summary>
    public void SetActiveTarget(ActiveColorTarget target)
    {
        _activeTarget = target;
        var accentBrush = PreviewRenderHelper.ResolveBrush(this, "AccentPrimaryBrush", Brushes.DodgerBlue);
        var secondaryBrush = PreviewRenderHelper.ResolveBrush(this, "AccentSecondaryBrush", Brushes.MediumPurple);
        var subtleBrush = PreviewRenderHelper.ResolveBrush(this, "BorderSubtleBrush", Brushes.DimGray);

        if (target == ActiveColorTarget.Primary)
        {
            PrimaryPlate.BorderBrush = accentBrush;
            PrimaryPlate.BorderThickness = new Thickness(1.5);
            SecondaryPlate.BorderBrush = subtleBrush;
            SecondaryPlate.BorderThickness = new Thickness(1);

            UpdateSlidersFromColor(_primaryColor);
            UpdateHexTextFromColor(_primaryColor);
            UpdateWheelFromColor(_primaryColor);
        }
        else
        {
            SecondaryPlate.BorderBrush = secondaryBrush;
            SecondaryPlate.BorderThickness = new Thickness(1.5);
            PrimaryPlate.BorderBrush = subtleBrush;
            PrimaryPlate.BorderThickness = new Thickness(1);

            UpdateSlidersFromColor(_secondaryColor);
            UpdateHexTextFromColor(_secondaryColor);
            UpdateWheelFromColor(_secondaryColor);
        }

        UpdateRemoveButtonState();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        SubscribeToDataContext();
        SyncFromDataContext();
        SetActiveTarget(_activeTarget);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        UnsubscribeFromDataContext();
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        SetActiveTarget(_activeTarget);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == PrimaryColorProperty && !_isUpdating)
        {
            SetPrimaryColor(change.GetNewValue<PixelColor>());
        }
        else if (change.Property == SecondaryColorProperty && !_isUpdating)
        {
            SetSecondaryColor(change.GetNewValue<PixelColor>());
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        UnsubscribeFromDataContext();
        SubscribeToDataContext();
        SyncFromDataContext();
    }

    private void SubscribeToDataContext()
    {
        if (DataContext is MainViewModel mvm)
        {
            _boundMainVm = mvm;
            _boundMainVm.PropertyChanged += OnMainViewModelPropertyChanged;
            BindPaletteViewModel(mvm.PaletteViewModel);
        }
        else if (DataContext is PaletteViewModel pvm)
        {
            BindPaletteViewModel(pvm);
        }
    }

    private void BindPaletteViewModel(PaletteViewModel? pvm)
    {
        if (_boundPaletteVm == pvm)
        {
            return;
        }

        if (_boundPaletteVm != null)
        {
            _boundPaletteVm.PropertyChanged -= OnPaletteViewModelPropertyChanged;
            _boundPaletteVm.Colors.CollectionChanged -= OnPaletteColorsCollectionChanged;
        }

        _boundPaletteVm = pvm;

        if (_boundPaletteVm != null)
        {
            _boundPaletteVm.PropertyChanged += OnPaletteViewModelPropertyChanged;
            _boundPaletteVm.Colors.CollectionChanged += OnPaletteColorsCollectionChanged;
        }
    }

    private void UnsubscribeFromDataContext()
    {
        if (_boundMainVm != null)
        {
            _boundMainVm.PropertyChanged -= OnMainViewModelPropertyChanged;
            _boundMainVm = null;
        }

        BindPaletteViewModel(null);
    }

    private void OnMainViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.PaletteViewModel) && _boundMainVm != null)
        {
            BindPaletteViewModel(_boundMainVm.PaletteViewModel);
            SyncFromDataContext();
        }
    }

    private void OnPaletteColorsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_boundPaletteVm == null)
        {
            return;
        }

        _currentPalette.Clear();
        _currentPalette.AddRange(_boundPaletteVm.Colors);
        RebuildSwatches();
    }

    private void OnPaletteViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_boundPaletteVm == null)
        {
            return;
        }

        if (e.PropertyName == nameof(PaletteViewModel.PrimaryColor))
        {
            if (_boundPaletteVm.PrimaryColor != _primaryColor)
            {
                SetPrimaryColor(_boundPaletteVm.PrimaryColor);
            }
        }
        else if (e.PropertyName == nameof(PaletteViewModel.SecondaryColor))
        {
            if (_boundPaletteVm.SecondaryColor != _secondaryColor)
            {
                SetSecondaryColor(_boundPaletteVm.SecondaryColor);
            }
        }
        else if (e.PropertyName == nameof(PaletteViewModel.CurrentPalette))
        {
            ApplyPaletteFromViewModel(_boundPaletteVm);
        }
    }

    private void SyncFromDataContext()
    {
        if (_boundPaletteVm == null)
        {
            return;
        }

        if (_boundPaletteVm.PrimaryColor != _primaryColor)
        {
            SetPrimaryColor(_boundPaletteVm.PrimaryColor);
        }

        if (_boundPaletteVm.SecondaryColor != _secondaryColor)
        {
            SetSecondaryColor(_boundPaletteVm.SecondaryColor);
        }

        ApplyPaletteFromViewModel(_boundPaletteVm);
    }

    private void ApplyPaletteFromViewModel(PaletteViewModel pvm)
    {
        _currentPalette.Clear();
        _currentPalette.AddRange(pvm.Colors.Count > 0 ? pvm.Colors : pvm.CurrentPalette.Colors);
        SyncPresetComboBox(pvm.CurrentPalette.Name);
        RebuildSwatches();
    }

    private void SyncToDataContext()
    {
        if (_boundPaletteVm == null)
        {
            return;
        }

        if (_boundPaletteVm.PrimaryColor != _primaryColor)
        {
            _boundPaletteVm.PrimaryColor = _primaryColor;
        }

        if (_boundPaletteVm.SecondaryColor != _secondaryColor)
        {
            _boundPaletteVm.SecondaryColor = _secondaryColor;
        }
    }

    private void OnSliderChanged()
    {
        if (_isUpdating)
        {
            return;
        }

        byte r = (byte)Math.Clamp((int)Math.Round(RedSlider.Value), 0, 255);
        byte g = (byte)Math.Clamp((int)Math.Round(GreenSlider.Value), 0, 255);
        byte b = (byte)Math.Clamp((int)Math.Round(BlueSlider.Value), 0, 255);
        byte a = (byte)Math.Clamp((int)Math.Round(AlphaSlider.Value), 0, 255);

        RedValueText.Text = r.ToString();
        GreenValueText.Text = g.ToString();
        BlueValueText.Text = b.ToString();
        AlphaValueText.Text = a.ToString();

        var newColor = new PixelColor(r, g, b, a);
        if (_activeTarget == ActiveColorTarget.Primary)
        {
            SetPrimaryColor(newColor, updateSliders: false);
        }
        else
        {
            SetSecondaryColor(newColor, updateSliders: false);
        }
    }

    private void OnHexCommitted()
    {
        if (_isUpdating)
        {
            return;
        }

        string text = HexTextBox.Text?.Trim() ?? string.Empty;
        if (PixelColor.TryParse(text, out var color))
        {
            if (_activeTarget == ActiveColorTarget.Primary)
            {
                SetPrimaryColor(color);
            }
            else
            {
                SetSecondaryColor(color);
            }
        }
        else
        {
            var activeColor = _activeTarget == ActiveColorTarget.Primary ? _primaryColor : _secondaryColor;
            HexTextBox.Text = activeColor.ToHex(activeColor.A < 255);
        }
    }

    private void UpdateHexTextFromColor(PixelColor color)
    {
        if (_isUpdating)
        {
            return;
        }

        _isUpdating = true;
        HexTextBox.Text = color.ToHex(color.A < 255);
        _isUpdating = false;
    }

    /// <summary>
    /// Sets the primary color and updates visual representations.
    /// </summary>
    public void SetPrimaryColor(PixelColor color, bool updateSliders = true, bool updateWheel = true)
    {
        _primaryColor = color;
        PrimaryColor = color;

        PrimaryColorBox.Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));

        if (updateSliders && _activeTarget == ActiveColorTarget.Primary)
        {
            UpdateSlidersFromColor(color);
        }

        if (_activeTarget == ActiveColorTarget.Primary)
        {
            UpdateHexTextFromColor(color);
            if (updateWheel)
            {
                UpdateWheelFromColor(color);
            }
        }

        UpdateActiveSwatchHighlight();

        PrimaryColorChanged?.Invoke(this, color);
        SyncToDataContext();
    }

    /// <summary>
    /// Sets the secondary color and updates visual representations.
    /// </summary>
    public void SetSecondaryColor(PixelColor color, bool updateSliders = true, bool updateWheel = true)
    {
        _secondaryColor = color;
        SecondaryColor = color;

        SecondaryColorBox.Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));

        if (updateSliders && _activeTarget == ActiveColorTarget.Secondary)
        {
            UpdateSlidersFromColor(color);
        }

        if (_activeTarget == ActiveColorTarget.Secondary)
        {
            UpdateHexTextFromColor(color);
            if (updateWheel)
            {
                UpdateWheelFromColor(color);
            }
        }

        UpdateActiveSwatchHighlight();

        SecondaryColorChanged?.Invoke(this, color);
        SyncToDataContext();
    }

    private void OnColorWheelChanged(object? sender, PixelColor newColor)
    {
        if (_isUpdating)
        {
            return;
        }

        if (_activeTarget == ActiveColorTarget.Primary)
        {
            SetPrimaryColor(newColor, updateSliders: true, updateWheel: false);
        }
        else
        {
            SetSecondaryColor(newColor, updateSliders: true, updateWheel: false);
        }
    }

    private void UpdateWheelFromColor(PixelColor color)
    {
        if (_isUpdating)
        {
            return;
        }

        _isUpdating = true;
        ColorWheel.SelectedColor = color;
        _isUpdating = false;
    }

    private void UpdateSlidersFromColor(PixelColor color)
    {
        _isUpdating = true;
        RedSlider.Value = color.R;
        GreenSlider.Value = color.G;
        BlueSlider.Value = color.B;
        AlphaSlider.Value = color.A;

        RedValueText.Text = color.R.ToString();
        GreenValueText.Text = color.G.ToString();
        BlueValueText.Text = color.B.ToString();
        AlphaValueText.Text = color.A.ToString();
        _isUpdating = false;
    }

    /// <summary>
    /// Swaps the primary and secondary colors.
    /// </summary>
    public void SwapColors()
    {
        var temp = _primaryColor;
        SetPrimaryColor(_secondaryColor);
        SetSecondaryColor(temp);
        SetActiveTarget(_activeTarget);
    }

    private void OnPresetSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingPreset || PresetComboBox.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        string? header = item.Content?.ToString();
        Palette palette = header switch
        {
            "DawnBringer 16" => PalettePresets.DawnBringer16,
            "Endesga 32" => PalettePresets.Endesga32,
            "PICO-8" => PalettePresets.Pico8,
            "GameBoy" => PalettePresets.GameBoy,
            "NES 54" or "NES" => PalettePresets.Nes,
            "Cyberpunk Neo" => PalettePresets.CyberpunkNeo,
            "Solarized" => PalettePresets.Solarized,
            _ => PalettePresets.Default32
        };
        LoadPalette(palette);
    }

    private void SyncPresetComboBox(string? paletteName)
    {
        _isSyncingPreset = true;
        try
        {
            string normalized = paletteName switch
            {
                "NES" => "NES 54",
                _ => paletteName ?? string.Empty
            };

            int matchedIndex = -1;
            for (int i = 0; i < PresetComboBox.Items.Count; i++)
            {
                if (PresetComboBox.Items[i] is ComboBoxItem item &&
                    string.Equals(item.Content?.ToString(), normalized, StringComparison.OrdinalIgnoreCase))
                {
                    matchedIndex = i;
                    break;
                }
            }

            PresetComboBox.SelectedIndex = matchedIndex;
        }
        finally
        {
            _isSyncingPreset = false;
        }
    }

    /// <summary>
    /// Loads a palette and rebuilds the swatches grid.
    /// </summary>
    public void LoadPalette(Palette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        _currentPalette.Clear();
        _currentPalette.AddRange(palette.Colors);
        SyncPresetComboBox(palette.Name);
        RebuildSwatches();

        if (_boundPaletteVm != null && _boundPaletteVm.CurrentPalette != palette)
        {
            _boundPaletteVm.LoadPreset(palette);
        }
    }

    /// <summary>
    /// Adds the currently active color to the palette swatches.
    /// </summary>
    public void AddCurrentColorToPalette()
    {
        var color = _activeTarget == ActiveColorTarget.Primary ? _primaryColor : _secondaryColor;
        if (!_currentPalette.Contains(color))
        {
            _currentPalette.Add(color);
            RebuildSwatches();

            if (_boundPaletteVm != null && _boundPaletteVm.AddColorCommand.CanExecute(color))
            {
                _boundPaletteVm.AddColorCommand.Execute(color);
            }
        }
    }

    /// <summary>
    /// Removes the currently active color from the palette swatches.
    /// </summary>
    public void RemoveCurrentColorFromPalette()
    {
        var color = _activeTarget == ActiveColorTarget.Primary ? _primaryColor : _secondaryColor;
        RemoveColorFromPalette(color);
    }

    private void RemoveColorFromPalette(PixelColor color)
    {
        bool removed = _currentPalette.Remove(color);
        if (_boundPaletteVm != null && _boundPaletteVm.RemoveColorCommand.CanExecute(color))
        {
            _boundPaletteVm.RemoveColorCommand.Execute(color);
            removed = true;
        }

        if (removed)
        {
            RebuildSwatches();
        }
    }

    private void UpdateActiveSwatchHighlight()
    {
        foreach (var child in PaletteWrapPanel.Children)
        {
            if (child is Border swatch && swatch.Tag is PixelColor color)
            {
                swatch.Classes.Set("active", color == _primaryColor);
                swatch.Classes.Set("secondary-active", color == _secondaryColor && color != _primaryColor);
            }
        }

        UpdateRemoveButtonState();
    }

    private void UpdateRemoveButtonState()
    {
        var activeColor = _activeTarget == ActiveColorTarget.Primary ? _primaryColor : _secondaryColor;
        RemoveColorButton.IsEnabled = _currentPalette.Contains(activeColor);
    }

    private void RebuildSwatches()
    {
        foreach (var child in PaletteWrapPanel.Children)
        {
            if (child is Border oldSwatch)
            {
                oldSwatch.PointerPressed -= OnSwatchPointerPressed;
                oldSwatch.ContextMenu = null;
            }
        }

        PaletteWrapPanel.Children.Clear();
        ColorCountText.Text = Loc.Format("Color_Count", _currentPalette.Count);
        EmptyPaletteText.IsVisible = _currentPalette.Count == 0;

        for (int i = 0; i < _currentPalette.Count; i++)
        {
            var color = _currentPalette[i];
            var swatch = new Border
            {
                Width = 22,
                Height = 22,
                Margin = new Thickness(2),
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B)),
                Cursor = new Cursor(StandardCursorType.Hand),
                Tag = color
            };
            swatch.Classes.Add("palette-swatch");
            if (color == _primaryColor)
            {
                swatch.Classes.Add("active");
            }
            else if (color == _secondaryColor)
            {
                swatch.Classes.Add("secondary-active");
            }

            ToolTip.SetTip(swatch, color.ToHex(color.A < 255));

            var removeMenuItem = new MenuItem
            {
                Header = Loc["Color_RemoveColorTip"],
                Tag = color
            };
            removeMenuItem.Click += OnSwatchRemoveMenuItemClick;
            swatch.ContextMenu = new ContextMenu
            {
                Items = { removeMenuItem }
            };

            swatch.PointerPressed += OnSwatchPointerPressed;
            PaletteWrapPanel.Children.Add(swatch);
        }

        UpdateRemoveButtonState();
    }

    private void OnSwatchPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border swatch || swatch.Tag is not PixelColor color)
        {
            return;
        }

        var point = e.GetCurrentPoint(swatch);
        if (point.Properties.IsLeftButtonPressed)
        {
            SetPrimaryColor(color);
            SetActiveTarget(ActiveColorTarget.Primary);
            e.Handled = true;
        }
        else if (point.Properties.IsRightButtonPressed)
        {
            SetSecondaryColor(color);
            SetActiveTarget(ActiveColorTarget.Secondary);
            e.Handled = true;
        }
    }

    private void OnSwatchRemoveMenuItemClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item && item.Tag is PixelColor color)
        {
            RemoveColorFromPalette(color);
        }
    }
}
