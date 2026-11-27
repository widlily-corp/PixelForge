using System.Xml.Linq;
using FluentAssertions;
using PixelForge.App.Services;
using PixelForge.App.ViewModels;
using PixelForge.Core.History;
using PixelForge.Core.Models;
using PixelForge.Core.Services;
using SkiaSharp;
using Xunit;

namespace PixelForge.App.Tests;

[Collection("LocalizationSharedState")]
public class MainViewModelTests
{
    private class DummyFileDialogService : IFileDialogService
    {
        public Task<string?> ShowOpenProjectDialogAsync() => Task.FromResult<string?>(null);
        public Task<string?> ShowOpenImageDialogAsync() => Task.FromResult<string?>(null);
        public Task<string?> ShowSaveProjectDialogAsync(string? defaultFileName = null) => Task.FromResult<string?>(null);
        public Task<string?> ShowExportImageDialogAsync(string defaultExtension = "png", string? defaultFileName = null) => Task.FromResult<string?>(null);
        public Task<string?> ShowExportFolderDialogAsync(string? title = null) => Task.FromResult<string?>(null);
    }

    private class DummyClipboardService : IClipboardService
    {
        public Task SetTextAsync(string text) => Task.CompletedTask;
        public Task<string?> GetTextAsync() => Task.FromResult<string?>(null);
        public Task SetPixelsAsync(PixelColor[] pixels, int width, int height) => Task.CompletedTask;
        public Task<(PixelColor[] Pixels, int Width, int Height)?> GetPixelsAsync() => Task.FromResult<(PixelColor[], int, int)?>(null);
        public Task<bool> HasPixelsAsync() => Task.FromResult(false);
    }

