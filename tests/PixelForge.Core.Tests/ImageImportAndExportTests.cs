using FluentAssertions;
using PixelForge.Core.History;
using PixelForge.Core.Models;
using PixelForge.Core.Services;
using SkiaSharp;
using Xunit;

namespace PixelForge.Core.Tests;

public class ImageImportAndExportTests : IDisposable
{
    private readonly string _tempDir;

    public ImageImportAndExportTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"PixelForgeImportTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task InspectAndLoadPng_PreservesUnpremultipliedRgbaPixels()
    {
        // Arrange
        var exportService = new ExportService();
        var importService = new ImageImportService();
        string path = Path.Combine(_tempDir, "sprite.png");

        var sourcePixels = new[]
        {
            new PixelColor(255, 0, 0, 255),
            new PixelColor(0, 255, 0, 128),
            new PixelColor(0, 0, 255, 255),
            PixelColor.Transparent
        };

        await exportService.ExportPngAsync(sourcePixels, 2, 2, path);

        // Act
        var metadata = await importService.InspectImageAsync(path);
        var decoded = await importService.LoadImageAsync(path);

        // Assert
        metadata.Width.Should().Be(2);
        metadata.Height.Should().Be(2);
        metadata.SourceExtension.Should().Be(".png");
        metadata.HasAlpha.Should().BeTrue();

        decoded.Width.Should().Be(2);
        decoded.Height.Should().Be(2);
        decoded.Pixels[0].Should().Be(new PixelColor(255, 0, 0, 255));
        decoded.Pixels[1].Should().Be(new PixelColor(0, 255, 0, 128));
        decoded.Pixels[2].Should().Be(new PixelColor(0, 0, 255, 255));
        decoded.Pixels[3].A.Should().Be(0);
    }

    [Fact]
    public async Task LoadImageAsync_WithResizeOptions_ScalesToTargetDimensions()
    {
        // Arrange
        var exportService = new ExportService();
        var importService = new ImageImportService();
        string path = Path.Combine(_tempDir, "large.png");

        var source = new PixelColor[100 * 50];
        Array.Fill(source, new PixelColor(40, 120, 220, 255));
        await exportService.ExportPngAsync(source, 100, 50, path);

        // Act
        var decoded = await importService.LoadImageAsync(
            path,
            new ImageImportOptions(20, 10, ImageImportScaleMode.NearestNeighbor));

        // Assert
        decoded.Width.Should().Be(20);
        decoded.Height.Should().Be(10);
        decoded.Pixels.Should().HaveCount(200);
        decoded.Pixels[0].Should().Be(new PixelColor(40, 120, 220, 255));
    }

    [Fact]
    public void FromBitmap_RejectsDimensionsExceeding4096()
    {
        // Arrange
        var importService = new ImageImportService();
        using var bitmap = new SKBitmap(16, 16);

        // Act
        Action act = () => importService.FromBitmap(
            bitmap,
            ".png",
            new ImageImportOptions(ImageImportService.MaxCanvasDimension + 1, 16));

        // Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void ComputeFitDimensions_PreservesAspectRatioWithinBound()
    {
        // Act
        var (w, h) = ImageImportService.ComputeFitDimensions(4000, 2000, 1000);

        // Assert
        w.Should().Be(1000);
        h.Should().Be(500);
    }

    [Fact]
    public async Task ExportJpegAndWebp_WritesDecodableFiles_AndFlattensJpegTransparencyToWhite()
    {
        // Arrange
        var exportService = new ExportService();
        var importService = new ImageImportService();
        string jpgPath = Path.Combine(_tempDir, "photo.jpg");
        string webpPath = Path.Combine(_tempDir, "sprite.webp");

        var pixels = new[]
        {
            PixelColor.Transparent,
            new PixelColor(0, 0, 255, 255),
            new PixelColor(255, 0, 0, 255),
            PixelColor.Transparent
        };

        // Act
        await exportService.ExportJpegAsync(pixels, 2, 2, jpgPath, scale: 1, quality: 95);
        await exportService.ExportWebpAsync(pixels, 2, 2, webpPath, scale: 1, quality: 100);

        var jpgDecoded = await importService.LoadImageAsync(jpgPath);
        var webpDecoded = await importService.LoadImageAsync(webpPath);

        // Assert
        jpgDecoded.Width.Should().Be(2);
        jpgDecoded.Height.Should().Be(2);
        jpgDecoded.Pixels[0].A.Should().Be(255);
        jpgDecoded.Pixels[0].R.Should().BeGreaterThan(200);
        jpgDecoded.Pixels[0].G.Should().BeGreaterThan(200);
        jpgDecoded.Pixels[0].B.Should().BeGreaterThan(200);

        webpDecoded.Width.Should().Be(2);
        webpDecoded.Height.Should().Be(2);
        webpDecoded.Pixels[0].A.Should().Be(0);
    }

    [Fact]
    public void CompositeUndoableCommand_WithResizeAddLayerAndFloatingSelection_UndoesAtomically()
    {
        // Arrange
        var canvas = new PixelCanvas(16, 16);
        var selection = new SelectionModel();
        var undo = new UndoRedoService();

        var importedPixels = new PixelColor[32 * 24];
        Array.Fill(importedPixels, PixelColor.Red);
        var newLayer = new Layer("Imported", 32, 24);

        var composite = new CompositeUndoableCommand("Import Layer", new IUndoableCommand[]
        {
            new ResizeCanvasCommand(canvas, 32, 24, CanvasAnchor.Center, ResizeMode.Anchor),
            new AddLayerCommand(canvas, newLayer),
            new SetFloatingSelectionCommand(selection, new SKRectI(0, 0, 32, 24), importedPixels)
        });

        // Act
        undo.ExecuteCommand(composite);

        // Assert Execute
        canvas.Width.Should().Be(32);
        canvas.Height.Should().Be(24);
        canvas.Layers.Should().HaveCount(2);
        selection.IsActive.Should().BeTrue();
        selection.IsFloating.Should().BeTrue();
        selection.Pixels.Should().HaveCount(32 * 24);

        // Act Undo
        undo.Undo();

        // Assert Undo
        canvas.Width.Should().Be(16);
        canvas.Height.Should().Be(16);
        canvas.Layers.Should().HaveCount(1);
        selection.IsActive.Should().BeFalse();
        selection.IsFloating.Should().BeFalse();

        // Act Redo
        undo.Redo();
        canvas.Width.Should().Be(32);
        canvas.Height.Should().Be(24);
        canvas.Layers.Should().HaveCount(2);
        selection.IsFloating.Should().BeTrue();
    }
}
