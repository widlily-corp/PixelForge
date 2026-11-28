using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PixelForge.App.Services;
using PixelForge.Core.History;
using PixelForge.Core.Models;
using PixelForge.Core.Palettes;
using PixelForge.Core.Services;
using SkiaSharp;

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
/// Identifies whether the active workspace was created/opened as a .pxproj project or directly from a raster image.
/// </summary>
public enum OpenedSourceKind
{
    NewOrProject,
    RasterImage
}

/// <summary>
/// Action chosen when importing an image as a layer whose dimensions exceed the current canvas bounds.
/// </summary>
public enum LayerOversizeAction
{
    ExpandCanvas,
    FitToCanvas,
    KeepOriginalBounds
}

/// <summary>
/// Reason why saving back to an opened raster image requires confirmation.
/// </summary>
public enum RasterSaveWarningReason
{
    MultiLayerOrAnimated,
    LossyFormat
}

/// <summary>
/// User resolution when smart Ctrl+S detects potential structure or quality loss on a raster image.
/// </summary>
public enum RasterSaveChoice
{
    SaveAsPxProj,
    FlattenAndOverwrite,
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
    private readonly IImageImportService _imageImportService;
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
    private OpenedSourceKind _openedSourceKind = OpenedSourceKind.NewOrProject;
    private string? _openedRasterExtension;
    private bool _disposed;

    public ObservableCollection<string> RecentProjects { get; } = new();

    public bool HasRecentProjects => RecentProjects.Count > 0;

    public OpenedSourceKind SourceKind => _openedSourceKind;

    public string? OpenedRasterExtension => _openedRasterExtension;

    public bool CanConvertReferenceToLayer => _canvasViewModel.ReferenceOverlay.HasImage;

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
    /// Optional UI callback invoked when opening or importing an image larger than 512 px to choose 1:1 or downscale.
    /// </summary>
    public Func<ImageMetadata, Task<ImageImportOptions?>>? ConfigureImageImportAsync { get; set; }

    /// <summary>
    /// Optional UI callback invoked when an imported layer image exceeds current canvas dimensions.
    /// </summary>
    public Func<int, int, int, int, Task<LayerOversizeAction?>>? ResolveOversizedLayerImportAsync { get; set; }