    private class DummyUpdateService : IUpdateService
    {
        public string CurrentVersion => PixelForge.Core.AppVersionInfo.CurrentVersion;
        public Task<UpdateCheckResult> CheckForUpdatesAsync(bool silent = true, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new UpdateCheckResult { Success = true, CurrentVersion = PixelForge.Core.AppVersionInfo.CurrentVersion });
        }
        public void OpenDownloadPage(string url) { }
        public Task<bool> DownloadAndInstallUpdateAsync(string downloadUrl, IProgress<double>? progress = null, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    private static MainViewModel CreateMainViewModel()
    {
        return new MainViewModel(
            new ProjectService(),
            new ExportService(),
            new AutosaveService(new ProjectService()),
            new DummyFileDialogService(),
            new DummyClipboardService(),
            new DummyUpdateService(),
            new ThemeService(),
            new UndoRedoService());
    }

    [Fact]
    public void ResizeCanvas_UpdatesCanvasDimensions_AndSupportsUndoRedo()
    {
        // Arrange
        var vm = CreateMainViewModel();
        vm.CanvasViewModel.CanvasWidth.Should().Be(32);
        vm.CanvasViewModel.CanvasHeight.Should().Be(32);

        // Act - Resize to 64x64
        vm.ResizeCanvas(64, 64, CanvasAnchor.Center, ResizeMode.Anchor);

        // Assert
        vm.CanvasViewModel.CanvasWidth.Should().Be(64);
        vm.CanvasViewModel.CanvasHeight.Should().Be(64);
        vm.CanvasViewModel.DimensionsText.Should().Be("64 × 64 px");
        vm.IsDirty.Should().BeTrue();

        // Undo
        vm.HistoryViewModel.Undo();
        vm.CanvasViewModel.CanvasWidth.Should().Be(32);
        vm.CanvasViewModel.CanvasHeight.Should().Be(32);
        vm.CanvasViewModel.DimensionsText.Should().Be("32 × 32 px");

        // Redo
        vm.HistoryViewModel.Redo();
        vm.CanvasViewModel.CanvasWidth.Should().Be(64);
        vm.CanvasViewModel.CanvasHeight.Should().Be(64);
    }

    [Fact]
    public void NewProject_WithArbitrarySize_E_g_500x1000_ConfiguresCanvasAndSupportsResizeUndo()
    {
        // Arrange
        var vm = CreateMainViewModel();

        // Act: Create 500x1000 project
        vm.NewProject(500, 1000);

        // Assert
        vm.CanvasViewModel.CanvasWidth.Should().Be(500);
        vm.CanvasViewModel.CanvasHeight.Should().Be(1000);
        vm.CanvasViewModel.DimensionsText.Should().Be("500 × 1000 px");
        vm.CanvasViewModel.Zoom.Should().Be(1.0f); // Auto-adapts to 1.0f for large dimensions

        // Act: Resize canvas to 1200x600
        vm.ResizeCanvas(1200, 600, CanvasAnchor.Center, ResizeMode.Anchor);
        vm.CanvasViewModel.CanvasWidth.Should().Be(1200);
        vm.CanvasViewModel.CanvasHeight.Should().Be(600);
        vm.CanvasViewModel.DimensionsText.Should().Be("1200 × 600 px");

        // Act: Undo resize
        vm.HistoryViewModel.Undo();
        vm.CanvasViewModel.CanvasWidth.Should().Be(500);
        vm.CanvasViewModel.CanvasHeight.Should().Be(1000);
        vm.CanvasViewModel.DimensionsText.Should().Be("500 × 1000 px");
    }

    [Fact]
    public void FlipActiveLayer_FlipsHorizontallyAndVertically()
    {
        // Arrange
        var vm = CreateMainViewModel();
        var layer = vm.CanvasViewModel.Canvas.ActiveLayer!;
        var color = new PixelColor(255, 128, 0, 255);
        layer.SetPixel(0, 0, color);

        // Act - Horizontal
        vm.FlipActiveLayerHorizontal();
        layer.GetPixel(layer.Width - 1, 0).Should().Be(color);
        layer.GetPixel(0, 0).Should().Be(PixelColor.Transparent);

        // Act - Vertical
        vm.FlipActiveLayerVertical();
        layer.GetPixel(layer.Width - 1, layer.Height - 1).Should().Be(color);

        // Undo
        vm.HistoryViewModel.Undo();
        layer.GetPixel(layer.Width - 1, 0).Should().Be(color);
    }

    [Fact]
    public void FlipAndRotateActiveLayer_WhenFloatingSelection_TransformsSelectionBuffer_AndDoesNotTouchLayer()
    {
        // Arrange
        var vm = CreateMainViewModel();
        var layer = vm.CanvasViewModel.Canvas.ActiveLayer!;
        var layerColor = new PixelColor(10, 20, 30, 255);
        layer.SetPixel(0, 0, layerColor);

        var selection = vm.CanvasViewModel.Selection;
        int w = 3;
        int h = 2;
        var pixels = new PixelColor[]
        {
            PixelColor.Red, PixelColor.Green, PixelColor.Blue,
            PixelColor.Yellow, PixelColor.Cyan, PixelColor.Magenta
        };
        selection.Select(new SkiaSharp.SKRectI(2, 2, 2 + w, 2 + h), pixels);
        selection.IsFloating = true;

        // Act - Flip Horizontal
        vm.FlipActiveLayerHorizontal();

        // Layer under it must NOT be touched
        layer.GetPixel(0, 0).Should().Be(layerColor);

        // Selection buffer must be flipped horizontally
        selection.Pixels[0].Should().Be(PixelColor.Blue);
        selection.Pixels[1].Should().Be(PixelColor.Green);
        selection.Pixels[2].Should().Be(PixelColor.Red);

        // Undo
        vm.HistoryViewModel.Undo();
        selection.Pixels[0].Should().Be(PixelColor.Red);
        selection.Pixels[2].Should().Be(PixelColor.Blue);

        // Act - Rotate CW
        vm.RotateActiveLayerCW();
        selection.Bounds.Width.Should().Be(2);
        selection.Bounds.Height.Should().Be(3);
        selection.Pixels[0].Should().Be(PixelColor.Yellow);
        selection.Pixels[1].Should().Be(PixelColor.Red);

        // Undo
        vm.HistoryViewModel.Undo();
        selection.Bounds.Width.Should().Be(3);
        selection.Bounds.Height.Should().Be(2);
        selection.Pixels[0].Should().Be(PixelColor.Red);
    }

    [Fact]
    public void ClearActiveLayer_ClearsPixels_AndCanBeUndone()
    {
        // Arrange
        var vm = CreateMainViewModel();
        var layer = vm.CanvasViewModel.Canvas.ActiveLayer!;
        var color = new PixelColor(0, 255, 255, 255);
        layer.SetPixel(5, 5, color);

        // Act
        vm.ClearActiveLayer();
        layer.GetPixel(5, 5).Should().Be(PixelColor.Transparent);

        // Undo
        vm.HistoryViewModel.Undo();
        layer.GetPixel(5, 5).Should().Be(color);
    }

    [Fact]
    public void SelectAll_And_Deselect_ShouldManageSelectionState()
    {
        // Arrange
        var vm = CreateMainViewModel();
        var selection = vm.CanvasViewModel.Selection;

        // Act - Select All
        vm.SelectAll();
        selection.IsActive.Should().BeTrue();
        selection.Bounds.Width.Should().Be(vm.CanvasViewModel.CanvasWidth);
        selection.Bounds.Height.Should().Be(vm.CanvasViewModel.CanvasHeight);

        // Act - Deselect
        vm.Deselect();
        selection.IsActive.Should().BeFalse();
    }

    [Fact]
    public void DeleteSelectionOrClearLayer_WithActiveSelection_DeletesOnlySelectedPixels()
    {
        // Arrange
        var vm = CreateMainViewModel();
        var layer = vm.CanvasViewModel.Canvas.ActiveLayer!;
        var color = new PixelColor(255, 0, 0, 255);
        layer.SetPixel(2, 2, color);
        layer.SetPixel(10, 10, color);

        vm.CanvasViewModel.Selection.Select(new SkiaSharp.SKRectI(0, 0, 5, 5));

        // Act
        vm.DeleteSelectionOrClearLayer();

        // Assert: pixel inside selection deleted, pixel outside preserved
        layer.GetPixel(2, 2).Should().Be(PixelColor.Transparent);
        layer.GetPixel(10, 10).Should().Be(color);
        vm.CanvasViewModel.Selection.IsActive.Should().BeFalse();

        // Undo should restore deleted pixels
        vm.HistoryViewModel.Undo();
        layer.GetPixel(2, 2).Should().Be(color);
    }

    [Fact]
    public void LayerViewModel_MoveUpAndMoveDown_ChangesLayerOrderAndSupportsUndoRedo()
    {
        // Arrange
        var vm = CreateMainViewModel();
        var layer1 = vm.CanvasViewModel.Canvas.Layers[0];
        vm.LayerViewModel.AddLayer();
        var layer2 = vm.LayerViewModel.ActiveLayer!;
        vm.LayerViewModel.AddLayer();
        var layer3 = vm.LayerViewModel.ActiveLayer!;

        vm.LayerViewModel.ActiveLayer = layer2; // Index 1
        vm.LayerViewModel.CanMoveUp.Should().BeTrue();
        vm.LayerViewModel.CanMoveDown.Should().BeTrue();

        // Act - Move layer 2 up to index 2
        vm.LayerViewModel.MoveUp();

        // Assert
        vm.CanvasViewModel.Canvas.Layers[2].Should().BeSameAs(layer2);
        vm.CanvasViewModel.Canvas.Layers[1].Should().BeSameAs(layer3);

        // Undo
        vm.HistoryViewModel.Undo();
        vm.CanvasViewModel.Canvas.Layers[1].Should().BeSameAs(layer2);
        vm.CanvasViewModel.Canvas.Layers[2].Should().BeSameAs(layer3);

        // Act - Move layer 2 down to index 0
        vm.LayerViewModel.MoveDown();
        vm.CanvasViewModel.Canvas.Layers[0].Should().BeSameAs(layer2);
        vm.CanvasViewModel.Canvas.Layers[1].Should().BeSameAs(layer1);

        // Undo
        vm.HistoryViewModel.Undo();
        vm.CanvasViewModel.Canvas.Layers[1].Should().BeSameAs(layer2);
    }

    [Fact]
    public void ToggleTiledMode_TogglesStateAndUpdatesStatus()
    {
        // Arrange
        var vm = CreateMainViewModel();
        vm.IsTiledMode.Should().BeFalse();

        // Act
        vm.ToggleTiledMode();

        // Assert
        vm.IsTiledMode.Should().BeTrue();
        vm.StatusMessage.Should().Contain("Tiled Mode");

        // Act again
        vm.ToggleTiledMode();
        vm.IsTiledMode.Should().BeFalse();
        vm.StatusMessage.Should().Contain("выключен");
    }

    [Fact]
    public void AddOutlineCommand_CreatesOutlineOnActiveLayer_AndSupportsUndoRedo()
    {
        // Arrange
        var vm = CreateMainViewModel();
        var layer = vm.CanvasViewModel.Canvas.ActiveLayer!;
        var shapeColor = new PixelColor(255, 255, 255, 255);
        layer.SetPixel(10, 10, shapeColor);

        var outlineColor = new PixelColor(255, 0, 0, 255);
        vm.PaletteViewModel.PrimaryColor = outlineColor;
        vm.ToolViewModel.SetBrushSize(1);

        // Act
        vm.AddOutline();

        // Assert: 4-way neighbors around (10, 10) are now outlineColor
        layer.GetPixel(10, 9).Should().Be(outlineColor);
        layer.GetPixel(10, 11).Should().Be(outlineColor);
        layer.GetPixel(9, 10).Should().Be(outlineColor);
        layer.GetPixel(11, 10).Should().Be(outlineColor);
        layer.GetPixel(10, 10).Should().Be(shapeColor); // Shape preserved
        vm.IsDirty.Should().BeTrue();

        // Undo
        vm.HistoryViewModel.Undo();
        layer.GetPixel(10, 9).Should().Be(PixelColor.Transparent);
        layer.GetPixel(10, 10).Should().Be(shapeColor);
    }

    [Fact]
    public void AddShadowCommand_CreatesShadow_AndSupportsUndoRedo()
    {
        // Arrange
        var vm = CreateMainViewModel();
        var layer = vm.CanvasViewModel.Canvas.ActiveLayer!;
        var shapeColor = new PixelColor(200, 200, 200, 255);
        layer.SetPixel(15, 15, shapeColor);

        // Act
        vm.AddShadow();

        // Assert: offset pixel at (16, 16) has shadow applied
        var shadowPixel = layer.GetPixel(16, 16);
        shadowPixel.A.Should().BeGreaterThan(0);
        layer.GetPixel(15, 15).Should().Be(shapeColor);

        // Undo
        vm.HistoryViewModel.Undo();
        layer.GetPixel(16, 16).Should().Be(PixelColor.Transparent);
    }

    [Fact]
    public void ReplaceColorCommand_ReplacesTargetColorWithPrimaryColor_AndSupportsUndoRedo()
    {
        // Arrange
        var vm = CreateMainViewModel();
        var layer = vm.CanvasViewModel.Canvas.ActiveLayer!;
        var oldColor = new PixelColor(0, 0, 255, 255);
        var newColor = new PixelColor(255, 255, 0, 255);
        layer.SetPixel(5, 5, oldColor);
        layer.SetPixel(6, 6, oldColor);

        vm.PaletteViewModel.SecondaryColor = oldColor;
        vm.PaletteViewModel.PrimaryColor = newColor;
        vm.ToolViewModel.FillTolerance = 0;

        // Act
        vm.ReplaceColor();

        // Assert
        layer.GetPixel(5, 5).Should().Be(newColor);
        layer.GetPixel(6, 6).Should().Be(newColor);

        // Undo
        vm.HistoryViewModel.Undo();
        layer.GetPixel(5, 5).Should().Be(oldColor);
        layer.GetPixel(6, 6).Should().Be(oldColor);
    }

    [Fact]
    public void LayerViewModel_ToggleAlphaLock_TogglesIsAlphaLocked()
    {
        // Arrange
        var vm = CreateMainViewModel();
        var layer = vm.CanvasViewModel.Canvas.ActiveLayer!;
        layer.IsAlphaLocked.Should().BeFalse();

        // Act
        vm.LayerViewModel.ToggleAlphaLock(layer);

        // Assert
        layer.IsAlphaLocked.Should().BeTrue();

        // Act again without argument (defaults to ActiveLayer)
        vm.LayerViewModel.ToggleAlphaLock();
        layer.IsAlphaLocked.Should().BeFalse();
    }

    [Fact]
    public void OpenHotkeysDialog_InvokesShowHotkeysRequestedEvent()
    {
        // Arrange
        var vm = CreateMainViewModel();
        bool eventFired = false;
        object? senderReceived = null;
        vm.ShowHotkeysRequested += (sender, _) =>
        {
            eventFired = true;
            senderReceived = sender;
        };

        // Act
        vm.OpenHotkeysDialog();

        // Assert
        eventFired.Should().BeTrue();
        senderReceived.Should().BeSameAs(vm);
    }

    [Fact]
    public void OpenHotkeysDialogCommand_Execution_InvokesShowHotkeysRequestedEvent()
    {
        // Arrange
        var vm = CreateMainViewModel();
        bool eventFired = false;
        vm.ShowHotkeysRequested += (_, _) => eventFired = true;

        // Act
        vm.OpenHotkeysDialogCommand.Execute(null);

        // Assert
        eventFired.Should().BeTrue();
    }

    [Fact]
    public void PaletteViewModel_SwapColors_ExchangesPrimaryAndSecondaryColors()
    {
        // Arrange
        var pvm = new PaletteViewModel();
        var red = new PixelColor(255, 0, 0, 255);
        var blue = new PixelColor(0, 0, 255, 255);
        pvm.PrimaryColor = red;
        pvm.SecondaryColor = blue;

        // Act
        pvm.SwapColors();

        // Assert
        pvm.PrimaryColor.Should().Be(blue);
        pvm.SecondaryColor.Should().Be(red);
    }

    [Fact]
    public void PaletteViewModel_SelectPrimaryAndSecondaryColor_UpdatesProperties()
    {
        // Arrange
        var pvm = new PaletteViewModel();
        var magenta = new PixelColor(255, 0, 255, 255);
        var cyan = new PixelColor(0, 255, 255, 255);

        // Act
        pvm.SelectPrimaryColor(magenta);
        pvm.SelectSecondaryColor(cyan);

        // Assert
        pvm.PrimaryColor.Should().Be(magenta);
        pvm.SecondaryColor.Should().Be(cyan);
    }

    [Fact]
    public void PaletteViewModel_LoadPreset_UpdatesCurrentPaletteAndColorsList()
    {
        // Arrange
        var pvm = new PaletteViewModel();
        var dawnBringer = PixelForge.Core.Palettes.PalettePresets.DawnBringer16;

        // Act
        pvm.LoadPreset(dawnBringer);

        // Assert
        pvm.CurrentPalette.Name.Should().Be("DawnBringer 16");
        pvm.Colors.Should().HaveCount(16);
        pvm.Colors[0].Should().Be(dawnBringer.Colors[0]);
    }

    [Fact]
    public void PaletteViewModel_LoadPresetByName_FindsAndLoadsCorrectPreset()
    {
        // Arrange
        var pvm = new PaletteViewModel();

        // Act
        pvm.LoadPresetByName("PICO-8");

        // Assert
        pvm.CurrentPalette.Name.Should().Be("PICO-8");
        pvm.Colors.Should().HaveCount(16);
    }

    [Fact]
    public void PaletteViewModel_AddAndRemoveColor_ModifiesColorsAndCurrentPalette()
    {
        // Arrange
        var pvm = new PaletteViewModel();
        var customColor = new PixelColor(123, 234, 45, 255);
        int initialCount = pvm.Colors.Count;

        // Act - Add
        pvm.AddColor(customColor);

        // Assert
        pvm.Colors.Should().HaveCount(initialCount + 1);
        pvm.Colors.Should().Contain(customColor);
        pvm.CurrentPalette.Colors.Should().Contain(customColor);

        // Act - Duplicate Add should not add again
        pvm.AddColor(customColor);
        pvm.Colors.Should().HaveCount(initialCount + 1);

        // Act - Remove
        pvm.RemoveColor(customColor);

        // Assert
        pvm.Colors.Should().HaveCount(initialCount);
        pvm.Colors.Should().NotContain(customColor);
        pvm.CurrentPalette.Colors.Should().NotContain(customColor);
    }

    [Fact]
    public void OpenColorRampDialog_InvokesShowColorRampRequestedEvent()
    {
        // Arrange
        var vm = CreateMainViewModel();
        bool eventFired = false;
        object? senderReceived = null;
        vm.ShowColorRampRequested += (sender, _) =>
        {
            eventFired = true;
            senderReceived = sender;
        };

        // Act
        vm.OpenColorRampDialog();

        // Assert
        eventFired.Should().BeTrue();
        senderReceived.Should().BeSameAs(vm);
    }

    [Fact]
    public void PaletteViewModel_AddRampColors_AppendsMultipleColors()
    {
        // Arrange
        var pvm = new PaletteViewModel();
        int initialCount = pvm.Colors.Count;
        var ramp = new[]
        {
            new PixelForge.Core.Models.PixelColor(10, 15, 20),
            new PixelForge.Core.Models.PixelColor(40, 50, 60),
            new PixelForge.Core.Models.PixelColor(100, 120, 140)
        };

        // Act
        pvm.AddRampColors(ramp);

        // Assert
        pvm.Colors.Should().HaveCount(initialCount + 3);
        pvm.Colors.Should().Contain(ramp[0]);
        pvm.Colors.Should().Contain(ramp[1]);
        pvm.Colors.Should().Contain(ramp[2]);
    }

    private sealed class ConfigurableProjectService : IProjectService
    {
        public bool ShouldThrowOnSave { get; set; }
        public int SaveCallCount { get; private set; }
        public Project? ProjectToLoad { get; set; }

        public Task SaveProjectAsync(Project project, string filePath, CancellationToken cancellationToken = default)
        {
            if (ShouldThrowOnSave)
            {
                throw new IOException("Simulated disk error");
            }
            SaveCallCount++;
            return Task.CompletedTask;
        }

        public Task<Project> LoadProjectAsync(string filePath, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ProjectToLoad ?? new Project());
        }

        public void ValidateProject(Project project)
        {
        }
    }

