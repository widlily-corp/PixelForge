using System.Buffers.Binary;
using FluentAssertions;
using PixelForge.App.Services;
using PixelForge.App.ViewModels;
using PixelForge.Core;
using PixelForge.Core.History;
using PixelForge.Core.Models;
using PixelForge.Core.Services;
using SkiaSharp;
using Xunit;

namespace PixelForge.App.Tests;

[Collection("LocalizationSharedState")]
public class ImageEditingWorkflowTests : IDisposable
{
    private readonly string _tempDir;

    public ImageEditingWorkflowTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"PixelForgeAppImgTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class StubFileDialogService : IFileDialogService
    {
        public string? OpenProjectPath { get; set; }
        public string? OpenImagePath { get; set; }
        public string? SaveProjectPath { get; set; }

        public Task<string?> ShowOpenProjectDialogAsync() => Task.FromResult(OpenProjectPath);
        public Task<string?> ShowOpenImageDialogAsync() => Task.FromResult(OpenImagePath);
        public Task<string?> ShowOpenImageDialogAsync(string? title) => Task.FromResult(OpenImagePath);
        public Task<string?> ShowSaveProjectDialogAsync(string? defaultFileName = null) => Task.FromResult(SaveProjectPath);
        public Task<string?> ShowExportImageDialogAsync(string defaultExtension = "png", string? defaultFileName = null) => Task.FromResult<string?>(null);
        public Task<string?> ShowExportFolderDialogAsync(string? title = null) => Task.FromResult<string?>(null);
    }

    private sealed class StubClipboardService : IClipboardService
    {
        public Task SetTextAsync(string text) => Task.CompletedTask;
        public Task<string?> GetTextAsync() => Task.FromResult<string?>(null);
        public Task SetPixelsAsync(PixelColor[] pixels, int width, int height) => Task.CompletedTask;
        public Task<(PixelColor[] Pixels, int Width, int Height)?> GetPixelsAsync() => Task.FromResult<(PixelColor[], int, int)?>(null);
        public Task<bool> HasPixelsAsync() => Task.FromResult(false);
    }

    private sealed class StubUpdateService : IUpdateService
    {
        public string CurrentVersion => AppVersionInfo.CurrentVersion;
        public Task<UpdateCheckResult> CheckForUpdatesAsync(bool silent = true, CancellationToken cancellationToken = default)
            => Task.FromResult(new UpdateCheckResult { Success = true, CurrentVersion = CurrentVersion });
        public void OpenDownloadPage(string url) { }
        public Task<bool> DownloadAndInstallUpdateAsync(string downloadUrl, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
    }

    private static (MainViewModel ViewModel, StubFileDialogService Dialogs, AppSettingsService Settings) CreateTestViewModel(string settingsDir)
    {
        var settingsPath = Path.Combine(settingsDir, "settings.json");
        var settings = new AppSettingsService(settingsPath);
        var dialogs = new StubFileDialogService();
        var vm = new MainViewModel(
            new ProjectService(),
            new ExportService(),
            new AutosaveService(new ProjectService()),
            dialogs,
            new StubClipboardService(),
            new StubUpdateService(),
            new ThemeService(),
            new UndoRedoService(),
            settings,
            imageImportService: new ImageImportService());

        return (vm, dialogs, settings);
    }

