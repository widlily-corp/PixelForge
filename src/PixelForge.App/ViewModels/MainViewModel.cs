using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PixelForge.App.Services;
using PixelForge.Core.History;
using PixelForge.Core.Localization;
using PixelForge.Core.Models;
using PixelForge.Core.Services;

namespace PixelForge.App.ViewModels;

/// <summary>
/// Root ViewModel composing workspace sub-ViewModels and coordinators.
/// </summary>
public partial class MainViewModel : ViewModelBase
{
    private readonly IAutosaveService _autosaveService;
    private readonly UndoRedoService _undoRedoService;
    private readonly AppSettingsService _appSettingsService;
    private readonly IPlaybackService _playbackService;
    private bool _disposed;

    public ToolViewModel ToolViewModel { get; }
    public CanvasViewModel CanvasViewModel { get; }
    public LayerViewModel LayerViewModel { get; }
    public PaletteViewModel PaletteViewModel { get; }
    public HistoryViewModel HistoryViewModel { get; }
    public TimelineViewModel TimelineViewModel { get; }
    public ThemeService ThemeService { get; }

    public FileProjectCoordinator FileCoordinator { get; }
    public CanvasEffectsViewModel EffectsViewModel { get; }
    public UpdateViewModel UpdateViewModel { get; }

    public AppSettingsService AppSettingsService => _appSettingsService;

    public ObservableCollection<string> RecentProjects => FileCoordinator.RecentProjects;
    public bool HasRecentProjects => FileCoordinator.HasRecentProjects;
    public string? CurrentFilePath => FileCoordinator.CurrentFilePath;
    public bool IsDirty => FileCoordinator.IsDirty;
    public bool IsBusy => FileCoordinator.IsBusy;

    public bool IsTiledMode
    {
        get => EffectsViewModel.IsTiledMode;
        set => EffectsViewModel.IsTiledMode = value;
    }

    public bool IsUpdateBannerVisible => UpdateViewModel.IsUpdateBannerVisible;
    public string? UpdateBannerMessage => UpdateViewModel.UpdateBannerMessage;
    public bool IsUpdating => UpdateViewModel.IsUpdating;
    public double UpdateProgress => UpdateViewModel.UpdateProgress;
    public string UpdateStatusText => UpdateViewModel.UpdateStatusText;

    [ObservableProperty]
    private string _statusMessage = "Ready";

    public string Title
    {
        get
        {
            string fileName = string.IsNullOrEmpty(CurrentFilePath) ? Loc.Get("App_Untitled") : Path.GetFileName(CurrentFilePath);
            string dirtyMarker = IsDirty ? "*" : string.Empty;
            return $"PixelForge v{UpdateViewModel.CurrentVersion} — {fileName}{dirtyMarker}";
        }
    }

    // Forwarded coordinator/effect/update commands for concise XAML bindings
    public IAsyncRelayCommand CreateNewProjectCommand => FileCoordinator.CreateNewProjectCommand;
    public IAsyncRelayCommand OpenProjectCommand => FileCoordinator.OpenProjectCommand;
    public IAsyncRelayCommand OpenImageCommand => FileCoordinator.OpenImageCommand;
    public IAsyncRelayCommand ImportImageAsLayerCommand => FileCoordinator.ImportImageAsLayerCommand;
    public IAsyncRelayCommand ConvertReferenceToLayerCommand => FileCoordinator.ConvertReferenceToLayerCommand;
    public IAsyncRelayCommand<string> OpenRecentProjectCommand => FileCoordinator.OpenRecentProjectCommand;
    public IRelayCommand ClearRecentProjectsCommand => FileCoordinator.ClearRecentProjectsCommand;
    public IAsyncRelayCommand LoadReferenceImageCommand => FileCoordinator.LoadReferenceImageCommand;
    public IRelayCommand ClearReferenceImageCommand => FileCoordinator.ClearReferenceImageCommand;
    public IAsyncRelayCommand SaveProjectCommand => FileCoordinator.SaveProjectCommand;
    public IAsyncRelayCommand SaveProjectAsCommand => FileCoordinator.SaveProjectAsCommand;
    public IAsyncRelayCommand ExportPngCommand => FileCoordinator.ExportPngCommand;
    public IAsyncRelayCommand ExportBmpCommand => FileCoordinator.ExportBmpCommand;
    public IAsyncRelayCommand ExportGifCommand => FileCoordinator.ExportGifCommand;
    public IAsyncRelayCommand ExportSpritesheetCommand => FileCoordinator.ExportSpritesheetCommand;
    public IAsyncRelayCommand ExportPngSequenceCommand => FileCoordinator.ExportPngSequenceCommand;