    private sealed class ConfigurableFileDialogService : IFileDialogService
    {
        public string? SaveProjectPath { get; set; }
        public string? OpenProjectPath { get; set; }
        public Task<string?> ShowOpenProjectDialogAsync() => Task.FromResult(OpenProjectPath);
        public Task<string?> ShowOpenImageDialogAsync() => Task.FromResult<string?>(null);
        public Task<string?> ShowSaveProjectDialogAsync(string? defaultFileName = null) => Task.FromResult(SaveProjectPath);
        public Task<string?> ShowExportImageDialogAsync(string defaultExtension = "png", string? defaultFileName = null) => Task.FromResult<string?>(null);
        public Task<string?> ShowExportFolderDialogAsync(string? title = null) => Task.FromResult<string?>(null);
    }

    private sealed class ThrowingClipboardService : IClipboardService
    {
        public Task SetTextAsync(string text) => throw new InvalidOperationException("Clipboard locked");
        public Task<string?> GetTextAsync() => throw new InvalidOperationException("Clipboard locked");
        public Task SetPixelsAsync(PixelColor[] pixels, int width, int height) => throw new InvalidOperationException("Clipboard locked");
        public Task<(PixelColor[] Pixels, int Width, int Height)?> GetPixelsAsync() => throw new InvalidOperationException("Clipboard locked");
        public Task<bool> HasPixelsAsync() => Task.FromResult(false);
    }

