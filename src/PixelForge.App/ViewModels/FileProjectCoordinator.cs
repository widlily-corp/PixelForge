using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PixelForge.App.Services;
using PixelForge.Core.History;
using PixelForge.Core.Models;
using PixelForge.Core.Palettes;
using PixelForge.Core.Services;

namespace PixelForge.App.ViewModels;

/// <summary>
/// User choice returned when prompting to save unsaved project changes.
/// </summary>
public enum UnsavedChangesChoice
{
    Save,
    DontSave,
    Cancel
}

/// <summary>
/// Coordinates project lifecycle (new/open/save/recent), image/animation exports,
/// dirty-state undo baseline tracking, and async busy/re-entrancy guarding.
/// </summary>
public partial class FileProjectCoordinator : ViewModelBase
{
    private readonly IProjectService _projectService;
    private readonly IExportService _exportService;
    private readonly IAutosaveService _autosaveService;
    private readonly IFileDialogService _fileDialogService;
    private readonly AppSettingsService _appSettingsService;
    private readonly UndoRedoService _undoRedoService;
    private readonly CanvasViewModel _canvasViewModel;
    private readonly LayerViewModel _layerViewModel;
    private readonly PaletteViewModel _paletteViewModel;
    private readonly TimelineViewModel _timelineViewModel;
    private readonly ToolViewModel _toolViewModel;
    private readonly CanvasEffectsViewModel _effectsViewModel;

    private IUndoableCommand? _savedTopCommand;
    private IUndoableCommand? _firstCommandAfterZero;
    private bool _canReturnToCleanAtZero = true;
    private bool _suppressHistoryTracking;
    private bool _disposed;

    public ObservableCollection<string> RecentProjects { get; } = new();

    public bool HasRecentProjects => RecentProjects.Count > 0;

    [ObservableProperty]
    private string? _currentFilePath;

    [ObservableProperty]
    private bool _isDirty;

    [ObservableProperty]
    private bool _isBusy;

    public bool IsNotBusy => !IsBusy;

    /// <summary>
    /// Optional UI callback invoked when dirty changes exist before New/Open/Close.
    /// </summary>
    public Func<Task<UnsavedChangesChoice>>? ConfirmUnsavedChangesAsync { get; set; }

    /// <summary>
    /// Occurs when a file or export operation requests a status bar message.
    /// </summary>
    public event EventHandler<string>? StatusRequested;