    public IRelayCommand FlipActiveLayerHorizontalCommand => EffectsViewModel.FlipActiveLayerHorizontalCommand;
    public IRelayCommand FlipActiveLayerVerticalCommand => EffectsViewModel.FlipActiveLayerVerticalCommand;
    public IRelayCommand RotateActiveLayerCWCommand => EffectsViewModel.RotateActiveLayerCWCommand;
    public IRelayCommand RotateActiveLayerCCWCommand => EffectsViewModel.RotateActiveLayerCCWCommand;
    public IRelayCommand RotateActiveLayer180Command => EffectsViewModel.RotateActiveLayer180Command;
    public IRelayCommand FlipCanvasHorizontalCommand => EffectsViewModel.FlipCanvasHorizontalCommand;
    public IRelayCommand FlipCanvasVerticalCommand => EffectsViewModel.FlipCanvasVerticalCommand;
    public IRelayCommand RotateCanvasCWCommand => EffectsViewModel.RotateCanvasCWCommand;
    public IRelayCommand RotateCanvasCCWCommand => EffectsViewModel.RotateCanvasCCWCommand;
    public IRelayCommand RotateCanvas180Command => EffectsViewModel.RotateCanvas180Command;
    public IRelayCommand ClearActiveLayerCommand => EffectsViewModel.ClearActiveLayerCommand;
    public IAsyncRelayCommand CopyCommand => EffectsViewModel.CopyCommand;
    public IAsyncRelayCommand CutCommand => EffectsViewModel.CutCommand;
    public IAsyncRelayCommand PasteCommand => EffectsViewModel.PasteCommand;
    public IRelayCommand SelectAllCommand => EffectsViewModel.SelectAllCommand;
    public IRelayCommand DeselectCommand => EffectsViewModel.DeselectCommand;
    public IRelayCommand DeleteSelectionOrClearLayerCommand => EffectsViewModel.DeleteSelectionOrClearLayerCommand;
    public IRelayCommand ToggleTiledModeCommand => EffectsViewModel.ToggleTiledModeCommand;
    public IRelayCommand AddOutlineCommand => EffectsViewModel.AddOutlineCommand;
    public IRelayCommand AddShadowCommand => EffectsViewModel.AddShadowCommand;
    public IRelayCommand ReplaceColorCommand => EffectsViewModel.ReplaceColorCommand;

    public IAsyncRelayCommand CheckForUpdatesCommand => UpdateViewModel.CheckForUpdatesCommand;
    public IAsyncRelayCommand ApplyUpdateCommand => UpdateViewModel.ApplyUpdateCommand;
    public IRelayCommand OpenUpdateDownloadPageCommand => UpdateViewModel.OpenUpdateDownloadPageCommand;
    public IRelayCommand DismissUpdateBannerCommand => UpdateViewModel.DismissUpdateBannerCommand;

    /// <summary>
    /// Event triggered when opening the hotkeys cheat sheet dialog is requested.
    /// </summary>
    public event EventHandler? ShowHotkeysRequested;

    /// <summary>
    /// Event triggered when opening the color ramp generator dialog is requested.
    /// </summary>
    public event EventHandler? ShowColorRampRequested;

    /// <summary>
    /// Event triggered when opening the settings dialog is requested.
    /// </summary>
    public event EventHandler? ShowSettingsRequested;