    private sealed class ConfigurableUpdateService : IUpdateService
    {
        public string CurrentVersion => "1.0.0";
        public bool InstallResult { get; set; }
        public bool ShouldThrowOnInstall { get; set; }

        public Task<UpdateCheckResult> CheckForUpdatesAsync(bool silent = true, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new UpdateCheckResult
            {
                Success = true,
                CurrentVersion = CurrentVersion,
                LatestVersion = "2.0.0",
                IsUpdateAvailable = true,
                DownloadUrl = "https://example.com/update.zip"
            });
        }

        public void OpenDownloadPage(string url) { }

        public Task<bool> DownloadAndInstallUpdateAsync(string downloadUrl, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
        {
            if (ShouldThrowOnInstall)
            {
                throw new InvalidOperationException("Download failed");
            }
            return Task.FromResult(InstallResult);
        }
    }

    [Fact]
    public async Task UndoBackToSavedBaseline_ClearsIsDirty_AndRedoRestoresIsDirty()
    {
        var projectSvc = new ConfigurableProjectService();
        var dialogSvc = new ConfigurableFileDialogService { SaveProjectPath = "C:\\temp\\test.pxproj" };
        using var vm = new MainViewModel(
            projectSvc,
            new ExportService(),
            new AutosaveService(projectSvc),
            dialogSvc,
            new DummyClipboardService(),
            new DummyUpdateService(),
            new ThemeService(),
            new UndoRedoService());

        vm.IsDirty.Should().BeFalse();

        // Mutate from empty undo stack -> IsDirty = true -> Undo -> IsDirty = false
        vm.LayerViewModel.AddLayer();
        vm.IsDirty.Should().BeTrue();

        vm.HistoryViewModel.Undo();
        vm.IsDirty.Should().BeFalse();

        // Redo -> IsDirty = true, then Save -> new baseline
        vm.HistoryViewModel.Redo();
        vm.IsDirty.Should().BeTrue();
        await vm.SaveProjectAsync();
        vm.IsDirty.Should().BeFalse();

        // Further edit -> IsDirty = true, undo back to saved baseline -> IsDirty = false
        vm.AddShadow();
        vm.IsDirty.Should().BeTrue();
        vm.HistoryViewModel.Undo();
        vm.IsDirty.Should().BeFalse();

        // Undo past saved baseline -> IsDirty = true, redo back -> IsDirty = false
        vm.HistoryViewModel.Undo();
        vm.IsDirty.Should().BeTrue();
        vm.HistoryViewModel.Redo();
        vm.IsDirty.Should().BeFalse();
    }

