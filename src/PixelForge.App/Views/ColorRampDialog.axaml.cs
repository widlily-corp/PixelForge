using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using PixelForge.App.Services;
using PixelForge.App.ViewModels;
using PixelForge.Core.Localization;
using PixelForge.Core.Models;
using PixelForge.Core.Palettes;

namespace PixelForge.App.Views;

/// <summary>
/// Interactive modal dialog for designing artistic color ramps and multi-stop gradients with Hue Shifting.
/// </summary>
public partial class ColorRampDialog : Window
{
    public LocalizationService Loc => LocalizationService.Instance;

    private readonly PaletteViewModel? _paletteViewModel;
    private readonly ToolViewModel? _toolViewModel;
    private PixelColor _baseColor = new(220, 80, 50);
    private PixelColor[] _currentRamp = Array.Empty<PixelColor>();
    private bool _isUpdatingUi;

    public ColorRampDialog()
    {
        DataContext = this;
        InitializeComponent();
        AttachEvents();
        RegenerateRamp();
    }

    public ColorRampDialog(PaletteViewModel paletteViewModel, ToolViewModel toolViewModel) : this()
    {
        _paletteViewModel = paletteViewModel;
        _toolViewModel = toolViewModel;

        if (_paletteViewModel != null)
        {
            _baseColor = _paletteViewModel.PrimaryColor;
        }

        RegenerateRamp();
    }