    public MainViewModel(
        IProjectService projectService,
        IExportService exportService,
        IAutosaveService autosaveService,
        IFileDialogService fileDialogService,
        IClipboardService clipboardService,
        IUpdateService updateService,
        ThemeService themeService,
        UndoRedoService undoRedoService,
        AppSettingsService? appSettingsService = null,
        IPlaybackService? playbackService = null,
        IImageImportService? imageImportService = null)
    {
        ArgumentNullException.ThrowIfNull(projectService);
        ArgumentNullException.ThrowIfNull(exportService);
        _autosaveService = autosaveService ?? throw new ArgumentNullException(nameof(autosaveService));
        ArgumentNullException.ThrowIfNull(fileDialogService);
        ArgumentNullException.ThrowIfNull(clipboardService);
        ArgumentNullException.ThrowIfNull(updateService);
        ThemeService = themeService ?? throw new ArgumentNullException(nameof(themeService));
        _undoRedoService = undoRedoService ?? throw new ArgumentNullException(nameof(undoRedoService));
        _appSettingsService = appSettingsService ?? new AppSettingsService();
        _playbackService = playbackService ?? new PlaybackService();

        Loc.SetLanguage(_appSettingsService.Language);

        var canvas = new PixelCanvas(_appSettingsService.DefaultCanvasWidth, _appSettingsService.DefaultCanvasHeight);

        ToolViewModel = new ToolViewModel
        {
            BrushSize = _appSettingsService.DefaultBrushSize,
            StabilizerStrength = _appSettingsService.DefaultStabilizerStrength,
            IsPixelPerfect = _appSettingsService.DefaultPixelPerfect
        };

        CanvasViewModel = new CanvasViewModel(canvas)
        {
            ShowGrid = _appSettingsService.ShowPixelGrid,
            PixelGridMinZoom = (float)_appSettingsService.PixelGridMinZoom,
            CheckerSize = _appSettingsService.CheckerSize,
            ColorCheckerLight = _appSettingsService.ColorCheckerLight,
            ColorCheckerDark = _appSettingsService.ColorCheckerDark,
            TileGridWidth = _appSettingsService.TileGridWidth,
            TileGridHeight = _appSettingsService.TileGridHeight
        };

        _undoRedoService.MaxSteps = _appSettingsService.MaxUndoSteps;

        LayerViewModel = new LayerViewModel(canvas, _undoRedoService);
        PaletteViewModel = new PaletteViewModel();
        HistoryViewModel = new HistoryViewModel(_undoRedoService)
        {
            BeforeUndoRedo = () =>
            {
                if (ToolViewModel.TransformTool.ActiveSession != null && ToolViewModel.ToolContext != null)
                {
                    ToolViewModel.TransformTool.Cancel(ToolViewModel.ToolContext);
                }
            }
        };
        TimelineViewModel = new TimelineViewModel(CanvasViewModel, _playbackService, _undoRedoService, exportService, fileDialogService);
        EffectsViewModel = new CanvasEffectsViewModel(CanvasViewModel, LayerViewModel, PaletteViewModel, ToolViewModel, _undoRedoService, clipboardService);
        FileCoordinator = new FileProjectCoordinator(
            projectService,
            exportService,
            _autosaveService,
            fileDialogService,
            _appSettingsService,
            _undoRedoService,
            CanvasViewModel,
            LayerViewModel,
            PaletteViewModel,
            TimelineViewModel,
            ToolViewModel,
            EffectsViewModel,
            imageImportService);
        UpdateViewModel = new UpdateViewModel(updateService);

        TimelineViewModel.StatusRequested += OnSubViewModelStatusRequested;
        LayerViewModel.StatusRequested += OnSubViewModelStatusRequested;
        PaletteViewModel.StatusRequested += OnSubViewModelStatusRequested;
        EffectsViewModel.StatusRequested += OnSubViewModelStatusRequested;
        FileCoordinator.StatusRequested += OnSubViewModelStatusRequested;
        UpdateViewModel.StatusRequested += OnSubViewModelStatusRequested;

        FileCoordinator.PropertyChanged += OnFileCoordinatorPropertyChanged;
        EffectsViewModel.PropertyChanged += OnEffectsPropertyChanged;
        EffectsViewModel.CanvasMutated += OnEffectsCanvasMutated;
        UpdateViewModel.PropertyChanged += OnUpdatePropertyChanged;

        if (_appSettingsService.AutosaveEnabled)
        {
            _autosaveService.Start(GetProjectSnapshot, TimeSpan.FromMinutes(_appSettingsService.AutosaveIntervalMinutes));
        }

        if (_appSettingsService.CheckUpdatesOnStartup)
        {
            _ = UpdateViewModel.RunInitialUpdateCheckAsync();
        }
    }

