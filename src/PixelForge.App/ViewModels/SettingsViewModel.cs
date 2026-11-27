using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PixelForge.Core.Localization;
using PixelForge.Core.Models;
using PixelForge.Core.Services;

namespace PixelForge.App.ViewModels;

/// <summary>
/// Preset definition for quick default canvas sizing.
/// </summary>
public record CanvasPresetItem(int Width, int Height, string Label);

/// <summary>
/// ViewModel managing all application settings categories, real-time validation, and persistence.
/// </summary>
public partial class SettingsViewModel : ViewModelBase
{
    private readonly AppSettingsService _appSettingsService;

    public event EventHandler? SettingsApplied;
    public event EventHandler? RequestClose;

    [ObservableProperty]
    private int _selectedTabIndex = 0;

    // --- Category 0: General ---
    [ObservableProperty]
    private AppLanguage _selectedLanguage;

    [ObservableProperty]
    private bool _isDarkTheme;

    [ObservableProperty]
    private bool _checkUpdatesOnStartup;

    // --- Category 1: Canvas & Grid ---
    [ObservableProperty]
    private int _defaultCanvasWidth;

    [ObservableProperty]
    private int _defaultCanvasHeight;

    [ObservableProperty]
    private bool _showPixelGrid;

    [ObservableProperty]
    private double _pixelGridMinZoom;

    [ObservableProperty]
    private int _tileGridWidth;

    [ObservableProperty]
    private int _tileGridHeight;

    [ObservableProperty]
    private int _checkerSize;

    [ObservableProperty]
    private string _colorCheckerLight = "#2A2E40";

    [ObservableProperty]
    private string _colorCheckerDark = "#1F2332";

    // --- Category 2: Tools Defaults ---
    [ObservableProperty]
    private int _defaultStabilizerStrength;

    [ObservableProperty]
    private bool _defaultPixelPerfect;

    [ObservableProperty]
    private int _defaultBrushSize;

    // --- Category 3: Autosave & History ---
    [ObservableProperty]
    private bool _autosaveEnabled;

    [ObservableProperty]
    private int _autosaveIntervalMinutes;

    [ObservableProperty]
    private int _maxUndoSteps;

    // --- Category 4: Performance ---
    [ObservableProperty]
    private bool _preloadMemory;

    [ObservableProperty]
    private bool _hardwareAcceleration;

    public IReadOnlyList<AppLanguage> AvailableLanguages { get; } = [AppLanguage.Russian, AppLanguage.English];

    public IReadOnlyList<int> AvailableCheckerSizes { get; } = [8, 16, 32, 64];

    public IReadOnlyList<CanvasPresetItem> CanvasPresets { get; } =
    [
        new(16, 16, "16 × 16"),
        new(24, 24, "24 × 24"),
        new(32, 32, "32 × 32"),
        new(48, 48, "48 × 48"),
        new(64, 64, "64 × 64"),
        new(128, 128, "128 × 128")
    ];

    /// <summary>
    /// Gets whether the light checkerboard color is a valid hexadecimal color.
    /// </summary>
    public bool IsCheckerLightValid => PixelColor.TryParse(ColorCheckerLight, out _);

    /// <summary>
    /// Gets whether the dark checkerboard color is a valid hexadecimal color.
    /// </summary>
    public bool IsCheckerDarkValid => PixelColor.TryParse(ColorCheckerDark, out _);

    /// <summary>
    /// Gets the parsed preview color for the light checkerboard cell.
    /// </summary>
    public PixelColor CheckerLightPreviewColor =>
        PixelColor.TryParse(ColorCheckerLight, out var color) ? color : PixelColor.Transparent;

    /// <summary>
    /// Gets the parsed preview color for the dark checkerboard cell.
    /// </summary>
    public PixelColor CheckerDarkPreviewColor =>
        PixelColor.TryParse(ColorCheckerDark, out var color) ? color : PixelColor.Transparent;

    /// <summary>
    /// Gets the inline validation error for the light checkerboard color, or null if valid.
    /// </summary>
    public string? CheckerLightError => IsCheckerLightValid ? null : Loc["Error_InvalidHex"];

    /// <summary>
    /// Gets the inline validation error for the dark checkerboard color, or null if valid.
    /// </summary>
    public string? CheckerDarkError => IsCheckerDarkValid ? null : Loc["Error_InvalidHex"];

