using System.Diagnostics;
using PixelForge.Core.Models;

namespace PixelForge.Core.Services;

/// <summary>
/// Background service that periodically saves project snapshots to AppData/PixelForge/autosave.pxproj.
/// </summary>
public class AutosaveService : IAutosaveService
{
    private static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(2);

    private readonly IProjectService _projectService;
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private readonly object _lifecycleLock = new();

    private Func<Project?>? _projectProvider;
    private CancellationTokenSource? _cts;
    private Task? _timerTask;
    private bool _disposed;

    public string AutosaveFilePath { get; }

    public bool IsRunning
    {
        get
        {
            lock (_lifecycleLock)
            {
                return _timerTask != null && !_timerTask.IsCompleted;
            }
        }
    }

    public bool HasEmergencyCopy => File.Exists(AutosaveFilePath);

    public event EventHandler<DateTime>? Autosaved;
    public event EventHandler<Exception>? AutosaveFailed;

    public AutosaveService(IProjectService projectService, string? customAutosavePath = null)
    {
        _projectService = projectService ?? throw new ArgumentNullException(nameof(projectService));

        if (!string.IsNullOrWhiteSpace(customAutosavePath))
        {
            AutosaveFilePath = customAutosavePath;
        }
        else
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            AutosaveFilePath = Path.Combine(appData, "PixelForge", "autosave.pxproj");
        }
    }

    public void Start(Func<Project?> projectProvider, TimeSpan? interval = null)
    {
        ArgumentNullException.ThrowIfNull(projectProvider);

        var period = interval ?? DefaultInterval;
        if (period <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(interval), "Interval must be greater than zero.");
        }

        CancellationTokenSource? previousCts;
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            previousCts = _cts;
            var cts = new CancellationTokenSource();
            _projectProvider = projectProvider;
            _cts = cts;
            _timerTask = RunPeriodicLoopAsync(period, cts);
        }

        CancelSafe(previousCts);
    }

    public void Stop()
    {
        CancellationTokenSource? ctsToCancel;
        lock (_lifecycleLock)
        {
            ctsToCancel = _cts;
            _cts = null;
            _timerTask = null;
            _projectProvider = null;
        }

        CancelSafe(ctsToCancel);
    }

    public async Task TriggerSaveAsync(CancellationToken cancellationToken = default)
    {
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }

        await SaveSnapshotAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Project?> LoadEmergencyCopyAsync(CancellationToken cancellationToken = default)
    {
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }

        if (!HasEmergencyCopy)
        {
            return null;
        }

        return await _projectService.LoadProjectAsync(AutosaveFilePath, cancellationToken).ConfigureAwait(false);
    }

    public void DeleteEmergencyCopy()
    {
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }

        if (File.Exists(AutosaveFilePath))
        {
            try
            {
                File.Delete(AutosaveFilePath);
            }
            catch (Exception ex)
            {
                AutosaveFailed?.Invoke(this, ex);
            }
        }
    }

    private async Task RunPeriodicLoopAsync(TimeSpan interval, CancellationTokenSource cts)
    {
        CancellationToken cancellationToken = cts.Token;
        try
        {
            using var timer = new PeriodicTimer(interval);
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    if (!await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                    {
                        break;
                    }

                    await SaveSnapshotAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    AutosaveFailed?.Invoke(this, ex);
                }
            }
        }
        finally
        {
            cts.Dispose();
        }
    }

    private async Task SaveSnapshotAsync(CancellationToken cancellationToken)
    {
        Func<Project?>? provider;
        lock (_lifecycleLock)
        {
            if (_disposed)
            {
                return;
            }
            provider = _projectProvider;
        }

        if (provider == null)
        {
            return;
        }

        Project? project;
        try
        {
            project = provider();
        }
        catch (Exception ex)
        {
            AutosaveFailed?.Invoke(this, ex);
            return;
        }

        if (project == null)
        {
            return;
        }

        bool entered;
        try
        {
            entered = await _saveLock.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        if (!entered)
        {
            var timeoutEx = new TimeoutException("Timed out waiting for the autosave lock.");
            Trace.TraceWarning(timeoutEx.Message);
            AutosaveFailed?.Invoke(this, timeoutEx);
            return;
        }

        try
        {
            await _projectService.SaveProjectAsync(project, AutosaveFilePath, cancellationToken).ConfigureAwait(false);
            Autosaved?.Invoke(this, DateTime.UtcNow);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AutosaveFailed?.Invoke(this, ex);
        }
        finally
        {
            try
            {
                _saveLock.Release();
            }
            catch (ObjectDisposedException)
            {
                // Ignore if disposed concurrently
            }
        }
    }

    private static void CancelSafe(CancellationTokenSource? cts)
    {
        if (cts == null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Loop already completed and disposed the CTS
        }
    }

    public void Dispose()
    {
        CancellationTokenSource? ctsToCancel;
        lock (_lifecycleLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ctsToCancel = _cts;
            _cts = null;
            _timerTask = null;
            _projectProvider = null;
        }

        CancelSafe(ctsToCancel);
        _saveLock.Dispose();
        GC.SuppressFinalize(this);
    }

    public async ValueTask DisposeAsync()
    {
        CancellationTokenSource? ctsToCancel;
        Task? taskToAwait;
        lock (_lifecycleLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ctsToCancel = _cts;
            taskToAwait = _timerTask;
            _cts = null;
            _timerTask = null;
            _projectProvider = null;
        }

        CancelSafe(ctsToCancel);

        if (taskToAwait != null)
        {
            try
            {
                await taskToAwait.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected when cancelled
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"Autosave background loop faulted during disposal: {ex.Message}");
            }
        }

        _saveLock.Dispose();
        GC.SuppressFinalize(this);
    }
}