    [Fact]
    public async Task ConfirmDiscardOrSaveAsync_RespectsUserChoices_AndAbortsWhenSaveCancelledOrFailed()
    {
        var projectSvc = new ConfigurableProjectService();
        var dialogSvc = new ConfigurableFileDialogService { SaveProjectPath = null };
        using var vm = new MainViewModel(
            projectSvc,
            new ExportService(),
            new AutosaveService(projectSvc),
            dialogSvc,
            new DummyClipboardService(),
            new DummyUpdateService(),
            new ThemeService(),
            new UndoRedoService());

        vm.LayerViewModel.AddLayer();
        vm.IsDirty.Should().BeTrue();

        // Cancel
        vm.FileCoordinator.ConfirmUnsavedChangesAsync = () => Task.FromResult(UnsavedChangesChoice.Cancel);
        (await vm.ConfirmDiscardOrSaveAsync()).Should().BeFalse();

        // Save when user cancels Save As dialog -> aborted
        vm.FileCoordinator.ConfirmUnsavedChangesAsync = () => Task.FromResult(UnsavedChangesChoice.Save);
        (await vm.ConfirmDiscardOrSaveAsync()).Should().BeFalse();
        vm.IsDirty.Should().BeTrue();

        // Save when dialog returns path and write succeeds -> allowed
        dialogSvc.SaveProjectPath = "C:\\temp\\saved.pxproj";
        (await vm.ConfirmDiscardOrSaveAsync()).Should().BeTrue();
        vm.IsDirty.Should().BeFalse();
        projectSvc.SaveCallCount.Should().Be(1);

        // DontSave -> allowed even when dirty
        vm.LayerViewModel.AddLayer();
        vm.FileCoordinator.ConfirmUnsavedChangesAsync = () => Task.FromResult(UnsavedChangesChoice.DontSave);
        (await vm.ConfirmDiscardOrSaveAsync()).Should().BeTrue();
    }