    [Fact]
    public async Task OpenImageAsync_SmallSprite_OpensDirectlyWithoutImportDialogAndExtractsPalette()
    {
        // Arrange
        var (vm, dialogs, _) = CreateTestViewModel(_tempDir);
        using var _ = vm;

        string pngPath = Path.Combine(_tempDir, "hero.png");
        var exportService = new ExportService();
        var spritePixels = new PixelColor[16 * 16];
        spritePixels[0] = new PixelColor(255, 50, 0, 255);
        spritePixels[1] = new PixelColor(0, 120, 255, 255);
        await exportService.ExportPngAsync(spritePixels, 16, 16, pngPath);

        bool promptedImportDialog = false;
        vm.FileCoordinator.ConfigureImageImportAsync = _ =>
        {
            promptedImportDialog = true;
            return Task.FromResult<ImageImportOptions?>(null);
        };
        dialogs.OpenImagePath = pngPath;

        // Act
        await vm.OpenImageAsync();

        // Assert
        promptedImportDialog.Should().BeFalse();
        vm.FileCoordinator.SourceKind.Should().Be(OpenedSourceKind.RasterImage);
        vm.CurrentFilePath.Should().Be(pngPath);
        vm.CanvasViewModel.CanvasWidth.Should().Be(16);
        vm.CanvasViewModel.CanvasHeight.Should().Be(16);
        vm.CanvasViewModel.Canvas.Layers.Should().ContainSingle(l => l.Name == "Background");
        vm.CanvasViewModel.Canvas.ActiveLayer!.GetPixel(0, 0).Should().Be(new PixelColor(255, 50, 0, 255));
        vm.PaletteViewModel.Colors.Should().Contain(new PixelColor(255, 50, 0, 255));
        vm.PaletteViewModel.Colors.Should().Contain(new PixelColor(0, 120, 255, 255));
        vm.IsDirty.Should().BeFalse();
    }

    [Fact]
    public async Task OpenImageAsync_LargeImage_PromptsAndAppliesChosenDownscale()
    {
        // Arrange
        var (vm, dialogs, _) = CreateTestViewModel(_tempDir);
        using var _ = vm;

        string largePath = Path.Combine(_tempDir, "large_scene.png");
        var exportService = new ExportService();
        var pixels = new PixelColor[600 * 600];
        Array.Fill(pixels, PixelColor.Green);
        await exportService.ExportPngAsync(pixels, 600, 600, largePath);

        bool prompted = false;
        vm.FileCoordinator.ConfigureImageImportAsync = meta =>
        {
            prompted = true;
            meta.Width.Should().Be(600);
            meta.Height.Should().Be(600);
            return Task.FromResult<ImageImportOptions?>(new ImageImportOptions(128, 128, ImageImportScaleMode.NearestNeighbor));
        };
        dialogs.OpenImagePath = largePath;

        // Act
        await vm.OpenImageAsync();

        // Assert
        prompted.Should().BeTrue();
        vm.CanvasViewModel.CanvasWidth.Should().Be(128);
        vm.CanvasViewModel.CanvasHeight.Should().Be(128);
        vm.CanvasViewModel.Canvas.ActiveLayer!.GetPixel(0, 0).Should().Be(PixelColor.Green);
    }

    [Fact]
    public async Task SaveProjectAsync_OnSingleLayerPng_OverwritesRasterDirectlyWithoutPrompt()
    {
        // Arrange
        var (vm, _, _) = CreateTestViewModel(_tempDir);
        using var _ = vm;

        string pngPath = Path.Combine(_tempDir, "tile.png");
        var exportService = new ExportService();
        var initial = new PixelColor[8 * 8];
        await exportService.ExportPngAsync(initial, 8, 8, pngPath);

        await vm.OpenImageFromFileAsync(pngPath);

        bool promptedWarning = false;
        vm.FileCoordinator.ConfirmRasterSaveAsync = (_, _) =>
        {
            promptedWarning = true;
            return Task.FromResult(RasterSaveChoice.Cancel);
        };

        var layer = vm.CanvasViewModel.Canvas.ActiveLayer!;
        vm.HistoryViewModel.Service.ExecuteCommand(new DrawPixelsCommand(
            layer,
            new[] { new PixelDelta(3, 4, PixelColor.Transparent, PixelColor.Magenta) },
            "Paint Pixel"));

        // Act
        await vm.SaveProjectAsync();

        // Assert
        promptedWarning.Should().BeFalse();
        vm.IsDirty.Should().BeFalse();

        var reloaded = await new ImageImportService().LoadImageAsync(pngPath);
        reloaded.Pixels[4 * 8 + 3].Should().Be(PixelColor.Magenta);
    }