    private void AttachEvents()
    {
        KeyDown += OnWindowKeyDown;
        ActualThemeVariantChanged += OnActualThemeVariantChanged;

        if (PresetComboBox != null)
        {
            PresetComboBox.SelectionChanged += (_, _) =>
            {
                if (_isUpdatingUi) return;
                SyncPresetSettings();
                RegenerateRamp();
            };
        }

        if (StepsSlider != null)
        {
            StepsSlider.PropertyChanged += (_, e) =>
            {
                if (e.Property.Name == nameof(Slider.Value))
                {
                    if (StepsValueText != null)
                    {
                        StepsValueText.Text = $"{(int)StepsSlider.Value}";
                    }
                    RegenerateRamp();
                }
            };
        }

        if (HueShiftSlider != null)
        {
            HueShiftSlider.PropertyChanged += (_, e) =>
            {
                if (e.Property.Name == nameof(Slider.Value))
                {
                    int val = (int)HueShiftSlider.Value;
                    if (HueShiftValueText != null)
                    {
                        HueShiftValueText.Text = val >= 0 ? $"+{val}°" : $"{val}°";
                    }
                    RegenerateRamp();
                }
            };
        }

        if (UsePrimaryColorButton != null)
        {
            UsePrimaryColorButton.Click += (_, _) =>
            {
                if (_paletteViewModel != null)
                {
                    _baseColor = _paletteViewModel.PrimaryColor;
                    RegenerateRamp();
                }
            };
        }

        if (AddToPaletteButton != null)
        {
            AddToPaletteButton.Click += OnAddToPaletteClick;
        }

        if (ApplyToGradientButton != null)
        {
            ApplyToGradientButton.Click += OnApplyToGradientClick;
        }

        if (CloseButton != null)
        {
            CloseButton.Click += (_, _) => Close();
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        UpdateSwatchesDisplay();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        KeyDown -= OnWindowKeyDown;
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
    }

    private void SyncPresetSettings()
    {
        if (PresetComboBox == null || StepsSlider == null || HueShiftSlider == null) return;

        _isUpdatingUi = true;
        try
        {
            int index = PresetComboBox.SelectedIndex;
            switch (index)
            {
                case 0: // Sunlight
                    HueShiftSlider.Value = 35;
                    break;
                case 1: // Fire
                    HueShiftSlider.Value = 28;
                    break;
                case 2: // Ice
                    HueShiftSlider.Value = -25;
                    break;
                case 3: // Toxic
                    HueShiftSlider.Value = 30;
                    break;
                case 4: // Gold
                    HueShiftSlider.Value = 20;
                    break;
                default: // Custom
                    break;
            }
        }
        finally
        {
            _isUpdatingUi = false;
        }
    }

    private void RegenerateRamp()
    {
        if (BaseColorSwatch != null)
        {
            BaseColorSwatch.Background = new SolidColorBrush(Color.FromArgb(_baseColor.A, _baseColor.R, _baseColor.G, _baseColor.B));
        }

        int steps = StepsSlider != null ? (int)StepsSlider.Value : 5;
        float hueShift = HueShiftSlider != null ? (float)HueShiftSlider.Value : 30f;
        int presetIndex = PresetComboBox?.SelectedIndex ?? 0;

        // Apply user's HueShiftSlider value across all presets while preserving each preset's saturation/lightness curve
        var settings = presetIndex switch
        {
            0 => new ColorRampSettings(_baseColor, steps, hueShift, saturationShift: 0.15f, lightnessMin: 0.18f, lightnessMax: 0.98f),
            1 => new ColorRampSettings(_baseColor, steps, hueShift, saturationShift: 0.2f, lightnessMin: 0.12f, lightnessMax: 0.98f),
            2 => new ColorRampSettings(_baseColor, steps, hueShift, saturationShift: -0.1f, lightnessMin: 0.16f, lightnessMax: 0.98f),
            3 => new ColorRampSettings(_baseColor, steps, hueShift, saturationShift: 0.15f, lightnessMin: 0.14f, lightnessMax: 0.96f),
            4 => new ColorRampSettings(_baseColor, steps, hueShift, saturationShift: 0.1f, lightnessMin: 0.15f, lightnessMax: 0.95f),
            _ => new ColorRampSettings(_baseColor, steps, hueShift)
        };

        _currentRamp = ColorRampGenerator.GenerateRamp(settings);
        UpdateSwatchesDisplay();
    }

    private void UpdateSwatchesDisplay()
    {
        if (SwatchesContainer == null) return;

        SwatchesContainer.Children.Clear();
        if (_currentRamp.Length == 0) return;

        int count = _currentRamp.Length;
        int swatchWidth = Math.Clamp(460 / count, 36, 76);

        IBrush borderBrush = PreviewRenderHelper.ResolveBrush(this, "BorderStrongBrush", new SolidColorBrush(Color.Parse("#384260")));
        IBrush textBrush = PreviewRenderHelper.ResolveBrush(this, "TextSecondaryBrush", new SolidColorBrush(Color.Parse("#94A3B8")));

        for (int i = 0; i < count; i++)
        {
            var color = _currentRamp[i];
            var itemPanel = new StackPanel
            {
                Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            var swatchBorder = new Border
            {
                Width = swatchWidth,
                Height = 52,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B)),
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1.5),
                BoxShadow = BoxShadows.Parse("0 2 6 0 #20000000")
            };

            var hexText = new TextBlock
            {
                Text = color.ToHex(false),
                FontSize = 10,
                FontFamily = new FontFamily("Consolas, monospace"),
                Foreground = textBrush,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            itemPanel.Children.Add(swatchBorder);
            itemPanel.Children.Add(hexText);
            SwatchesContainer.Children.Add(itemPanel);
        }

        if (RampStatusText != null)
        {
            RampStatusText.Text = Loc.Format("Dlg_RampStatus", count);
        }
    }

    private void OnAddToPaletteClick(object? sender, RoutedEventArgs e)
    {
        if (_paletteViewModel != null && _currentRamp.Length > 0)
        {
            _paletteViewModel.AddRampColors(_currentRamp);
            if (RampStatusText != null)
            {
                RampStatusText.Text = Loc["Dlg_RampAdded"];
            }
        }
    }

    private void OnApplyToGradientClick(object? sender, RoutedEventArgs e)
    {
        if (_toolViewModel != null && _currentRamp.Length > 0)
        {
            string name = PresetComboBox?.SelectedItem is ComboBoxItem item
                ? item.Content?.ToString() ?? Loc["Dlg_RampHeader"]
                : Loc["Dlg_RampHeader"];

            _toolViewModel.ApplyRampAsGradient(_currentRamp, name);
            Close();
        }
    }
}