    /// <summary>
    /// Gets whether default canvas and tile grid dimensions are within valid bounds.
    /// </summary>
    public bool AreDimensionsValid =>
        DefaultCanvasWidth is >= 1 and <= 4096 &&
        DefaultCanvasHeight is >= 1 and <= 4096 &&
        TileGridWidth is >= 1 and <= 1024 &&
        TileGridHeight is >= 1 and <= 1024;

    /// <summary>
    /// Gets the inline validation error for canvas/tile dimensions, or null if valid.
    /// </summary>
    public string? DimensionsError => AreDimensionsValid ? null : Loc["Error_InvalidDimensions"];

    /// <summary>
    /// Gets whether any settings field currently fails validation.
    /// </summary>
    public bool HasValidationErrors => !IsCheckerLightValid || !IsCheckerDarkValid || !AreDimensionsValid;

    /// <summary>
    /// Gets whether settings are valid and can be saved and applied.
    /// </summary>
    public bool CanSaveAndApply => !HasValidationErrors;

    /// <summary>
    /// Gets the first active validation error message for display in the action bar, or null when valid.
    /// </summary>
    public string? ValidationErrorSummary => DimensionsError ?? CheckerLightError ?? CheckerDarkError;

    partial void OnColorCheckerLightChanged(string value) => NotifyValidationStateChanged();
    partial void OnColorCheckerDarkChanged(string value) => NotifyValidationStateChanged();
    partial void OnDefaultCanvasWidthChanged(int value) => NotifyValidationStateChanged();
    partial void OnDefaultCanvasHeightChanged(int value) => NotifyValidationStateChanged();
    partial void OnTileGridWidthChanged(int value) => NotifyValidationStateChanged();
    partial void OnTileGridHeightChanged(int value) => NotifyValidationStateChanged();

    protected override void OnLanguageChanged(AppLanguage language)
    {
        base.OnLanguageChanged(language);
        NotifyValidationStateChanged();
    }

    private void NotifyValidationStateChanged()
    {
        OnPropertyChanged(nameof(IsCheckerLightValid));
        OnPropertyChanged(nameof(IsCheckerDarkValid));
        OnPropertyChanged(nameof(CheckerLightPreviewColor));
        OnPropertyChanged(nameof(CheckerDarkPreviewColor));
        OnPropertyChanged(nameof(CheckerLightError));
        OnPropertyChanged(nameof(CheckerDarkError));
        OnPropertyChanged(nameof(AreDimensionsValid));
        OnPropertyChanged(nameof(DimensionsError));
        OnPropertyChanged(nameof(HasValidationErrors));
        OnPropertyChanged(nameof(CanSaveAndApply));
        OnPropertyChanged(nameof(ValidationErrorSummary));
        SaveAndApplyCommand.NotifyCanExecuteChanged();
    }

    public SettingsViewModel(AppSettingsService? appSettingsService = null)
    {
        _appSettingsService = appSettingsService ?? new AppSettingsService();
        LoadFromSettings(_appSettingsService.Data);
    }

    /// <summary>
    /// Loads ViewModel state from an AppSettingsData snapshot.
    /// </summary>
    public void LoadFromSettings(AppSettingsData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        SelectedLanguage = Enum.TryParse<AppLanguage>(data.Language, true, out var lang) ? lang : AppLanguage.Russian;
        IsDarkTheme = data.IsDarkTheme;
        CheckUpdatesOnStartup = data.CheckUpdatesOnStartup;

        DefaultCanvasWidth = data.DefaultCanvasWidth;
        DefaultCanvasHeight = data.DefaultCanvasHeight;
        ShowPixelGrid = data.ShowPixelGrid;
        PixelGridMinZoom = data.PixelGridMinZoom;
        TileGridWidth = data.TileGridWidth;
        TileGridHeight = data.TileGridHeight;
        CheckerSize = data.CheckerSize;
        ColorCheckerLight = data.ColorCheckerLight;
        ColorCheckerDark = data.ColorCheckerDark;

        DefaultStabilizerStrength = data.DefaultStabilizerStrength;
        DefaultPixelPerfect = data.DefaultPixelPerfect;
        DefaultBrushSize = data.DefaultBrushSize;

        AutosaveEnabled = data.AutosaveEnabled;
        AutosaveIntervalMinutes = data.AutosaveIntervalMinutes;
        MaxUndoSteps = data.MaxUndoSteps;

        PreloadMemory = data.PreloadMemory;
        HardwareAcceleration = data.HardwareAcceleration;
    }