    /// <summary>
    /// Optional UI callback invoked when saving a raster image that uses lossy compression or has multiple layers/frames.
    /// </summary>
    public Func<RasterSaveWarningReason, string, Task<RasterSaveChoice>>? ConfirmRasterSaveAsync { get; set; }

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
        CanvasEffectsViewModel effectsViewModel,
        IImageImportService? imageImportService = null)
    {
        _projectService = projectService ?? throw new ArgumentNullException(nameof(projectService));
        _exportService = exportService ?? throw new ArgumentNullException(nameof(exportService));
        _imageImportService = imageImportService ?? new ImageImportService();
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
        _canvasViewModel.ReferenceOverlay.PropertyChanged += OnReferenceOverlayPropertyChanged;

        UpdateRecentProjectsList();
        MarkClean();
    }

    private void OnReferenceOverlayPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ReferenceImageOverlay.HasImage) or nameof(ReferenceImageOverlay.Bitmap))
        {
            OnPropertyChanged(nameof(CanConvertReferenceToLayer));
            ConvertReferenceToLayerCommand.NotifyCanExecuteChanged();
        }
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
        _openedSourceKind = OpenedSourceKind.NewOrProject;
        _openedRasterExtension = null;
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
        _openedSourceKind = OpenedSourceKind.NewOrProject;
        _openedRasterExtension = null;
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
        await OpenFileFromPathAsync(filePath);
    }

    /// <summary>
    /// Opens a file by automatically routing .pxproj projects and supported raster images (PNG, JPEG, BMP, WEBP).
    /// </summary>
    public async Task OpenFileFromPathAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return;
        }

        string ext = Path.GetExtension(filePath);
        if (string.Equals(ext, ".pxproj", StringComparison.OrdinalIgnoreCase))
        {
            await OpenProjectFromFileAsync(filePath);
        }
        else if (ImageImportService.IsSupportedImageExtension(ext))
        {
            await OpenImageFromFileAsync(filePath);
        }
        else
        {
            StatusRequested?.Invoke(this, Loc.Format("Error_UnsupportedFileFormat", Path.GetFileName(filePath)));
        }
    }

    [RelayCommand]
    public Task OpenImageAsync() => RunBusyAsync(async () =>
    {
        string? filePath = await _fileDialogService.ShowOpenImageDialogAsync(Loc["Dialog_OpenEditableImage"]);
        if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
        {
            return;
        }

        await OpenImageFromFileCoreAsync(filePath, confirmDiscardFirst: true);
    }, "Open image");

    public async Task OpenImageFromFileAsync(string filePath)
    {
        if (IsBusy || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return;
        }

        IsBusy = true;
        try
        {
            await OpenImageFromFileCoreAsync(filePath, confirmDiscardFirst: true);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("FileProjectCoordinator", $"Failed to open image: {filePath}", ex);
            StatusRequested?.Invoke(this, Loc.Format("Error_OperationFailed", ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public Task ImportImageAsLayerAsync() => RunBusyAsync(async () =>
    {
        string? filePath = await _fileDialogService.ShowOpenImageDialogAsync(Loc["Dialog_ImportLayer"]);
        if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
        {
            return;
        }

        await ImportImageAsLayerCoreAsync(filePath);
    }, "Import image as layer");

    public Task ImportImageAsLayerFromFileAsync(string filePath) => RunBusyAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return;
        }

        await ImportImageAsLayerCoreAsync(filePath);
    }, "Import image as layer");

    [RelayCommand(CanExecute = nameof(CanConvertReferenceToLayer))]
    public Task ConvertReferenceToLayerAsync() => RunBusyAsync(async () =>
    {
        var overlay = _canvasViewModel.ReferenceOverlay;
        var bitmap = overlay.Bitmap;
        if (bitmap == null || !overlay.HasImage)
        {
            return;
        }

        string ext = string.IsNullOrEmpty(overlay.FilePath)
            ? ".png"
            : Path.GetExtension(overlay.FilePath);
        var meta = new ImageMetadata(bitmap.Width, bitmap.Height, ext, bitmap.AlphaType != SKAlphaType.Opaque);
        var (proceed, options) = await ResolveImageImportOptionsAsync(meta);
        if (!proceed)
        {
            return;
        }

        var decoded = await Task.Run(() => _imageImportService.FromBitmap(bitmap, ext, options)).ConfigureAwait(true);
        string layerName = string.IsNullOrEmpty(overlay.FilePath)
            ? Loc["Layer_ReferenceDefaultName"]
            : Path.GetFileNameWithoutExtension(overlay.FilePath);

        if (await PlaceDecodedImageAsLayerAsync(decoded, layerName, Loc["Msg_ReferenceConvertedToLayer"]))
        {
            // Hide the reference overlay so it does not ghost over the crisp newly created editable pixel layer
            overlay.IsVisible = false;
        }
    }, "Convert reference to layer");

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

            if (_openedSourceKind == OpenedSourceKind.RasterImage)
            {
                return await SaveOpenedRasterImageAsync(CurrentFilePath);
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

    private async Task<bool> SaveOpenedRasterImageAsync(string filePath)
    {
        var canvas = _canvasViewModel.Canvas;
        string ext = string.IsNullOrEmpty(_openedRasterExtension)
            ? Path.GetExtension(filePath).ToLowerInvariant()
            : _openedRasterExtension.ToLowerInvariant();

        bool isMultiLayerOrAnimated = canvas.Layers.Count > 1 || canvas.Frames.Count > 1;
        bool isLossy = ext is ".jpg" or ".jpeg" or ".webp";

        if ((isMultiLayerOrAnimated || isLossy) && ConfirmRasterSaveAsync != null)
        {
            var reason = isMultiLayerOrAnimated
                ? RasterSaveWarningReason.MultiLayerOrAnimated
                : RasterSaveWarningReason.LossyFormat;

            var choice = await ConfirmRasterSaveAsync(reason, Path.GetFileName(filePath));
            switch (choice)
            {
                case RasterSaveChoice.Cancel:
                    return false;
                case RasterSaveChoice.SaveAsPxProj:
                    return await SaveProjectAsCoreAsync();
                case RasterSaveChoice.FlattenAndOverwrite:
                    break;
                default:
                    return false;
            }
        }

        await ExportCanvasToRasterPathAsync(canvas, filePath, ext);
        MarkClean();
        StatusRequested?.Invoke(this, Loc.Format("Msg_SavedImage", Path.GetFileName(filePath)));
        return true;
    }

    private Task ExportCanvasToRasterPathAsync(PixelCanvas canvas, string filePath, string ext)
    {
        return ext switch
        {
            ".png" => _exportService.ExportPngAsync(canvas, filePath, scale: 1),
            ".bmp" => _exportService.ExportBmpAsync(canvas, filePath, scale: 1),
            ".jpg" or ".jpeg" => _exportService.ExportJpegAsync(canvas, filePath, scale: 1),
            ".webp" => _exportService.ExportWebpAsync(canvas, filePath, scale: 1),
            _ => throw new NotSupportedException($"Saving raster format '{ext}' is not supported.")
        };
    }

    private async Task<bool> SaveProjectAsCoreAsync()
    {
        string defaultName;
        if (string.IsNullOrEmpty(CurrentFilePath))
        {
            defaultName = "untitled.pxproj";
        }
        else if (_openedSourceKind == OpenedSourceKind.RasterImage)
        {
            defaultName = Path.ChangeExtension(Path.GetFileName(CurrentFilePath), ".pxproj");
        }
        else
        {
            defaultName = Path.GetFileName(CurrentFilePath);
        }

        string? filePath = await _fileDialogService.ShowSaveProjectDialogAsync(defaultName);
        if (string.IsNullOrEmpty(filePath))
        {
            return false;
        }

        var project = GetProjectSnapshot();
        await _projectService.SaveProjectAsync(project, filePath);

        // Assign path and recent list only after disk write succeeds
        CurrentFilePath = filePath;
        _openedSourceKind = OpenedSourceKind.NewOrProject;
        _openedRasterExtension = null;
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

    private async Task OpenImageFromFileCoreAsync(string filePath, bool confirmDiscardFirst)
    {
        var meta = await _imageImportService.InspectImageAsync(filePath);
        var (proceed, options) = await ResolveImageImportOptionsAsync(meta);
        if (!proceed)
        {
            return;
        }

        if (confirmDiscardFirst && !await ConfirmDiscardOrSaveAsync())
        {
            return;
        }

        var decoded = await _imageImportService.LoadImageAsync(filePath, options);

        ResetTransientSession();

        var layer = new Layer("Background", decoded.Width, decoded.Height);
        layer.SetPixelsDirect(decoded.Pixels);
        var canvas = new PixelCanvas(decoded.Width, decoded.Height, new[] { layer }, layer);

        _canvasViewModel.SetCanvas(canvas);
        _layerViewModel.SetCanvas(canvas);
        _timelineViewModel.SetCanvas(canvas);

        LoadExtractedOrDefaultPalette(decoded.Pixels);

        ClearHistoryWithoutDirtying();
        CurrentFilePath = filePath;
        _openedSourceKind = OpenedSourceKind.RasterImage;
        _openedRasterExtension = meta.SourceExtension;
        MarkClean();

        _appSettingsService.AddRecentProject(filePath);
        UpdateRecentProjectsList();
        StatusRequested?.Invoke(this, Loc.Format("Msg_LoadedImage", Path.GetFileName(filePath), decoded.Width, decoded.Height));
    }

    private async Task ImportImageAsLayerCoreAsync(string filePath)
    {
        var meta = await _imageImportService.InspectImageAsync(filePath);
        var (proceed, options) = await ResolveImageImportOptionsAsync(meta);
        if (!proceed)
        {
            return;
        }

        var decoded = await _imageImportService.LoadImageAsync(filePath, options);
        string layerName = Path.GetFileNameWithoutExtension(filePath);
        if (string.IsNullOrWhiteSpace(layerName))
        {
            layerName = $"Layer {_canvasViewModel.Canvas.Layers.Count + 1}";
        }

        await PlaceDecodedImageAsLayerAsync(
            decoded,
            layerName,
            Loc.Format("Msg_ImportedLayer", Path.GetFileName(filePath), decoded.Width, decoded.Height));
    }

    private async Task<(bool Proceed, ImageImportOptions? Options)> ResolveImageImportOptionsAsync(ImageMetadata meta)
    {
        if (meta.Width <= ImageImportService.DirectOpenMaxDimension &&
            meta.Height <= ImageImportService.DirectOpenMaxDimension)
        {
            return (true, null);
        }

        if (ConfigureImageImportAsync != null)
        {
            var chosen = await ConfigureImageImportAsync(meta);
            return chosen == null ? (false, null) : (true, chosen);
        }

        if (meta.Width <= ImageImportService.MaxCanvasDimension &&
            meta.Height <= ImageImportService.MaxCanvasDimension)
        {
            return (true, null);
        }

        var (fitW, fitH) = ImageImportService.ComputeFitDimensions(
            meta.Width,
            meta.Height,
            ImageImportService.MaxCanvasDimension);
        return (true, new ImageImportOptions(fitW, fitH, ImageImportScaleMode.NearestNeighbor));
    }

    private async Task<bool> PlaceDecodedImageAsLayerAsync(DecodedImage decoded, string layerName, string statusMessage)
    {
        if (_toolViewModel.TransformTool.ActiveSession != null && _toolViewModel.ToolContext != null)
        {
            _toolViewModel.TransformTool.Commit(_toolViewModel.ToolContext);
        }

        var canvas = _canvasViewModel.Canvas;
        int targetCanvasW = canvas.Width;
        int targetCanvasH = canvas.Height;
        DecodedImage finalImage = decoded;
        IUndoableCommand? resizeCmd = null;

        if (decoded.Width > canvas.Width || decoded.Height > canvas.Height)
        {
            LayerOversizeAction? action = LayerOversizeAction.ExpandCanvas;
            if (ResolveOversizedLayerImportAsync != null)
            {
                action = await ResolveOversizedLayerImportAsync(canvas.Width, canvas.Height, decoded.Width, decoded.Height);
            }

            if (action == null)
            {
                return false;
            }

            if (action == LayerOversizeAction.ExpandCanvas)
            {
                targetCanvasW = Math.Clamp(Math.Max(canvas.Width, decoded.Width), 1, ImageImportService.MaxCanvasDimension);
                targetCanvasH = Math.Clamp(Math.Max(canvas.Height, decoded.Height), 1, ImageImportService.MaxCanvasDimension);

                if (targetCanvasW != canvas.Width || targetCanvasH != canvas.Height)
                {
                    resizeCmd = new ResizeCanvasCommand(
                        canvas,
                        targetCanvasW,
                        targetCanvasH,
                        CanvasAnchor.Center,
                        ResizeMode.Anchor,
                        () => _canvasViewModel.NotifyDimensionsChanged());
                }
            }
            else if (action == LayerOversizeAction.FitToCanvas)
            {
                double ratio = Math.Min((double)canvas.Width / decoded.Width, (double)canvas.Height / decoded.Height);
                int fitW = Math.Clamp((int)Math.Round(decoded.Width * ratio), 1, canvas.Width);
                int fitH = Math.Clamp((int)Math.Round(decoded.Height * ratio), 1, canvas.Height);
                finalImage = _imageImportService.ResizeDecodedImage(decoded, fitW, fitH, ImageImportScaleMode.NearestNeighbor);
            }
        }

        var importedLayer = new Layer(layerName, targetCanvasW, targetCanvasH);
        int left = (targetCanvasW - finalImage.Width) / 2;
        int top = (targetCanvasH - finalImage.Height) / 2;
        var floatingBounds = new SKRectI(left, top, left + finalImage.Width, top + finalImage.Height);

        var commands = new List<IUndoableCommand>(3);
        if (resizeCmd != null)
        {
            commands.Add(resizeCmd);
        }

        commands.Add(new AddLayerCommand(canvas, importedLayer, canvas.Layers.Count, statusMessage));
        commands.Add(new SetFloatingSelectionCommand(
            _canvasViewModel.Selection,
            floatingBounds,
            finalImage.Pixels,
            mask: null,
            description: statusMessage,
            onChanged: () => canvas.InvalidateComposite()));

        _undoRedoService.ExecuteCommand(new CompositeUndoableCommand(statusMessage, commands));

        if (_toolViewModel.ActiveTool != CanvasToolType.Transform)
        {
            _toolViewModel.ActiveTool = CanvasToolType.Transform;
        }
        else if (_toolViewModel.ToolContext != null)
        {
            _toolViewModel.TransformTool.InitializeSession(_toolViewModel.ToolContext);
        }

        StatusRequested?.Invoke(this, statusMessage);
        return true;
    }

    private void LoadExtractedOrDefaultPalette(PixelColor[] pixels)
    {
        const int maxExtractedPaletteSize = 64;
        var seen = new HashSet<uint>();
        var colors = new List<PixelColor>(maxExtractedPaletteSize);

        for (int i = 0; i < pixels.Length; i++)
        {
            var pixel = pixels[i];
            if (pixel.A == 0)
            {
                continue;
            }

            var opaque = new PixelColor(pixel.R, pixel.G, pixel.B, 255);
            if (seen.Add(opaque.ToArgb()))
            {
                if (colors.Count >= maxExtractedPaletteSize)
                {
                    _paletteViewModel.LoadPreset(PalettePresets.Default32);
                    return;
                }

                colors.Add(opaque);
            }
        }

        if (colors.Count == 0)
        {
            _paletteViewModel.LoadPreset(PalettePresets.Default32);
            return;
        }

        _paletteViewModel.LoadPreset(new Palette("Image Palette", colors));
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
            _canvasViewModel.ReferenceOverlay.PropertyChanged -= OnReferenceOverlayPropertyChanged;
            ConfirmUnsavedChangesAsync = null;
            ConfigureImageImportAsync = null;
            ResolveOversizedLayerImportAsync = null;
            ConfirmRasterSaveAsync = null;
            StatusRequested = null;
        }

        base.Dispose(disposing);
    }
}