    protected override void OnLanguageChanged(AppLanguage language)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(StatusMessage));
    }

    private void OnSubViewModelStatusRequested(object? sender, string message)
    {
        StatusMessage = message;
    }

    private void OnFileCoordinatorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(FileProjectCoordinator.CurrentFilePath):
                OnPropertyChanged(nameof(CurrentFilePath));
                OnPropertyChanged(nameof(Title));
                break;
            case nameof(FileProjectCoordinator.IsDirty):
                OnPropertyChanged(nameof(IsDirty));
                OnPropertyChanged(nameof(Title));
                break;
            case nameof(FileProjectCoordinator.IsBusy):
                OnPropertyChanged(nameof(IsBusy));
                break;
            case nameof(FileProjectCoordinator.HasRecentProjects):
                OnPropertyChanged(nameof(HasRecentProjects));
                break;
        }
    }

    private void OnEffectsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CanvasEffectsViewModel.IsTiledMode))
        {
            OnPropertyChanged(nameof(IsTiledMode));
        }
    }

    private void OnEffectsCanvasMutated(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Title));
    }

    private void OnUpdatePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(UpdateViewModel.IsUpdateBannerVisible):
                OnPropertyChanged(nameof(IsUpdateBannerVisible));
                break;
            case nameof(UpdateViewModel.UpdateBannerMessage):
                OnPropertyChanged(nameof(UpdateBannerMessage));
                break;
            case nameof(UpdateViewModel.IsUpdating):
                OnPropertyChanged(nameof(IsUpdating));
                break;
            case nameof(UpdateViewModel.UpdateProgress):
                OnPropertyChanged(nameof(UpdateProgress));
                break;
            case nameof(UpdateViewModel.UpdateStatusText):
                OnPropertyChanged(nameof(UpdateStatusText));
                break;
        }
    }

    public void UpdateRecentProjectsList() => FileCoordinator.UpdateRecentProjectsList();
    public Project GetProjectSnapshot() => FileCoordinator.GetProjectSnapshot();
    public void LoadProject(Project project, string? filePath = null) => FileCoordinator.LoadProject(project, filePath);
    public void NewProject(int width = 32, int height = 32) => FileCoordinator.NewProject(width, height);
    public Task<bool> ConfirmDiscardOrSaveAsync() => FileCoordinator.ConfirmDiscardOrSaveAsync();
    public Task OpenProjectAsync() => FileCoordinator.OpenProjectAsync();
    public Task OpenProjectFromFileAsync(string filePath) => FileCoordinator.OpenProjectFromFileAsync(filePath);
    public Task OpenImageAsync() => FileCoordinator.OpenImageAsync();
    public Task OpenImageFromFileAsync(string filePath) => FileCoordinator.OpenImageFromFileAsync(filePath);
    public Task OpenFileFromPathAsync(string filePath) => FileCoordinator.OpenFileFromPathAsync(filePath);
    public Task ImportImageAsLayerAsync() => FileCoordinator.ImportImageAsLayerAsync();
    public Task ImportImageAsLayerFromFileAsync(string filePath) => FileCoordinator.ImportImageAsLayerFromFileAsync(filePath);
    public Task ConvertReferenceToLayerAsync() => FileCoordinator.ConvertReferenceToLayerAsync();
    public Task OpenRecentProjectAsync(string filePath) => FileCoordinator.OpenRecentProjectAsync(filePath);
    public void ClearRecentProjects() => FileCoordinator.ClearRecentProjects();
    public Task LoadReferenceImageAsync() => FileCoordinator.LoadReferenceImageAsync();
    public void ClearReferenceImage() => FileCoordinator.ClearReferenceImage();
    public Task SaveProjectAsync() => FileCoordinator.SaveProjectAsync();
    public Task SaveProjectAsAsync() => FileCoordinator.SaveProjectAsAsync();
    public Task ExportPngAsync() => FileCoordinator.ExportPngAsync();
    public Task ExportBmpAsync() => FileCoordinator.ExportBmpAsync();
    public Task ExportGifAsync() => FileCoordinator.ExportGifAsync();
    public Task ExportSpritesheetAsync() => FileCoordinator.ExportSpritesheetAsync();
    public Task ExportPngSequenceAsync() => FileCoordinator.ExportPngSequenceAsync();

    public void ResizeCanvas(int newWidth, int newHeight, CanvasAnchor anchor = CanvasAnchor.Center, ResizeMode mode = ResizeMode.Anchor)
        => EffectsViewModel.ResizeCanvas(newWidth, newHeight, anchor, mode);

    public void FlipActiveLayerHorizontal() => EffectsViewModel.FlipActiveLayerHorizontal();
    public void FlipActiveLayerVertical() => EffectsViewModel.FlipActiveLayerVertical();
    public void FlipActiveLayer(FlipDirection direction) => EffectsViewModel.FlipActiveLayer(direction);
    public void RotateActiveLayerCW() => EffectsViewModel.RotateActiveLayerCW();
    public void RotateActiveLayerCCW() => EffectsViewModel.RotateActiveLayerCCW();
    public void RotateActiveLayer180() => EffectsViewModel.RotateActiveLayer180();
    public void RotateActiveLayer(RotationAngle angle) => EffectsViewModel.RotateActiveLayer(angle);
    public void FlipCanvasHorizontal() => EffectsViewModel.FlipCanvasHorizontal();
    public void FlipCanvasVertical() => EffectsViewModel.FlipCanvasVertical();
    public void FlipCanvas(FlipDirection direction) => EffectsViewModel.FlipCanvas(direction);
    public void RotateCanvasCW() => EffectsViewModel.RotateCanvasCW();
    public void RotateCanvasCCW() => EffectsViewModel.RotateCanvasCCW();
    public void RotateCanvas180() => EffectsViewModel.RotateCanvas180();
    public void RotateCanvas(RotationAngle angle) => EffectsViewModel.RotateCanvas(angle);
    public void ClearActiveLayer() => EffectsViewModel.ClearActiveLayer();
    public Task CopyAsync() => EffectsViewModel.CopyAsync();
    public Task CutAsync() => EffectsViewModel.CutAsync();
    public Task PasteAsync() => EffectsViewModel.PasteAsync();
    public void SelectAll() => EffectsViewModel.SelectAll();
    public void Deselect() => EffectsViewModel.Deselect();
    public void DeleteSelectionOrClearLayer() => EffectsViewModel.DeleteSelectionOrClearLayer();
    public void ToggleTiledMode() => EffectsViewModel.ToggleTiledMode();
    public void AddOutline() => EffectsViewModel.AddOutline();
    public void AddShadow() => EffectsViewModel.AddShadow();
    public void ReplaceColor() => EffectsViewModel.ReplaceColor();

    public Task CheckForUpdatesAsync() => UpdateViewModel.CheckForUpdatesAsync();
    public Task ApplyUpdateAsync() => UpdateViewModel.ApplyUpdateAsync();
    public void OpenUpdateDownloadPage() => UpdateViewModel.OpenUpdateDownloadPage();
    public void DismissUpdateBanner() => UpdateViewModel.DismissUpdateBanner();

    [RelayCommand]
    public void ToggleLanguage()
    {
        Loc.ToggleLanguage();
        _appSettingsService.Language = Loc.CurrentLanguage;
    }

    [RelayCommand]
    public void SetLanguage(AppLanguage language)
    {
        Loc.SetLanguage(language);
        _appSettingsService.Language = language;
    }

    [RelayCommand]
    public void RegisterFileAssociation()
    {
        try
        {
            if (FileAssociationService.RegisterAssociation())
            {
                StatusMessage = Loc.Get("Msg_AssociationDone");
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("MainViewModel", "File association registration failed", ex);
            StatusMessage = Loc.Format("Error_OperationFailed", ex.Message);
        }
    }

    /// <summary>
    /// Requests display of the hotkeys cheat sheet dialog.
    /// </summary>
    [RelayCommand]
    public void OpenHotkeysDialog()
    {
        ShowHotkeysRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Requests display of the color ramp generator dialog.
    /// </summary>
    [RelayCommand]
    public void OpenColorRampDialog()
    {
        ShowColorRampRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Requests display of the settings dialog.
    /// </summary>
    [RelayCommand]
    public void OpenSettings()
    {
        ShowSettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Applies updated configuration immediately to runtime subsystems and persists to disk.
    /// </summary>
    public void ApplySettings(AppSettingsData data)
    {
        _appSettingsService.ApplySettings(data);

        if (Loc.CurrentLanguage != _appSettingsService.Language)
        {
            SetLanguage(_appSettingsService.Language);
        }

        if (ThemeService.IsDarkTheme != _appSettingsService.IsDarkTheme)
        {
            ThemeService.SetTheme(_appSettingsService.IsDarkTheme);
        }

        CanvasViewModel.ShowGrid = _appSettingsService.ShowPixelGrid;
        CanvasViewModel.PixelGridMinZoom = (float)_appSettingsService.PixelGridMinZoom;
        CanvasViewModel.CheckerSize = _appSettingsService.CheckerSize;
        CanvasViewModel.ColorCheckerLight = _appSettingsService.ColorCheckerLight;
        CanvasViewModel.ColorCheckerDark = _appSettingsService.ColorCheckerDark;
        CanvasViewModel.TileGridWidth = _appSettingsService.TileGridWidth;
        CanvasViewModel.TileGridHeight = _appSettingsService.TileGridHeight;

        ToolViewModel.BrushSize = _appSettingsService.DefaultBrushSize;
        ToolViewModel.StabilizerStrength = _appSettingsService.DefaultStabilizerStrength;
        ToolViewModel.IsPixelPerfect = _appSettingsService.DefaultPixelPerfect;

        _undoRedoService.MaxSteps = _appSettingsService.MaxUndoSteps;

        if (_appSettingsService.AutosaveEnabled)
        {
            _autosaveService.Start(GetProjectSnapshot, TimeSpan.FromMinutes(_appSettingsService.AutosaveIntervalMinutes));
        }
        else
        {
            _autosaveService.Stop();
        }

        StatusMessage = Loc.Get("Msg_SettingsSaved");
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            _disposed = true;

            _autosaveService.Stop();

            TimelineViewModel.StatusRequested -= OnSubViewModelStatusRequested;
            LayerViewModel.StatusRequested -= OnSubViewModelStatusRequested;
            PaletteViewModel.StatusRequested -= OnSubViewModelStatusRequested;
            EffectsViewModel.StatusRequested -= OnSubViewModelStatusRequested;
            FileCoordinator.StatusRequested -= OnSubViewModelStatusRequested;
            UpdateViewModel.StatusRequested -= OnSubViewModelStatusRequested;

            FileCoordinator.PropertyChanged -= OnFileCoordinatorPropertyChanged;
            EffectsViewModel.PropertyChanged -= OnEffectsPropertyChanged;
            EffectsViewModel.CanvasMutated -= OnEffectsCanvasMutated;
            UpdateViewModel.PropertyChanged -= OnUpdatePropertyChanged;

            ShowHotkeysRequested = null;
            ShowColorRampRequested = null;
            ShowSettingsRequested = null;

            FileCoordinator.Dispose();
            EffectsViewModel.Dispose();
            UpdateViewModel.Dispose();
            TimelineViewModel.Dispose();
            HistoryViewModel.Dispose();
            PaletteViewModel.Dispose();
            LayerViewModel.Dispose();
            CanvasViewModel.Dispose();
            ToolViewModel.Dispose();
        }

        base.Dispose(disposing);
    }
}
