using FluentAssertions;
using PixelForge.Core.Models;
using PixelForge.Core.Services;
using Xunit;

namespace PixelForge.Core.Tests;

public class ProjectSerializationTests : IDisposable
{
    private readonly string _tempDirectory;
    private readonly ProjectService _service = new();

    public ProjectSerializationTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "PixelForge_Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            try { Directory.Delete(_tempDirectory, true); } catch { }
        }
    }

    [Fact]
    public async Task SaveAndLoad_ValidProject_PreservesAllDataAccurately()
    {
        // Arrange
        var filePath = Path.Combine(_tempDirectory, "test_project.pxproj");
        var canvas = new PixelCanvas(16, 16);
        canvas.ActiveLayer!.Name = "Background";
        canvas.ActiveLayer.SetPixel(0, 0, PixelColor.Red);
        canvas.ActiveLayer.SetPixel(15, 15, PixelColor.Blue);

        var layer2 = canvas.AddLayer("Foreground");
        layer2.Opacity = 0.75f;
        layer2.SetPixel(5, 5, PixelColor.Green);

        var palette = new[] { PixelColor.Red, PixelColor.Green, PixelColor.Blue };
        var project = Project.FromCanvas(canvas, palette);

        // Act
        await _service.SaveProjectAsync(project, filePath);
        var loadedProject = await _service.LoadProjectAsync(filePath);
        var loadedCanvas = loadedProject.ToCanvas();

        // Assert
        loadedProject.Width.Should().Be(16);
        loadedProject.Height.Should().Be(16);
        loadedProject.Layers.Should().HaveCount(2);
        loadedProject.Palette.Should().HaveCount(3);

        loadedCanvas.Width.Should().Be(16);
        loadedCanvas.Height.Should().Be(16);
        loadedCanvas.Layers.Should().HaveCount(2);
        loadedCanvas.Layers[0].Name.Should().Be("Background");
        loadedCanvas.Layers[0].GetPixel(0, 0).Should().Be(PixelColor.Red);
        loadedCanvas.Layers[0].GetPixel(15, 15).Should().Be(PixelColor.Blue);
        loadedCanvas.Layers[1].Name.Should().Be("Foreground");
        loadedCanvas.Layers[1].Opacity.Should().BeApproximately(0.75f, 0.01f);
        loadedCanvas.Layers[1].GetPixel(5, 5).Should().Be(PixelColor.Green);
    }

    [Fact]
    public async Task LoadProject_NonExistentFile_ThrowsFileNotFoundException()
    {
        // Arrange
        var missingPath = Path.Combine(_tempDirectory, "does_not_exist.pxproj");

        // Act
        Func<Task> act = async () => await _service.LoadProjectAsync(missingPath);

        // Assert
        await act.Should().ThrowAsync<FileNotFoundException>();
    }

    [Fact]
    public async Task LoadProject_MalformedJson_ThrowsInvalidDataException()
    {
        // Arrange
        var corruptPath = Path.Combine(_tempDirectory, "corrupt.pxproj");
        await File.WriteAllTextAsync(corruptPath, "{ this is not valid json! }");

        // Act
        Func<Task> act = async () => await _service.LoadProjectAsync(corruptPath);

        // Assert
        await act.Should().ThrowAsync<InvalidDataException>();
    }

    [Fact]
    public async Task LoadProject_UnsupportedFormatVersion_ThrowsInvalidDataException()
    {
        // Arrange
        var invalidVersionPath = Path.Combine(_tempDirectory, "invalid_ver.pxproj");
        string json = """
        {
            "formatVersion": 999,
            "width": 16,
            "height": 16,
            "layers": [
                {
                    "name": "Layer 1",
                    "pixels": ""
                }
            ]
        }
        """;
        await File.WriteAllTextAsync(invalidVersionPath, json);

        // Act
        Func<Task> act = async () => await _service.LoadProjectAsync(invalidVersionPath);

        // Assert
        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*Unsupported project format version*");
    }

    [Fact]
    public async Task LoadProject_MismatchedPixelBuffer_ThrowsInvalidDataException()
    {
        // Arrange
        var corruptPath = Path.Combine(_tempDirectory, "mismatched_pixels.pxproj");
        string json = """
        {
            "formatVersion": 1,
            "width": 16,
            "height": 16,
            "layers": [
                {
                    "name": "Layer 1",
                    "pixels": "AAAAAA=="
                }
            ]
        }
        """;
        await File.WriteAllTextAsync(corruptPath, json);

        // Act
        Func<Task> act = async () => await _service.LoadProjectAsync(corruptPath);

        // Assert
        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*invalid pixel buffer size*");
    }

    [Fact]
    public async Task LoadProject_NoLayers_ThrowsInvalidDataException()
    {
        // Arrange
        var emptyLayersPath = Path.Combine(_tempDirectory, "no_layers.pxproj");
        string json = """
        {
            "formatVersion": 1,
            "width": 16,
            "height": 16,
            "layers": []
        }
        """;
        await File.WriteAllTextAsync(emptyLayersPath, json);

        // Act
        Func<Task> act = async () => await _service.LoadProjectAsync(emptyLayersPath);

        // Assert
        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*at least one layer*");
    }

    [Fact]
    public async Task AutosaveService_SaveAndEmergencyRecovery_WorksAsExpected()
    {
        // Arrange
        var customPath = Path.Combine(_tempDirectory, "autosave_test.pxproj");
        var autosaveService = new AutosaveService(_service, customPath);
        var canvas = new PixelCanvas(8, 8);
        canvas.ActiveLayer!.SetPixel(0, 0, PixelColor.Magenta);
        var project = Project.FromCanvas(canvas);

        // Act
        autosaveService.Start(() => project, TimeSpan.FromMinutes(5));
        await autosaveService.TriggerSaveAsync();

        // Assert
        autosaveService.HasEmergencyCopy.Should().BeTrue();
        var emergencyCopy = await autosaveService.LoadEmergencyCopyAsync();
        emergencyCopy.Should().NotBeNull();
        emergencyCopy!.Width.Should().Be(8);
        emergencyCopy.Height.Should().Be(8);

        // Act
        autosaveService.DeleteEmergencyCopy();
        autosaveService.HasEmergencyCopy.Should().BeFalse();

        autosaveService.Stop();
        await autosaveService.DisposeAsync();
    }

    [Fact]
    public async Task AutosaveService_WhenProviderThrows_RaisesAutosaveFailed()
    {
        // Arrange
        var customPath = Path.Combine(_tempDirectory, "autosave_err.pxproj");
        await using var autosaveService = new AutosaveService(_service, customPath);
        Exception? captured = null;
        autosaveService.AutosaveFailed += (_, ex) => captured = ex;

        autosaveService.Start(() => throw new InvalidOperationException("Provider failed"), TimeSpan.FromMinutes(5));

        // Act
        await autosaveService.TriggerSaveAsync();

        // Assert
        captured.Should().BeOfType<InvalidOperationException>();
        autosaveService.IsRunning.Should().BeTrue();
    }

    [Fact]
    public async Task AutosaveService_StopAndDisposeAsync_DoNotBlockAndStopRunning()
    {
        // Arrange
        var customPath = Path.Combine(_tempDirectory, "autosave_stop.pxproj");
        var autosaveService = new AutosaveService(_service, customPath);
        var project = Project.FromCanvas(new PixelCanvas(4, 4));
        autosaveService.Start(() => project, TimeSpan.FromMilliseconds(50));

        // Act
        autosaveService.Stop();
        var runningAfterStop = autosaveService.IsRunning;
        await autosaveService.DisposeAsync();

        // Assert
        runningAfterStop.Should().BeFalse();
        autosaveService.IsRunning.Should().BeFalse();
    }

    [Fact]
    public async Task AutosaveService_WhenSaveLockTimesOut_RaisesAutosaveFailed()
    {
        // Arrange
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saveStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockingService = new BlockingProjectService(saveStarted, gate.Task);
        var customPath = Path.Combine(_tempDirectory, "autosave_timeout.pxproj");
        await using var autosaveService = new AutosaveService(blockingService, customPath);

        var project = Project.FromCanvas(new PixelCanvas(4, 4));
        autosaveService.Start(() => project, TimeSpan.FromMinutes(5));

        Exception? captured = null;
        autosaveService.AutosaveFailed += (_, ex) => captured = ex;

        // Act: hold lock in first save while second save waits > 5s timeout
        var firstSaveTask = autosaveService.TriggerSaveAsync();
        await saveStarted.Task;

        var secondSaveTask = autosaveService.TriggerSaveAsync();
        await secondSaveTask;

        gate.SetResult();
        await firstSaveTask;

        // Assert
        captured.Should().BeOfType<TimeoutException>();
    }

    [Fact]
    public void ProjectService_ValidateProject_NullLayerName_ThrowsInvalidDataException()
    {
        // Arrange
        var project = new Project(4, 4) { FormatVersion = 1 };
        project.Layers.Add(new LayerData
        {
            Name = null!,
            Pixels = new byte[4 * 4 * 4]
        });

        // Act
        Action act = () => _service.ValidateProject(project);

        // Assert
        act.Should().Throw<InvalidDataException>()
            .WithMessage("*null name*");
    }

    [Fact]
    public async Task ProjectService_SaveProjectAsync_ConcurrentSaves_SucceedWithoutTempCollision()
    {
        // Arrange
        var filePath = Path.Combine(_tempDirectory, "concurrent.pxproj");
        var canvas = new PixelCanvas(8, 8);
        canvas.ActiveLayer!.SetPixel(2, 2, PixelColor.Cyan);
        var project = Project.FromCanvas(canvas);

        // Act
        var saves = Enumerable.Range(0, 6)
            .Select(_ => _service.SaveProjectAsync(project, filePath))
            .ToArray();
        await Task.WhenAll(saves);

        // Assert
        var leftoverTemps = Directory.GetFiles(_tempDirectory, "*.tmp");
        leftoverTemps.Should().BeEmpty();
        var loaded = await _service.LoadProjectAsync(filePath);
        loaded.Width.Should().Be(8);
    }

    private sealed class BlockingProjectService : IProjectService
    {
        private readonly TaskCompletionSource _started;
        private readonly Task _releaseGate;

        public BlockingProjectService(TaskCompletionSource started, Task releaseGate)
        {
            _started = started;
            _releaseGate = releaseGate;
        }

        public async Task SaveProjectAsync(Project project, string filePath, CancellationToken cancellationToken = default)
        {
            _started.TrySetResult();
            await _releaseGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        public Task<Project> LoadProjectAsync(string filePath, CancellationToken cancellationToken = default)
            => Task.FromResult(new Project(4, 4));

        public void ValidateProject(Project project) { }
    }
}