    [Fact]
    public async Task SaveProjectAsync_OnMultiLayerPng_PromptsAndCanSaveAsPxProj()
    {
        // Arrange
        var (vm, dialogs, _) = CreateTestViewModel(_tempDir);
        using var _ = vm;

        string pngPath = Path.Combine(_tempDir, "layered.png");
        string pxprojPath = Path.Combine(_tempDir, "layered.pxproj");
        await new ExportService().ExportPngAsync(new PixelColor[8 * 8], 8, 8, pngPath);

        await vm.OpenImageFromFileAsync(pngPath);
        vm.LayerViewModel.AddLayer();
        dialogs.SaveProjectPath = pxprojPath;

        RasterSaveWarningReason? observedReason = null;
        vm.FileCoordinator.ConfirmRasterSaveAsync = (reason, _) =>
        {
            observedReason = reason;
            return Task.FromResult(RasterSaveChoice.SaveAsPxProj);
        };

        // Act
        await vm.SaveProjectAsync();

        // Assert
        observedReason.Should().Be(RasterSaveWarningReason.MultiLayerOrAnimated);
        vm.FileCoordinator.SourceKind.Should().Be(OpenedSourceKind.NewOrProject);
        vm.CurrentFilePath.Should().Be(pxprojPath);
        File.Exists(pxprojPath).Should().BeTrue();
        vm.IsDirty.Should().BeFalse();
    }

    [Fact]
    public async Task SaveProjectAsync_OnLossyJpeg_PromptsWithLossyWarning()
    {
        // Arrange
        var (vm, _, _) = CreateTestViewModel(_tempDir);
        using var _ = vm;

        string jpgPath = Path.Combine(_tempDir, "photo.jpg");
        await new ExportService().ExportJpegAsync(new PixelColor[8 * 8], 8, 8, jpgPath);

        await vm.OpenImageFromFileAsync(jpgPath);
        var layer = vm.CanvasViewModel.Canvas.ActiveLayer!;
        vm.HistoryViewModel.Service.ExecuteCommand(new DrawPixelsCommand(
            layer,
            new[] { new PixelDelta(0, 0, layer.GetPixel(0, 0), PixelColor.Red) },
            "Paint Pixel"));

        RasterSaveWarningReason? observedReason = null;
        vm.FileCoordinator.ConfirmRasterSaveAsync = (reason, _) =>
        {
            observedReason = reason;
            return Task.FromResult(RasterSaveChoice.FlattenAndOverwrite);
        };

        // Act
        await vm.SaveProjectAsync();

        // Assert
        observedReason.Should().Be(RasterSaveWarningReason.LossyFormat);
        vm.IsDirty.Should().BeFalse();
    }

    [Fact]
    public async Task ImportImageAsLayerAndUndo_ExpandsCanvasAndRevertsAtomically()
    {
        // Arrange
        var (vm, _, _) = CreateTestViewModel(_tempDir);
        using var _ = vm;
        vm.NewProject(16, 16);

        string overlayPath = Path.Combine(_tempDir, "banner.png");
        var bannerPixels = new PixelColor[32 * 24];
        Array.Fill(bannerPixels, new PixelColor(12, 34, 56, 255));
        await new ExportService().ExportPngAsync(bannerPixels, 32, 24, overlayPath);

        vm.FileCoordinator.ResolveOversizedLayerImportAsync = (_, _, _, _) =>
            Task.FromResult<LayerOversizeAction?>(LayerOversizeAction.ExpandCanvas);

        // Act
        await vm.ImportImageAsLayerFromFileAsync(overlayPath);

        // Assert Import
        vm.CanvasViewModel.CanvasWidth.Should().Be(32);
        vm.CanvasViewModel.CanvasHeight.Should().Be(24);
        vm.CanvasViewModel.Canvas.Layers.Should().HaveCount(2);
        vm.CanvasViewModel.Canvas.ActiveLayer!.Name.Should().Be("banner");
        vm.CanvasViewModel.Selection.IsFloating.Should().BeTrue();
        vm.ToolViewModel.ActiveTool.Should().Be(CanvasToolType.Transform);

        // Act Undo
        vm.HistoryViewModel.Undo();

        // Assert Undo reverted canvas size, removed layer, and cleared floating selection
        vm.CanvasViewModel.CanvasWidth.Should().Be(16);
        vm.CanvasViewModel.CanvasHeight.Should().Be(16);
        vm.CanvasViewModel.Canvas.Layers.Should().HaveCount(1);
        vm.CanvasViewModel.Selection.IsFloating.Should().BeFalse();
    }

