using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PixelForge.App.Services;

namespace PixelForge.App.ViewModels;

/// <summary>
/// ViewModel managing OTA update checks, download progress, and banner state.
/// </summary>
public partial class UpdateViewModel : ViewModelBase
{
    private readonly IUpdateService _updateService;
    private bool _disposed;

    [ObservableProperty]
    private bool _isUpdateBannerVisible;

    [ObservableProperty]
    private string? _updateBannerMessage;

    [ObservableProperty]
    private string? _updateDownloadUrl;

    [ObservableProperty]
    private bool _isUpdating;

    [ObservableProperty]
    private double _updateProgress;

    [ObservableProperty]
    private string _updateStatusText = string.Empty;

    /// <summary>
    /// Gets the current application version string.
    /// </summary>
    public string CurrentVersion => _updateService.CurrentVersion;

    /// <summary>
    /// Occurs when an update operation requests a status message in the main status bar.
    /// </summary>
    public event EventHandler<string>? StatusRequested;

    public UpdateViewModel(IUpdateService updateService)
    {
        _updateService = updateService ?? throw new ArgumentNullException(nameof(updateService));
    }

    /// <summary>
    /// Checks for available updates and displays the update banner when a newer version exists.
    /// </summary>
    [RelayCommand]
    public async Task CheckForUpdatesAsync()
    {
        StatusRequested?.Invoke(this, "Проверка наличия обновлений...");

        try
        {
            var result = await _updateService.CheckForUpdatesAsync(silent: false);

            if (!result.Success)
            {
                StatusRequested?.Invoke(this, "Не удалось связаться с сервером обновлений. Проверьте подключение к сети.");
                return;
            }

            if (result.IsUpdateAvailable)
            {
                UpdateDownloadUrl = result.DownloadUrl;
                UpdateBannerMessage = $"Доступна новая версия v{result.LatestVersion}! {result.ReleaseNotes}";
                IsUpdateBannerVisible = true;
                StatusRequested?.Invoke(this, $"Доступно обновление: v{result.LatestVersion}");
            }
            else
            {
                StatusRequested?.Invoke(this, $"У вас установлена последняя версия (v{_updateService.CurrentVersion}). Обновления не требуются.");
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("UpdateViewModel", "Update check failed", ex);
            StatusRequested?.Invoke(this, Loc.Format("Error_OperationFailed", ex.Message));
        }
    }

    /// <summary>
    /// Downloads and installs the pending update with UI-safe progress updates.
    /// </summary>
    [RelayCommand]
    public async Task ApplyUpdateAsync()
    {
        if (IsUpdating || string.IsNullOrEmpty(UpdateDownloadUrl))
        {
            return;
        }

        IsUpdating = true;
        UpdateProgress = 0.0;
        UpdateStatusText = "Подготовка к автоматической установке...";

        try
        {
            var progress = new Progress<double>(p =>
            {
                UpdateProgress = p * 100.0;
                UpdateStatusText = $"Загрузка обновления: {(int)(p * 100)}%";
            });

            bool success = await _updateService.DownloadAndInstallUpdateAsync(UpdateDownloadUrl, progress);
            if (!success)
            {
                StatusRequested?.Invoke(this, "Не удалось автоматически установить обновление. Попробуйте скачать вручную.");
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("UpdateViewModel", "Update installation failed", ex);
            StatusRequested?.Invoke(this, Loc.Format("Error_OperationFailed", ex.Message));
        }
        finally
        {
            IsUpdating = false;
        }
    }

    /// <summary>
    /// Opens the update download page in the default browser and dismisses the banner.
    /// </summary>
    [RelayCommand]
    public void OpenUpdateDownloadPage()
    {
        if (!string.IsNullOrEmpty(UpdateDownloadUrl))
        {
            _updateService.OpenDownloadPage(UpdateDownloadUrl);
        }

        IsUpdateBannerVisible = false;
    }

    /// <summary>
    /// Dismisses the update notification banner.
    /// </summary>
    [RelayCommand]
    public void DismissUpdateBanner()
    {
        IsUpdateBannerVisible = false;
    }

    /// <summary>
    /// Runs a silent background update check on startup without throwing on network failures.
    /// </summary>
    public async Task RunInitialUpdateCheckAsync()
    {
        try
        {
            var result = await _updateService.CheckForUpdatesAsync(silent: true);
            if (result.Success && result.IsUpdateAvailable)
            {
                UpdateDownloadUrl = result.DownloadUrl;
                UpdateBannerMessage = $"Доступна новая версия v{result.LatestVersion}!";
                IsUpdateBannerVisible = true;
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogDebug("UpdateViewModel", $"Silent update check failed: {ex.Message}");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            _disposed = true;
            StatusRequested = null;
        }

        base.Dispose(disposing);
    }
}