    /// <summary>
    /// Generates an AppSettingsData snapshot reflecting the current ViewModel state.
    /// </summary>
    public AppSettingsData CreateSnapshot()
    {
        return new AppSettingsData
        {
            Language = SelectedLanguage.ToString(),
            IsDarkTheme = IsDarkTheme,
            CheckUpdatesOnStartup = CheckUpdatesOnStartup,

            DefaultCanvasWidth = Math.Clamp(DefaultCanvasWidth, 1, 4096),
            DefaultCanvasHeight = Math.Clamp(DefaultCanvasHeight, 1, 4096),
            ShowPixelGrid = ShowPixelGrid,
            PixelGridMinZoom = Math.Clamp(PixelGridMinZoom, 1.0, 32.0),
            TileGridWidth = Math.Clamp(TileGridWidth, 1, 1024),
            TileGridHeight = Math.Clamp(TileGridHeight, 1, 1024),
            CheckerSize = Math.Clamp(CheckerSize, 2, 256),
            ColorCheckerLight = string.IsNullOrWhiteSpace(ColorCheckerLight) ? "#2A2E40" : ColorCheckerLight.Trim(),
            ColorCheckerDark = string.IsNullOrWhiteSpace(ColorCheckerDark) ? "#1F2332" : ColorCheckerDark.Trim(),

            DefaultStabilizerStrength = Math.Clamp(DefaultStabilizerStrength, 0, 10),
            DefaultPixelPerfect = DefaultPixelPerfect,
            DefaultBrushSize = Math.Clamp(DefaultBrushSize, 1, 64),

            AutosaveEnabled = AutosaveEnabled,
            AutosaveIntervalMinutes = Math.Clamp(AutosaveIntervalMinutes, 1, 60),
            MaxUndoSteps = Math.Clamp(MaxUndoSteps, 10, 500),

            PreloadMemory = PreloadMemory,
            HardwareAcceleration = HardwareAcceleration,
            RecentProjects = new List<string>(_appSettingsService.RecentProjects)
        };
    }

    [RelayCommand]
    public void SelectTab(object? parameter)
    {
        if (parameter is int idx)
        {
            SelectedTabIndex = Math.Clamp(idx, 0, 5);
        }
        else if (parameter is string str && int.TryParse(str, out int parsed))
        {
            SelectedTabIndex = Math.Clamp(parsed, 0, 5);
        }
    }

    [RelayCommand]
    public void ApplyPreset(string? preset)
    {
        if (string.IsNullOrWhiteSpace(preset))
        {
            return;
        }

        string[] parts = preset.Split(['x', 'X', '×'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 1 && int.TryParse(parts[0], out int squareSize) && squareSize is >= 1 and <= 4096)
        {
            DefaultCanvasWidth = squareSize;
            DefaultCanvasHeight = squareSize;
        }
        else if (parts.Length == 2 &&
                 int.TryParse(parts[0], out int width) &&
                 int.TryParse(parts[1], out int height) &&
                 width is >= 1 and <= 4096 &&
                 height is >= 1 and <= 4096)
        {
            DefaultCanvasWidth = width;
            DefaultCanvasHeight = height;
        }
    }

    [RelayCommand]
    public void ApplyCanvasPreset(CanvasPresetItem preset)
    {
        if (preset == null) return;
        DefaultCanvasWidth = preset.Width;
        DefaultCanvasHeight = preset.Height;
    }

    [RelayCommand(CanExecute = nameof(CanSaveAndApply))]
    public void SaveAndApply()
    {
        if (!CanSaveAndApply)
        {
            return;
        }

        var snapshot = CreateSnapshot();
        _appSettingsService.ApplySettings(snapshot);
        SettingsApplied?.Invoke(this, EventArgs.Empty);
        RequestClose?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    public void ResetToDefaults()
    {
        var defaultData = new AppSettingsData();
        LoadFromSettings(defaultData);
    }

    [RelayCommand]
    public void Cancel()
    {
        RequestClose?.Invoke(this, EventArgs.Empty);
    }
}