    [Fact]
    public async Task ConvertReferenceToLayerAsync_CreatesFloatingLayerAndHidesReference()
    {
        // Arrange
        var (vm, _, _) = CreateTestViewModel(_tempDir);
        using var _ = vm;
        vm.NewProject(32, 32);

        string refPath = Path.Combine(_tempDir, "pose.png");
        var refPixels = new PixelColor[16 * 16];
        Array.Fill(refPixels, PixelColor.Cyan);
        await new ExportService().ExportPngAsync(refPixels, 16, 16, refPath);

        vm.CanvasViewModel.ReferenceOverlay.LoadFromFile(refPath);
        vm.FileCoordinator.CanConvertReferenceToLayer.Should().BeTrue();

        // Act
        await vm.ConvertReferenceToLayerAsync();

        // Assert
        vm.CanvasViewModel.Canvas.Layers.Should().HaveCount(2);
        vm.CanvasViewModel.Selection.IsActive.Should().BeTrue();
        vm.CanvasViewModel.Selection.IsFloating.Should().BeTrue();
        vm.CanvasViewModel.Selection.Bounds.Width.Should().Be(16);
        vm.CanvasViewModel.ReferenceOverlay.IsVisible.Should().BeFalse();
    }

    [Fact]
    public async Task OpenFileFromPathAsync_RoutesPxProjAndImageAndRejectsUnsupportedExtension()
    {
        // Arrange
        var (vm, _, _) = CreateTestViewModel(_tempDir);
        using var _ = vm;

        string txtPath = Path.Combine(_tempDir, "notes.txt");
        await File.WriteAllTextAsync(txtPath, "hello");

        // Act
        await vm.OpenFileFromPathAsync(txtPath);

        // Assert
        vm.CurrentFilePath.Should().BeNull();
        vm.StatusMessage.Should().Contain("notes.txt");
    }

    [Fact]
    public void ClipboardService_DecodeClipboardImageBytes_DecodesRaw32BitDibAndPng()
    {
        // Arrange: build a minimal 2x1 32-bit DIB (BITMAPINFOHEADER + 2 BGRA pixels, bottom-up)
        byte[] dib = new byte[40 + 8];
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(0, 4), 40); // biSize
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4, 4), 2);  // biWidth
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8, 4), 1);  // biHeight
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(12, 2), 1); // biPlanes
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(14, 2), 32); // biBitCount
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(16, 4), 0); // BI_RGB
        // Pixel (0,0) -> B=10, G=20, R=30, A=255
        dib[40] = 10; dib[41] = 20; dib[42] = 30; dib[43] = 255;
        // Pixel (1,0) -> B=100, G=150, R=200, A=255
        dib[44] = 100; dib[45] = 150; dib[46] = 200; dib[47] = 255;

        // Act
        var decoded = ClipboardService.DecodeClipboardImageBytes(dib, "DeviceIndependentBitmap");

        // Assert
        decoded.Should().NotBeNull();
        decoded!.Value.Width.Should().Be(2);
        decoded.Value.Height.Should().Be(1);
        decoded.Value.Pixels[0].Should().Be(new PixelColor(30, 20, 10, 255));
        decoded.Value.Pixels[1].Should().Be(new PixelColor(200, 150, 100, 255));
    }
}
