using System.Diagnostics;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using PixelForge.App.Controls;
using PixelForge.App.ViewModels;
using PixelForge.App.Views;
using PixelForge.Core.History;
using PixelForge.Core.Localization;
using PixelForge.Core.Services;

namespace PixelForge.App.Services;

/// <summary>
/// Orchestrates the asynchronous, multi-stage application bootstrapping process:
/// expands and locks RAM working set, pre-JITs hot paths, pre-warms Avalonia UI and Skia surfaces,
/// and transitions from SplashWindow to MainWindow at native hardware speed.
/// </summary>
public class AppBootstrapper
{
    private readonly Action<PreloadProgress>? _onProgress;

    public AppBootstrapper(Action<PreloadProgress>? onProgress = null)
    {
        _onProgress = onProgress;
    }

    /// <summary>
    /// Executes the full bootstrap sequence and constructs the prepared MainWindow.
    /// </summary>
    public async Task<MainWindow> BootstrapAsync(CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        AppLogger.LogInfo("Bootstrap", "Starting Core subsystem preloading.");

        void Report(int percent, string stage, string detail)
        {
            _onProgress?.Invoke(new PreloadProgress(percent, stage, detail));
            AppLogger.LogDebug("Bootstrap", $"[{percent}%] {stage}: {detail}");
        }

        var loc = LocalizationService.Instance;

        // Stage 1-2: Working Set expansion, memory preloading, core Pre-JIT, and Skia warmup (10% -> 55%)
        Report(10, loc.Get("Splash_StageRam"), loc.Get("Splash_StageRamDetail"));

        var preloadProgress = new SynchronousProgress<PreloadProgress>(p =>
        {
            int mappedPercent = 10 + (int)Math.Round(Math.Clamp(p.Percentage, 0, 100) * 0.45);
            if (p.Percentage < 25)
            {
                Report(mappedPercent, loc.Get("Splash_StageRam"), loc.Get("Splash_StageRamDetail"));
            }
            else if (p.Percentage < 50)
            {
                Report(mappedPercent, loc.Get("Splash_StageLock"), loc.Get("Splash_StageLockDetail"));
            }
            else if (p.Percentage < 75)
            {
                Report(mappedPercent, loc.Get("Splash_StageJit"), loc.Get("Splash_StageJitDetail"));
            }
            else
            {
                Report(mappedPercent, loc.Get("Splash_StageSkia"), loc.Get("Splash_StageSkiaDetail"));
            }
        });

        await MemoryPreloadService.Instance.PreloadAsync(preloadProgress, cancellationToken).ConfigureAwait(false);
        AppLogger.LogInfo("Bootstrap", "Core memory preloading complete.");

        // Stage 3: Pre-JIT Compiling App Hot Paths (60%)
        Report(60, loc.Get("Splash_StageJit"), loc.Get("Splash_StageJitDetail"));
        PreJitAppTypes();
        AppLogger.LogInfo("Bootstrap", "App types Pre-JIT complete.");

        // Stage 4: Building Service Matrix & DI Container (75%)
        Report(75, loc.Get("Splash_StageServices"), loc.Get("Splash_StageServicesDetail"));
        var services = new ServiceCollection();
        ConfigureServices(services);
        var serviceProvider = services.BuildServiceProvider();
        App.Services = serviceProvider;
        AppLogger.LogInfo("Bootstrap", "Dependency Injection container built.");

        // Stage 5: Preparing Studio Workspace & MainWindow (88%)
        Report(88, loc.Get("Splash_StageStudio"), loc.Get("Splash_StageStudioDetail"));
        MainWindow? mainWindow = null;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            AppLogger.LogInfo("Bootstrap", "Resolving MainViewModel from DI...");
            var mainVm = serviceProvider.GetRequiredService<MainViewModel>();
            AppLogger.LogInfo("Bootstrap", "Instantiating MainWindow...");
            mainWindow = new MainWindow
            {
                DataContext = mainVm
            };
            AppLogger.LogInfo("Bootstrap", "MainWindow instantiated successfully.");
        });

        // Finalizing & Ready (98% -> 100%)
        Report(
            98,
            GetLocalizedOrFallback(loc, "Splash_StageFinish", "Finalizing Studio Workspace"),
            GetLocalizedOrFallback(loc, "Splash_StageFinishDetail", "Preparing GPU render target and layer composite..."));

        Report(
            100,
            GetLocalizedOrFallback(loc, "Splash_Ready", "Ready to Create"),
            GetLocalizedOrFallback(loc, "Splash_ReadyDetail", "PixelForge Studio ready."));

        AppLogger.LogInfo("Bootstrap", $"BootstrapAsync completed successfully in {sw.ElapsedMilliseconds} ms.");
        return mainWindow!;
    }

    private static string GetLocalizedOrFallback(LocalizationService loc, string key, string fallback)
    {
        string value = loc.Get(key);
        return string.IsNullOrEmpty(value) || string.Equals(value, key, StringComparison.Ordinal)
            ? fallback
            : value;
    }

    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }

    private static void PreJitAppTypes()
    {
        Type[] appTypes =
        [
            typeof(PixelCanvasControl),
            typeof(MainViewModel),
            typeof(CanvasViewModel),
            typeof(ToolViewModel),
            typeof(LayerViewModel),
            typeof(PaletteViewModel),
            typeof(HistoryViewModel),
            typeof(ThemeService),
            typeof(UpdateService),
            typeof(ClipboardService),
            typeof(FileDialogService),
            typeof(MainWindow),
            typeof(LivePreviewControl),
            typeof(PlaybackService),
            typeof(AnimationPreviewViewModel),
            typeof(AnimationPreviewWindow)
        ];

        foreach (var type in appTypes)
        {
            MemoryPreloadService.PreJitType(type);
        }
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<IProjectService, ProjectService>();
        services.AddSingleton<IExportService, ExportService>();
        services.AddSingleton<IImageImportService, ImageImportService>();
        services.AddSingleton<IAutosaveService, AutosaveService>();
        services.AddSingleton<IFileDialogService, FileDialogService>();
        services.AddSingleton<IClipboardService, ClipboardService>();
        services.AddSingleton<IUpdateService, UpdateService>();
        services.AddSingleton<IPlaybackService, PlaybackService>();
        services.AddSingleton<IMemoryPreloadService>(_ => MemoryPreloadService.Instance);
        services.AddSingleton<ICrashReportService>(_ => CrashReportService.Instance);
        services.AddSingleton<ThemeService>();
        services.AddSingleton<UndoRedoService>();
        services.AddSingleton<AppSettingsService>();
        services.AddSingleton(_ => LocalizationService.Instance);
        services.AddSingleton<MainViewModel>();
    }
}
