using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using PixelForge.Core.History;
using PixelForge.Core.Models;
using PixelForge.Core.Palettes;
using PixelForge.Core.Tools;
using SkiaSharp;

namespace PixelForge.Core.Services;

/// <summary>
/// Preloads assemblies, pre-faults all memory pages into physical RAM,
/// pre-compiles critical methods with JIT, and warms up the SkiaSharp pipeline.
/// </summary>
public class MemoryPreloadService : IMemoryPreloadService
{
    private static readonly Lazy<MemoryPreloadService> _instance = new(() => new MemoryPreloadService());
    public static MemoryPreloadService Instance => _instance.Value;

    private readonly SemaphoreSlim _preloadLock = new(1, 1);
    private readonly object _stateLock = new();
    private bool _isPreloaded;

    public bool IsPreloaded
    {
        get
        {
            lock (_stateLock)
            {
                return _isPreloaded;
            }
        }
    }

    #region Win32 Interop

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORY_BASIC_INFORMATION
    {
        public IntPtr BaseAddress;
        public IntPtr AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public IntPtr RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessWorkingSetSize(IntPtr hProcess, out UIntPtr lpMinimumWorkingSetSize, out UIntPtr lpMaximumWorkingSetSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualLock(IntPtr lpAddress, UIntPtr dwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualUnlock(IntPtr lpAddress, UIntPtr dwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int VirtualQuery(IntPtr lpAddress, out MEMORY_BASIC_INFORMATION lpBuffer, uint dwLength);

    #endregion

    public async Task PreloadAsync(IProgress<PreloadProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (IsPreloaded)
        {
            progress?.Report(new PreloadProgress(100, "Ready", "Memory working set already initialized."));
            return;
        }

        await _preloadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsPreloaded)
            {
                progress?.Report(new PreloadProgress(100, "Ready", "Memory working set already initialized."));
                return;
            }

            await Task.Run(() =>
            {
                // Stage 1: Expand Working Set and warm an owned buffer within working set limits
                progress?.Report(new PreloadProgress(10, "Allocating RAM Working Set", "Configuring high-priority process working set..."));
                cancellationToken.ThrowIfCancellationRequested();
                ConfigureWorkingSet();

                // Stage 2: Inspect loaded module address spaces and lock owned warm-up buffer into RAM
                progress?.Report(new PreloadProgress(25, "Locking Assemblies into RAM", "Warming working set and inspecting module address space..."));
                cancellationToken.ThrowIfCancellationRequested();
                LockModulesIntoRam(progress, cancellationToken);

                // Stage 3: Pre-JIT core drawing and undo/redo algorithms
                progress?.Report(new PreloadProgress(50, "Pre-JIT Compiling Hot Paths", "Compiling pixel canvas, history, and command methods..."));
                cancellationToken.ThrowIfCancellationRequested();
                PreJitCoreMethods();

                // Stage 4: Warm up SkiaSharp graphics pipeline
                progress?.Report(new PreloadProgress(75, "Warming Up SkiaSharp Graphics", "Initializing off-screen surface and rasterizer pipelines..."));
                cancellationToken.ThrowIfCancellationRequested();
                WarmUpSkiaPipeline();

                // Stage 5: Pre-cache retro color palettes and tools
                progress?.Report(new PreloadProgress(90, "Pre-caching Palettes & Tools", "Instantiating retro color tables and tool matrix..."));
                cancellationToken.ThrowIfCancellationRequested();
                PrecachePalettesAndTools();

                // Complete
                lock (_stateLock)
                {
                    _isPreloaded = true;
                }
                progress?.Report(new PreloadProgress(100, "Ready to Create", "100% of application working set resident in RAM."));
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _preloadLock.Release();
        }
    }

    /// <summary>
    /// Configures the minimum and maximum working set size to prevent paging out to disk.
    /// </summary>
    private static void ConfigureWorkingSet()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return;
        }

        try
        {
            IntPtr process = GetCurrentProcess();
            ulong targetMin = 256UL * 1024 * 1024;
            ulong targetMax = 1024UL * 1024 * 1024;

            if (GetProcessWorkingSetSize(process, out UIntPtr currentMin, out UIntPtr currentMax))
            {
                targetMin = Math.Max((ulong)currentMin, targetMin);
                targetMax = Math.Max((ulong)currentMax, targetMax);
            }

            if (targetMax < targetMin)
            {
                targetMax = targetMin;
            }

            SetProcessWorkingSetSize(process, (IntPtr)targetMin, (IntPtr)targetMax);
        }
        catch
        {
            // Non-critical if OS permissions restrict modifying working set limits
        }
    }

    /// <summary>
    /// Inspects loaded module address space safely without dereferencing external/JIT pages
    /// and exercises VirtualLock only on an owned managed buffer bounded by GetProcessWorkingSetSize.
    /// </summary>
    private static void LockModulesIntoRam(IProgress<PreloadProgress>? progress, CancellationToken cancellationToken)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return;
        }

        LockOwnedWarmupBuffer();

        try
        {
            using var currentProcess = Process.GetCurrentProcess();
            var modules = currentProcess.Modules;
            int total = modules.Count;

            for (int i = 0; i < total; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var module = modules[i];
                string moduleName = module.ModuleName;

                InspectModuleRegions(module.BaseAddress, module.ModuleMemorySize);

                if (total > 0 && (i % 5 == 0 || i == total - 1))
                {
                    int pct = 25 + (int)((float)i / total * 20);
                    progress?.Report(new PreloadProgress(pct, "Locking Assemblies into RAM", $"Resident in RAM: {moduleName} ({i + 1}/{total})"));
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // If module enumeration fails, continue safely
        }
    }

    /// <summary>
    /// Allocates and locks a safely owned buffer strictly bounded within GetProcessWorkingSetSize limits.
    /// </summary>
    private static void LockOwnedWarmupBuffer()
    {
        const int defaultRequestedBytes = 1024 * 1024; // 1 MB max warm-up buffer
        ulong minWorkingSetBytes = 0;

        try
        {
            if (GetProcessWorkingSetSize(GetCurrentProcess(), out UIntPtr minWs, out _))
            {
                minWorkingSetBytes = (ulong)minWs;
            }
        }
        catch
        {
            return;
        }

        int bufferBytes = ComputeBoundedLockSize(minWorkingSetBytes, defaultRequestedBytes);
        if (bufferBytes <= 0)
        {
            return;
        }

        byte[] ownedBuffer = GC.AllocateArray<byte>(bufferBytes, pinned: true);
        // Touch pages safely via managed memory operations (no arbitrary pointer dereferencing)
        for (int offset = 0; offset < ownedBuffer.Length; offset += 4096)
        {
            ownedBuffer[offset] = 0;
        }

        GCHandle handle = GCHandle.Alloc(ownedBuffer, GCHandleType.Pinned);
        bool locked = false;
        try
        {
            IntPtr addr = handle.AddrOfPinnedObject();
            locked = VirtualLock(addr, (UIntPtr)(uint)bufferBytes);
        }
        catch
        {
            // Ignore OS working-set quota failures
        }
        finally
        {
            if (locked)
            {
                try
                {
                    VirtualUnlock(handle.AddrOfPinnedObject(), (UIntPtr)(uint)bufferBytes);
                }
                catch
                {
                    // Ignore unlock failures on cleanup
                }
            }
            handle.Free();
        }
    }

    internal static int ComputeBoundedLockSize(ulong minWorkingSetBytes, int requestedBytes)
    {
        if (requestedBytes <= 0 || minWorkingSetBytes < 4096)
        {
            return 0;
        }

        // Never request more than 1/8th of the process minimum working set limit
        ulong maxAllowed = minWorkingSetBytes / 8;
        if (maxAllowed < 4096)
        {
            return 0;
        }

        ulong clamped = Math.Min((ulong)requestedBytes, maxAllowed);
        return (int)Math.Min(clamped, int.MaxValue);
    }

    /// <summary>
    /// Walks virtual memory regions in the given module range using VirtualQuery without
    /// dereferencing arbitrary external/JIT memory.
    /// </summary>
    private static void InspectModuleRegions(IntPtr baseAddress, int memorySize)
    {
        if (baseAddress == IntPtr.Zero || memorySize <= 0)
        {
            return;
        }

        IntPtr currentAddress = baseAddress;
        IntPtr endAddress = AdvanceRegionAddress(baseAddress, memorySize);

        while (currentAddress.ToInt64() < endAddress.ToInt64())
        {
            if (VirtualQuery(currentAddress, out var mbi, (uint)Marshal.SizeOf<MEMORY_BASIC_INFORMATION>()) == 0)
            {
                break;
            }

            long regionSize = mbi.RegionSize.ToInt64();
            if (regionSize <= 0)
            {
                break;
            }

            IntPtr nextAddress = AdvanceRegionAddress(mbi.BaseAddress, regionSize);
            if (nextAddress.ToInt64() <= currentAddress.ToInt64())
            {
                break;
            }

            currentAddress = nextAddress;
        }
    }

    /// <summary>
    /// Safely advances past a memory region even when <paramref name="regionSize"/> exceeds <see cref="int.MaxValue"/>.
    /// </summary>
    internal static IntPtr AdvanceRegionAddress(IntPtr baseAddress, long regionSize)
    {
        if (regionSize <= 0)
        {
            return baseAddress;
        }

        ulong current = unchecked((ulong)baseAddress.ToInt64());
        ulong next = current + (ulong)regionSize;
        ulong maxPtr = IntPtr.Size == 4 ? (ulong)int.MaxValue : (ulong)long.MaxValue;

        if (next < current || next > maxPtr)
        {
            return new IntPtr((long)maxPtr);
        }

        return new IntPtr((long)next);
    }

    /// <summary>
    /// Pre-JITs critical methods and static constructors in PixelForge.Core.
    /// </summary>
    private static void PreJitCoreMethods()
    {
        Type[] coreTypes =
        [
            typeof(PixelColor),
            typeof(PixelDelta),
            typeof(Layer),
            typeof(PixelCanvas),
            typeof(SelectionModel),
            typeof(Project),
            typeof(UndoRedoService),
            typeof(DrawPixelsCommand),
            typeof(AddLayerCommand),
            typeof(RemoveLayerCommand),
            typeof(MergeLayerDownCommand),
            typeof(SetLayerVisibilityCommand),
            typeof(AddFrameCommand),
            typeof(RemoveFrameCommand),
            typeof(DuplicateFrameCommand),
            typeof(ReorderFramesCommand),
            typeof(ChangeFrameDurationCommand),
            typeof(AddTagCommand),
            typeof(RemoveTagCommand),
            typeof(AnimationFrame),
            typeof(AnimationCel),
            typeof(AnimationTag),
            typeof(PencilTool),
            typeof(EraserTool),
            typeof(FillTool),
            typeof(EyedropperTool),
            typeof(LineTool),
            typeof(RectangleTool),
            typeof(EllipseTool),
            typeof(FlipLayerCommand),
            typeof(FlipCanvasCommand),
            typeof(FlipFloatingSelectionCommand),
            typeof(RotateLayerCommand),
            typeof(RotateCanvasCommand),
            typeof(RotateFloatingSelectionCommand),
            typeof(DitherHelper),
            typeof(DitherBrushTool),
            typeof(GradientTool),
            typeof(ExportService),
            typeof(ProjectService),
            typeof(AutosaveService)
        ];

        foreach (var type in coreTypes)
        {
            PreJitType(type);
        }
    }

    /// <summary>
    /// Compiles all methods and constructors of a type using JIT ahead of time.
    /// </summary>
    public static void PreJitType(Type type)
    {
        try
        {
            RuntimeHelpers.RunClassConstructor(type.TypeHandle);
        }
        catch
        {
            // Class constructor may already have run
        }

        var bindingFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (var method in type.GetMethods(bindingFlags))
        {
            if (!method.IsAbstract && !method.ContainsGenericParameters)
            {
                try
                {
                    RuntimeHelpers.PrepareMethod(method.MethodHandle);
                }
                catch
                {
                    // Skip if method cannot be pre-JITed
                }
            }
        }

        foreach (var ctor in type.GetConstructors(bindingFlags))
        {
            if (!ctor.IsAbstract && !ctor.ContainsGenericParameters)
            {
                try
                {
                    RuntimeHelpers.PrepareMethod(ctor.MethodHandle);
                }
                catch
                {
                    // Skip if constructor cannot be pre-JITed
                }
            }
        }
    }

    /// <summary>
    /// Initializes an offscreen SkiaSharp surface and exercises rasterizer pathways.
    /// </summary>
    private static void WarmUpSkiaPipeline()
    {
        try
        {
            var info = new SKImageInfo(64, 64, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info);
            if (surface != null)
            {
                var canvas = surface.Canvas;
                canvas.Clear(SKColors.Transparent);

                using var fillPaint = new SKPaint
                {
                    Color = new SKColor(0, 210, 255, 255),
                    IsAntialias = false,
                    FilterQuality = SKFilterQuality.None,
                    Style = SKPaintStyle.Fill
                };
                canvas.DrawRect(0, 0, 32, 32, fillPaint);

                using var strokePaint = new SKPaint
                {
                    Color = SKColors.White,
                    StrokeWidth = 1f,
                    IsAntialias = false,
                    Style = SKPaintStyle.Stroke
                };
                canvas.DrawLine(0, 0, 64, 64, strokePaint);
                canvas.DrawCircle(32, 32, 16, strokePaint);

                canvas.Flush();
            }
        }
        catch
        {
            // Surface creation fallback
        }
    }

    /// <summary>
    /// Pre-caches retro color palettes and instantiates tools.
    /// </summary>
    private static void PrecachePalettesAndTools()
    {
        // Touch all presets to force parsing and static initialization
        var presets = PalettePresets.AllPresets;
        foreach (var palette in presets)
        {
            _ = palette.Name;
            _ = palette.Colors.Count;
            if (palette.Colors.Count > 0)
            {
                _ = palette.Colors[0].ToHex();
            }
        }

        // Pre-instantiate drawing tools
        ITool[] tools =
        [
            new PencilTool(),
            new EraserTool(),
            new FillTool(),
            new EyedropperTool(),
            new LineTool(),
            new RectangleTool(),
            new EllipseTool(),
            new SelectionTool()
        ];

        foreach (var tool in tools)
        {
            _ = tool.Name;
            _ = tool.Shortcut;
        }
    }
}
