using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PixelForge.Core.Localization;

namespace PixelForge.App.Views;

/// <summary>
/// Result of the NewCanvasDialog containing chosen canvas dimensions.
/// </summary>
public sealed record NewCanvasResult(int Width, int Height);

public partial class NewCanvasDialog : Window
{
    private const int MinDimension = 1;
    private const int MaxDimension = 4096;

    public LocalizationService Loc => LocalizationService.Instance;

    public NewCanvasResult? Result { get; private set; }

    public NewCanvasDialog()
    {
        DataContext = this;
        InitializeComponent();

        Preset32Button.Click += (_, _) => SetPreset(32, 32);
        Preset64Button.Click += (_, _) => SetPreset(64, 64);
        Preset128Button.Click += (_, _) => SetPreset(128, 128);
        Preset512Button.Click += (_, _) => SetPreset(512, 512);

        WidthInput.ValueChanged += OnDimensionInputValueChanged;
        HeightInput.ValueChanged += OnDimensionInputValueChanged;
        WidthInput.PropertyChanged += OnDimensionInputPropertyChanged;
        HeightInput.PropertyChanged += OnDimensionInputPropertyChanged;

        CancelButton.Click += OnCancelClick;
        CreateButton.Click += OnCreateClick;
        AddHandler(InputElement.KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);

        ValidateDimensions();
    }

    private void OnDimensionInputValueChanged(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        ValidateDimensions();
    }

    private void OnDimensionInputPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == NumericUpDown.TextProperty)
        {
            ValidateDimensions();
        }
    }

    private void SetPreset(int width, int height)
    {
        WidthInput.Value = width;
        HeightInput.Value = height;
        WidthInput.Text = width.ToString(CultureInfo.InvariantCulture);
        HeightInput.Text = height.ToString(CultureInfo.InvariantCulture);
        ValidateDimensions();
    }

    private bool ValidateDimensions()
    {
        bool isValid = TryGetValidatedDimensions(out _, out _);
        ErrorText.Text = isValid ? string.Empty : Loc["Error_InvalidDimensions"];
        CreateButton.IsEnabled = isValid;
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

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Result = null;
            Close(null);
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Result = null;
        Close(null);
    }

    private void OnCreateClick(object? sender, RoutedEventArgs e)
    {
        if (!TryGetValidatedDimensions(out int width, out int height))
        {
            ErrorText.Text = Loc["Error_InvalidDimensions"];
            CreateButton.IsEnabled = false;
            return;
        }

        Result = new NewCanvasResult(width, height);
        Close(Result);
    }
}