    [Fact]
    public async Task SaveProjectAsAsync_UpdatesCurrentFilePathOnlyAfterSaveSucceeds()
    {
        var projectSvc = new ConfigurableProjectService { ShouldThrowOnSave = true };
        var dialogSvc = new ConfigurableFileDialogService { SaveProjectPath = "C:\\temp\\broken.pxproj" };
        using var vm = new MainViewModel(
            projectSvc,
            new ExportService(),
            new AutosaveService(projectSvc),
            dialogSvc,
            new DummyClipboardService(),
            new DummyUpdateService(),
            new ThemeService(),
            new UndoRedoService());

        vm.CurrentFilePath.Should().BeNull();
        await vm.SaveProjectAsAsync();

        vm.CurrentFilePath.Should().BeNull("failed save must not mutate CurrentFilePath");

        projectSvc.ShouldThrowOnSave = false;
        await vm.SaveProjectAsAsync();
        vm.CurrentFilePath.Should().Be("C:\\temp\\broken.pxproj");
    }

    [Fact]
    public void NewProjectAndLoadProject_ResetTransientState_AndApplyEmptyProjectPalette()
    {
        using var vm = CreateMainViewModel();
        vm.IsTiledMode = true;

        using var refBmp = new SKBitmap(4, 4);
        using var refStream = new MemoryStream();
        refBmp.Encode(refStream, SKEncodedImageFormat.Png, 100);
        refStream.Position = 0;
        vm.CanvasViewModel.ReferenceOverlay.LoadFromStream(refStream, "ref.png");
        vm.CanvasViewModel.ReferenceOverlay.HasImage.Should().BeTrue();

        var activeLayer = vm.CanvasViewModel.Canvas.ActiveLayer!;
        activeLayer.SetPixel(1, 1, PixelColor.Red);
        vm.ToolViewModel.ToolContext = new PixelForge.Core.Tools.ToolContext(vm.CanvasViewModel.Canvas, activeLayer, new UndoRedoService());
        vm.ToolViewModel.SelectTool(CanvasToolType.Transform);
        vm.ToolViewModel.TransformTool.ActiveSession.Should().NotBeNull();

        // Load project with empty palette -> must clear old palette and reset transient state
        var emptyPaletteProject = new Project(16, 16)
        {
            Palette = new List<string>()
        };
        vm.LoadProject(emptyPaletteProject, "empty.pxproj");

        vm.IsTiledMode.Should().BeFalse();
        vm.CanvasViewModel.ReferenceOverlay.HasImage.Should().BeFalse();
        vm.ToolViewModel.TransformTool.ActiveSession.Should().BeNull();
        vm.PaletteViewModel.Colors.Should().BeEmpty();

        // NewProject restores default palette and resets transient state
        vm.IsTiledMode = true;
        vm.NewProject(24, 24);
        vm.IsTiledMode.Should().BeFalse();
        vm.PaletteViewModel.Colors.Should().NotBeEmpty();
    }