    public FileProjectCoordinator(
        IProjectService projectService,
        IExportService exportService,
        IAutosaveService autosaveService,
        IFileDialogService fileDialogService,
        AppSettingsService appSettingsService,
        UndoRedoService undoRedoService,
        CanvasViewModel canvasViewModel,
        LayerViewModel layerViewModel,
        PaletteViewModel paletteViewModel,
        TimelineViewModel timelineViewModel,
        ToolViewModel toolViewModel,
        CanvasEffectsViewModel effectsViewModel)
    {
        _projectService = projectService ?? throw new ArgumentNullException(nameof(projectService));
        _exportService = exportService ?? throw new ArgumentNullException(nameof(exportService));
        _autosaveService = autosaveService ?? throw new ArgumentNullException(nameof(autosaveService));
        _fileDialogService = fileDialogService ?? throw new ArgumentNullException(nameof(fileDialogService));
        _appSettingsService = appSettingsService ?? throw new ArgumentNullException(nameof(appSettingsService));
        _undoRedoService = undoRedoService ?? throw new ArgumentNullException(nameof(undoRedoService));
        _canvasViewModel = canvasViewModel ?? throw new ArgumentNullException(nameof(canvasViewModel));
        _layerViewModel = layerViewModel ?? throw new ArgumentNullException(nameof(layerViewModel));
        _paletteViewModel = paletteViewModel ?? throw new ArgumentNullException(nameof(paletteViewModel));
        _timelineViewModel = timelineViewModel ?? throw new ArgumentNullException(nameof(timelineViewModel));
        _toolViewModel = toolViewModel ?? throw new ArgumentNullException(nameof(toolViewModel));
        _effectsViewModel = effectsViewModel ?? throw new ArgumentNullException(nameof(effectsViewModel));

        _undoRedoService.HistoryChanged += OnUndoHistoryChanged;
        _autosaveService.Autosaved += OnAutosaved;
        _autosaveService.AutosaveFailed += OnAutosaveFailed;

        UpdateRecentProjectsList();
        MarkClean();
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsNotBusy));
    }

    private void OnAutosaved(object? sender, DateTime timestamp)
    {
        StatusRequested?.Invoke(this, Loc.Format("Msg_Autosaved", timestamp));
    }

    private void OnAutosaveFailed(object? sender, Exception ex)
    {
        StatusRequested?.Invoke(this, Loc.Format("Msg_AutosaveError", ex.Message));
    }

    private void OnUndoHistoryChanged()
    {
        if (_suppressHistoryTracking)
        {
            return;
        }

        var stack = _undoRedoService.UndoStack;
        if (_canReturnToCleanAtZero)
        {
            if (stack.Count == 0)
            {
                _firstCommandAfterZero = null;
                IsDirty = false;
                return;
            }

            if (_firstCommandAfterZero == null && stack.Count == 1)
            {
                _firstCommandAfterZero = stack[0];
            }
            else if (_firstCommandAfterZero != null && !ReferenceEquals(stack[0], _firstCommandAfterZero))
            {
                _canReturnToCleanAtZero = false;
            }

            IsDirty = true;
            return;
        }

        if (_savedTopCommand != null)
        {
            var top = stack.Count > 0 ? stack[^1] : null;
            IsDirty = !ReferenceEquals(top, _savedTopCommand);
            return;
        }

        IsDirty = true;
    }

    /// <summary>
    /// Records the current undo stack head as the clean saved baseline and clears <see cref="IsDirty"/>.
    /// </summary>
    public void MarkClean()
    {
        var stack = _undoRedoService.UndoStack;
        if (stack.Count == 0)
        {
            _canReturnToCleanAtZero = true;
            _savedTopCommand = null;
            _firstCommandAfterZero = null;
        }
        else
        {
            _canReturnToCleanAtZero = false;
            _savedTopCommand = stack[^1];
            _firstCommandAfterZero = null;
        }

        IsDirty = false;
    }

    /// <summary>
    /// Refreshes the observable recent-projects collection from application settings.
    /// </summary>
    public void UpdateRecentProjectsList()
    {
        RecentProjects.Clear();
        foreach (var path in _appSettingsService.RecentProjects)
        {
            RecentProjects.Add(path);
        }

        OnPropertyChanged(nameof(HasRecentProjects));
    }

    /// <summary>
    /// Creates a serializable snapshot of the active canvas and palette.
    /// </summary>
    public Project GetProjectSnapshot()
    {
        return Project.FromCanvas(_canvasViewModel.Canvas, _paletteViewModel.Colors);
    }

    /// <summary>
    /// Prompts the user to save unsaved changes when <see cref="IsDirty"/> is true.
    /// Returns true if the caller may proceed with a destructive project transition or window close.
    /// </summary>
    public async Task<bool> ConfirmDiscardOrSaveAsync()
    {
        if (!IsDirty || ConfirmUnsavedChangesAsync == null)
        {
            return true;
        }

        var choice = await ConfirmUnsavedChangesAsync();
        return choice switch
        {
            UnsavedChangesChoice.Cancel => false,
            UnsavedChangesChoice.DontSave => true,
            UnsavedChangesChoice.Save => await SaveProjectInternalAsync(),
            _ => false
        };
    }

    /// <summary>
    /// Replaces the current workspace with a loaded <see cref="Project"/> and resets transient session state.
    /// </summary>
    public void LoadProject(Project project, string? filePath = null)
    {
        ArgumentNullException.ThrowIfNull(project);

        ResetTransientSession();

        var canvas = project.ToCanvas();
        _canvasViewModel.SetCanvas(canvas);
        _layerViewModel.SetCanvas(canvas);
        _timelineViewModel.SetCanvas(canvas);

        var colors = new List<PixelColor>();
        if (project.Palette != null)
        {
            foreach (var hex in project.Palette)
            {
                if (PixelColor.TryParse(hex, out var color))
                {
                    colors.Add(color);
                }
            }
        }

        _paletteViewModel.LoadPreset(new Palette("Project Palette", colors));

        ClearHistoryWithoutDirtying();
        CurrentFilePath = filePath;
        MarkClean();
        StatusRequested?.Invoke(this, Loc.Format("Msg_LoadedProject", Path.GetFileName(filePath ?? "project")));
    }

    /// <summary>
    /// Creates a blank project with the given dimensions and resets transient session state.
    /// </summary>
    public void NewProject(int width = 32, int height = 32)
    {
        ResetTransientSession();

        var canvas = new PixelCanvas(width, height);
        _canvasViewModel.SetCanvas(canvas);
        _layerViewModel.SetCanvas(canvas);
        _timelineViewModel.SetCanvas(canvas);
        _paletteViewModel.LoadPreset(PalettePresets.Default32);

        ClearHistoryWithoutDirtying();
        CurrentFilePath = null;
        MarkClean();
        StatusRequested?.Invoke(this, Loc.Format("Msg_NewCanvas", width, height));
    }

    [RelayCommand]
    public async Task CreateNewProjectAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (!await ConfirmDiscardOrSaveAsync())
        {
            return;
        }

        NewProject(_appSettingsService.DefaultCanvasWidth, _appSettingsService.DefaultCanvasHeight);
    }

    [RelayCommand]
    public async Task OpenProjectAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            string? filePath = await _fileDialogService.ShowOpenProjectDialogAsync();
            if (string.IsNullOrEmpty(filePath))
            {
                return;
            }

            if (!await ConfirmDiscardOrSaveAsync())
            {
                return;
            }

            await OpenProjectFromFileCoreAsync(filePath);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("FileProjectCoordinator", "Failed to open project", ex);
            StatusRequested?.Invoke(this, Loc.Format("Error_OperationFailed", ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task OpenProjectFromFileAsync(string filePath)
    {
        if (IsBusy || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return;
        }

        IsBusy = true;
        try
        {
            if (!await ConfirmDiscardOrSaveAsync())
            {
                return;
            }

            await OpenProjectFromFileCoreAsync(filePath);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("FileProjectCoordinator", $"Failed to open project: {filePath}", ex);
            StatusRequested?.Invoke(this, Loc.Format("Error_OperationFailed", ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task OpenRecentProjectAsync(string filePath)
    {
        await OpenProjectFromFileAsync(filePath);
    }

    [RelayCommand]
    public void ClearRecentProjects()
    {
        _appSettingsService.ClearRecentProjects();
        UpdateRecentProjectsList();
    }

    [RelayCommand]
    public async Task LoadReferenceImageAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var filePath = await _fileDialogService.ShowOpenImageDialogAsync();
            if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
            {
                _canvasViewModel.ReferenceOverlay.LoadFromFile(filePath);
                StatusRequested?.Invoke(this, Loc.Format("Msg_ReferenceLoaded", Path.GetFileName(filePath)));
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("FileProjectCoordinator", "Failed to load reference image", ex);
            StatusRequested?.Invoke(this, Loc.Format("Error_OperationFailed", ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void ClearReferenceImage()
    {
        _canvasViewModel.ReferenceOverlay.Clear();
        StatusRequested?.Invoke(this, Loc.Get("Msg_ReferenceCleared"));
    }

    [RelayCommand]
    public async Task SaveProjectAsync()
    {
        if (IsBusy)
        {
            return;
        }

        await SaveProjectInternalAsync();
    }

    [RelayCommand]
    public async Task SaveProjectAsAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await SaveProjectAsCoreAsync();
        }
        catch (Exception ex)
        {
            AppLogger.LogError("FileProjectCoordinator", "Failed to save project as", ex);
            StatusRequested?.Invoke(this, Loc.Format("Error_OperationFailed", ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public Task ExportPngAsync() => RunBusyAsync(async () =>
    {
        string? filePath = await _fileDialogService.ShowExportImageDialogAsync("png", "art.png");
        if (string.IsNullOrEmpty(filePath))
        {
            return;
        }

        await _exportService.ExportPngAsync(_canvasViewModel.Canvas, filePath, scale: 1);
        StatusRequested?.Invoke(this, $"Exported PNG to {Path.GetFileName(filePath)}");
    }, "Export PNG");

    [RelayCommand]
    public Task ExportBmpAsync() => RunBusyAsync(async () =>
    {
        string? filePath = await _fileDialogService.ShowExportImageDialogAsync("bmp", "art.bmp");
        if (string.IsNullOrEmpty(filePath))
        {
            return;
        }

        await _exportService.ExportBmpAsync(_canvasViewModel.Canvas, filePath, scale: 1);
        StatusRequested?.Invoke(this, $"Exported BMP to {Path.GetFileName(filePath)}");
    }, "Export BMP");

    [RelayCommand]
    public Task ExportGifAsync() => RunBusyAsync(async () =>
    {
        string defaultName = string.IsNullOrEmpty(CurrentFilePath)
            ? "animation.gif"
            : Path.ChangeExtension(Path.GetFileName(CurrentFilePath), ".gif");
        string? filePath = await _fileDialogService.ShowExportImageDialogAsync("gif", defaultName);
        if (string.IsNullOrEmpty(filePath))
        {
            return;
        }

        await _exportService.ExportGifAsync(_canvasViewModel.Canvas, filePath, scale: 1);
        StatusRequested?.Invoke(this, $"Exported Animated GIF to {Path.GetFileName(filePath)}");
    }, "Export GIF");

    [RelayCommand]
    public Task ExportSpritesheetAsync() => RunBusyAsync(async () =>
    {
        string defaultName = string.IsNullOrEmpty(CurrentFilePath)
            ? "spritesheet.png"
            : Path.ChangeExtension(Path.GetFileName(CurrentFilePath), "_sheet.png");
        string? imagePath = await _fileDialogService.ShowExportImageDialogAsync("png", defaultName);
        if (string.IsNullOrEmpty(imagePath))
        {
            return;
        }

        string jsonPath = Path.ChangeExtension(imagePath, ".json");
        var settings = new SpritesheetSettings { LayoutMode = SpritesheetLayoutMode.Grid, Scale = 1 };
        await _exportService.ExportSpritesheetAsync(_canvasViewModel.Canvas, imagePath, jsonPath, settings);
        StatusRequested?.Invoke(this, $"Exported Spritesheet to {Path.GetFileName(imagePath)}");
    }, "Export Spritesheet");

    [RelayCommand]
    public Task ExportPngSequenceAsync() => RunBusyAsync(async () =>
    {
        string? folderPath = await _fileDialogService.ShowExportFolderDialogAsync(Loc["Dialog_ExportPngSequence"]);
        if (string.IsNullOrEmpty(folderPath))
        {
            return;
        }

        string prefix = string.IsNullOrEmpty(CurrentFilePath) ? "frame" : Path.GetFileNameWithoutExtension(CurrentFilePath);
        await _exportService.ExportPngSequenceAsync(_canvasViewModel.Canvas, folderPath, prefix, scale: 1);
        StatusRequested?.Invoke(this, $"Exported PNG Sequence to {Path.GetFileName(folderPath)}");
    }, "Export PNG Sequence");

    private async Task<bool> SaveProjectInternalAsync()
    {
        bool wasAlreadyBusy = IsBusy;
        if (!wasAlreadyBusy)
        {
            IsBusy = true;
        }

        try
        {
            if (string.IsNullOrEmpty(CurrentFilePath))
            {
                return await SaveProjectAsCoreAsync();
            }

            var project = GetProjectSnapshot();
            await _projectService.SaveProjectAsync(project, CurrentFilePath);
            MarkClean();
            StatusRequested?.Invoke(this, Loc.Format("Msg_SavedProject", Path.GetFileName(CurrentFilePath)));
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.LogError("FileProjectCoordinator", "Failed to save project", ex);
            StatusRequested?.Invoke(this, Loc.Format("Error_OperationFailed", ex.Message));
            return false;
        }
        finally
        {
            if (!wasAlreadyBusy)
            {
                IsBusy = false;
            }
        }
    }

    private async Task<bool> SaveProjectAsCoreAsync()
    {
        string defaultName = string.IsNullOrEmpty(CurrentFilePath) ? "untitled.pxproj" : Path.GetFileName(CurrentFilePath);
        string? filePath = await _fileDialogService.ShowSaveProjectDialogAsync(defaultName);
        if (string.IsNullOrEmpty(filePath))
        {
            return false;
        }

        var project = GetProjectSnapshot();
        await _projectService.SaveProjectAsync(project, filePath);

        // Assign path and recent list only after disk write succeeds
        CurrentFilePath = filePath;
        _appSettingsService.AddRecentProject(filePath);
        UpdateRecentProjectsList();
        MarkClean();
        StatusRequested?.Invoke(this, Loc.Format("Msg_SavedProject", Path.GetFileName(filePath)));
        return true;
    }

    private async Task OpenProjectFromFileCoreAsync(string filePath)
    {
        var project = await _projectService.LoadProjectAsync(filePath);
        LoadProject(project, filePath);
        _appSettingsService.AddRecentProject(filePath);
        UpdateRecentProjectsList();
    }

    private async Task RunBusyAsync(Func<Task> action, string operationName)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            AppLogger.LogError("FileProjectCoordinator", $"{operationName} failed", ex);
            StatusRequested?.Invoke(this, Loc.Format("Error_OperationFailed", ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ResetTransientSession()
    {
        if (_toolViewModel.TransformTool.ActiveSession != null && _toolViewModel.ToolContext != null)
        {
            _toolViewModel.TransformTool.Cancel(_toolViewModel.ToolContext);
        }

        _effectsViewModel.ResetSessionState();
        _canvasViewModel.ReferenceOverlay.Clear();
        _canvasViewModel.ReferenceOverlay.IsVisible = true;
        _canvasViewModel.ReferenceOverlay.Opacity = 0.5f;
    }

    private void ClearHistoryWithoutDirtying()
    {
        _suppressHistoryTracking = true;
        try
        {
            _undoRedoService.Clear();
        }
        finally
        {
            _suppressHistoryTracking = false;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            _disposed = true;
            _undoRedoService.HistoryChanged -= OnUndoHistoryChanged;
            _autosaveService.Autosaved -= OnAutosaved;
            _autosaveService.AutosaveFailed -= OnAutosaveFailed;
            ConfirmUnsavedChangesAsync = null;
            StatusRequested = null;
        }

        base.Dispose(disposing);
    }
}