    [Fact]
    public void TileGridWidthAndHeight_AreBothAppliedFromSettings()
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), $"pf_settings_{Guid.NewGuid():N}.json");
        try
        {
            var settings = new AppSettingsService(settingsPath);
            settings.TileGridWidth = 24;
            settings.TileGridHeight = 12;

            using var vm = new MainViewModel(
                new ProjectService(),
                new ExportService(),
                new AutosaveService(new ProjectService()),
                new DummyFileDialogService(),
                new DummyClipboardService(),
                new DummyUpdateService(),
                new ThemeService(),
                new UndoRedoService(),
                settings);

            vm.CanvasViewModel.TileGridWidth.Should().Be(24);
            vm.CanvasViewModel.TileGridHeight.Should().Be(12);

            var updated = settings.Data.Clone();
            updated.TileGridWidth = 48;
            updated.TileGridHeight = 16;
            vm.ApplySettings(updated);

            vm.CanvasViewModel.TileGridWidth.Should().Be(48);
            vm.CanvasViewModel.TileGridHeight.Should().Be(16);
        }
        finally
        {
            if (File.Exists(settingsPath)) File.Delete(settingsPath);
        }
    }

    [Fact]
    public async Task UpdateViewModel_ApplyUpdateAsync_AlwaysClearsIsUpdatingOnFailureOrException()
    {
        var updateSvc = new ConfigurableUpdateService { InstallResult = false };
        using var uvm = new UpdateViewModel(updateSvc);
        await uvm.CheckForUpdatesAsync();
        uvm.IsUpdateBannerVisible.Should().BeTrue();

        await uvm.ApplyUpdateAsync();
        uvm.IsUpdating.Should().BeFalse();

        updateSvc.ShouldThrowOnInstall = true;
        string? status = null;
        uvm.StatusRequested += (_, msg) => status = msg;
        await uvm.ApplyUpdateAsync();

        uvm.IsUpdating.Should().BeFalse();
        status.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task ClipboardOperations_CatchExceptions_AndReportStatusMessage()
    {
        using var vm = new MainViewModel(
            new ProjectService(),
            new ExportService(),
            new AutosaveService(new ProjectService()),
            new DummyFileDialogService(),
            new ThrowingClipboardService(),
            new DummyUpdateService(),
            new ThemeService(),
            new UndoRedoService());

        await vm.CopyAsync();
        vm.StatusMessage.Should().Contain("Clipboard locked");

        await vm.CutAsync();
        vm.StatusMessage.Should().Contain("Clipboard locked");

        await vm.PasteAsync();
        vm.StatusMessage.Should().Contain("Clipboard locked");
    }

    [Fact]
    public void ClearActiveLayer_SkipsEmptyLayer_WithoutAddingUndoStep()
    {
        using var vm = CreateMainViewModel();
        vm.HistoryViewModel.CanUndo.Should().BeFalse();

        vm.ClearActiveLayer();
        vm.HistoryViewModel.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void MainWindow_XAML_Wave3Hardening_ExportBindingsTokensAndA11y()
    {
        var xamlPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../../src/PixelForge.App/Views/MainWindow.axaml");
        if (!File.Exists(xamlPath))
        {
            xamlPath = Path.GetFullPath("src/PixelForge.App/Views/MainWindow.axaml");
        }

        var content = File.ReadAllText(xamlPath);
        var doc = XDocument.Parse(content);

        content.Should().NotContain("#0A0E17");
        content.Should().NotContain("HotKey=\"Tab\"");
        content.Should().NotContain("HotKey=\"Delete\"");
        content.Should().NotContain("HotKey=\"Ctrl+C\"");
        content.Should().NotContain("Property=\"Focusable\" Value=\"False\"");
        content.Should().NotContain("FontSize=\"7\"");
        content.Should().NotContain("FontSize=\"8\"");

        content.Should().Contain("ExportGifCommand");
        content.Should().Contain("ExportSpritesheetCommand");
        content.Should().Contain("ExportPngSequenceCommand");
        content.Should().Contain("Loc[Layers_Empty]");
        content.Should().Contain("Loc[Status_Busy]");
        content.Should().Contain("Loc[Ref_Overlay]");
        content.Should().Contain("LayerItemViewModel");
        content.Should().NotContain("IsChecked=\"{Binding CanvasViewModel.ReferenceOverlay.HasImage}\"");

        doc.Root.Should().NotBeNull();
    }
}
