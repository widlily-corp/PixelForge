using FluentAssertions;
using PixelForge.Core.History;
using PixelForge.Core.Models;
using PixelForge.Core.Tools;
using SkiaSharp;
using Xunit;

namespace PixelForge.Core.Tests;

public class ToolTests
{
    private static ToolContext CreateContext(int width = 32, int height = 32)
    {
        var canvas = new PixelCanvas(width, height);
        var history = new UndoRedoService();
        return new ToolContext(canvas, canvas.ActiveLayer!, history, PixelColor.Red, PixelColor.Black);
    }

    [Fact]
    public void ToolContext_PropertiesAndEvents_WorkCorrectly()
    {
        // Arrange
        var ctx = CreateContext();
        PixelColor? pickedColor = null;
        ctx.PrimaryColorChanged += c => pickedColor = c;

        // Act
        ctx.PrimaryColor = PixelColor.Yellow;
        ctx.SecondaryColor = PixelColor.Green;
        var symPoints = ctx.GetSymmetricPoints(5, 5).ToList();

        // Assert
        pickedColor.Should().Be(PixelColor.Yellow);
        ctx.SecondaryColor.Should().Be(PixelColor.Green);
        symPoints.Should().ContainSingle();
    }

    [Fact]
    public void PencilTool_SingleClick_DrawsPixelAndCommitsToHistory()
    {
        // Arrange
        var ctx = CreateContext();
        var tool = new PencilTool();

        // Act
        tool.OnPointerDown(ctx, 5, 5);
        tool.OnPointerUp(ctx, 5, 5);

        // Assert
        ctx.ActiveLayer.GetPixel(5, 5).Should().Be(PixelColor.Red);
        ctx.History.CanUndo.Should().BeTrue();
    }

    [Fact]
    public void PencilTool_PointerMove_InterpolatesLineWithBresenham()
    {
        // Arrange
        var ctx = CreateContext();
        var tool = new PencilTool();

        // Act
        tool.OnPointerDown(ctx, 0, 0);
        tool.OnPointerMove(ctx, 2, 2);
        tool.OnPointerUp(ctx, 2, 2);

        // Assert
        ctx.ActiveLayer.GetPixel(0, 0).Should().Be(PixelColor.Red);
        ctx.ActiveLayer.GetPixel(1, 1).Should().Be(PixelColor.Red);
        ctx.ActiveLayer.GetPixel(2, 2).Should().Be(PixelColor.Red);
        tool.GetPreviewPixels(ctx).Should().BeEmpty();
    }

    [Fact]
    public void PencilTool_WithSymmetryX_DrawsMirroredPixels()
    {
        // Arrange
        var ctx = CreateContext(32, 32);
        ctx.SymmetryX = true;
        var tool = new PencilTool();

        // Act
        tool.OnPointerDown(ctx, 4, 10);
        tool.OnPointerUp(ctx, 4, 10);

        // Assert
        int expectedSymmetricX = 32 - 1 - 4; // 27
        ctx.ActiveLayer.GetPixel(4, 10).Should().Be(PixelColor.Red);
        ctx.ActiveLayer.GetPixel(expectedSymmetricX, 10).Should().Be(PixelColor.Red);
    }

    [Fact]
    public void PencilTool_WithSymmetryXY_DrawsFourMirroredPixels()
    {
        // Arrange
        var ctx = CreateContext(32, 32);
        ctx.SymmetryX = true;
        ctx.SymmetryY = true;
        var tool = new PencilTool();

        // Act
        tool.OnPointerDown(ctx, 2, 3);
        tool.OnPointerUp(ctx, 2, 3);

        // Assert
        int sx = 31 - 2;
        int sy = 31 - 3;
        ctx.ActiveLayer.GetPixel(2, 3).Should().Be(PixelColor.Red);
        ctx.ActiveLayer.GetPixel(sx, 3).Should().Be(PixelColor.Red);
        ctx.ActiveLayer.GetPixel(2, sy).Should().Be(PixelColor.Red);
        ctx.ActiveLayer.GetPixel(sx, sy).Should().Be(PixelColor.Red);
    }

    [Fact]
    public void EraserTool_ClearsPixelsToTransparent_WithUndo()
    {
        // Arrange
        var ctx = CreateContext();
        ctx.ActiveLayer.SetPixel(10, 10, PixelColor.Blue);
        var tool = new EraserTool();

        // Act
        tool.OnPointerDown(ctx, 10, 10);
        tool.OnPointerUp(ctx, 10, 10);

        // Assert
        ctx.ActiveLayer.GetPixel(10, 10).Should().Be(PixelColor.Transparent);
        ctx.History.CanUndo.Should().BeTrue();

        ctx.History.Undo();
        ctx.ActiveLayer.GetPixel(10, 10).Should().Be(PixelColor.Blue);
    }

    [Fact]
    public void EraserTool_PointerMove_InterpolatesAndErasesLine()
    {
        // Arrange
        var ctx = CreateContext();
        ctx.ActiveLayer.SetPixel(0, 0, PixelColor.Blue);
        ctx.ActiveLayer.SetPixel(1, 1, PixelColor.Blue);
        ctx.ActiveLayer.SetPixel(2, 2, PixelColor.Blue);
        var tool = new EraserTool();

        // Act
        tool.OnPointerDown(ctx, 0, 0);
        tool.OnPointerMove(ctx, 2, 2);
        tool.OnPointerUp(ctx, 2, 2);

        // Assert
        ctx.ActiveLayer.GetPixel(0, 0).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(1, 1).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(2, 2).Should().Be(PixelColor.Transparent);
        tool.GetPreviewPixels(ctx).Should().BeEmpty();
    }

    [Fact]
    public void EraserTool_WithSymmetry_ClearsMirroredPixels()
    {
        // Arrange
        var ctx = CreateContext(32, 32);
        ctx.SymmetryX = true;
        ctx.ActiveLayer.SetPixel(5, 5, PixelColor.Blue);
        ctx.ActiveLayer.SetPixel(26, 5, PixelColor.Blue);
        var tool = new EraserTool();

        // Act
        tool.OnPointerDown(ctx, 5, 5);
        tool.OnPointerUp(ctx, 5, 5);

        // Assert
        ctx.ActiveLayer.GetPixel(5, 5).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(26, 5).Should().Be(PixelColor.Transparent);
    }

    [Fact]
    public void FillTool_FillsBoundedArea_UsingBFS()
    {
        // Arrange
        var ctx = CreateContext(16, 16);
        for (int i = 0; i < 4; i++)
        {
            ctx.ActiveLayer.SetPixel(i, 0, PixelColor.Blue);
            ctx.ActiveLayer.SetPixel(i, 3, PixelColor.Blue);
            ctx.ActiveLayer.SetPixel(0, i, PixelColor.Blue);
            ctx.ActiveLayer.SetPixel(3, i, PixelColor.Blue);
        }

        ctx.PrimaryColor = PixelColor.Yellow;
        var tool = new FillTool();

        // Act
        tool.OnPointerDown(ctx, 1, 1);
        tool.OnPointerMove(ctx, 1, 1);
        tool.OnPointerUp(ctx, 1, 1);

        // Assert
        ctx.ActiveLayer.GetPixel(1, 1).Should().Be(PixelColor.Yellow);
        ctx.ActiveLayer.GetPixel(2, 2).Should().Be(PixelColor.Yellow);
        ctx.ActiveLayer.GetPixel(0, 0).Should().Be(PixelColor.Blue);
        ctx.ActiveLayer.GetPixel(3, 3).Should().Be(PixelColor.Blue);
        ctx.ActiveLayer.GetPixel(5, 5).Should().Be(PixelColor.Transparent);
        tool.GetPreviewPixels(ctx).Should().BeEmpty();
    }

    [Fact]
    public void FillTool_ClickingSameColor_IsNoOp()
    {
        // Arrange
        var ctx = CreateContext(16, 16);
        ctx.PrimaryColor = PixelColor.Transparent;
        var tool = new FillTool();

        // Act
        tool.OnPointerDown(ctx, 0, 0);

        // Assert
        ctx.History.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void FillTool_WithSymmetry_FillsSymmetricRegions()
    {
        // Arrange
        var ctx = CreateContext(32, 32);
        ctx.SymmetryX = true;
        ctx.ActiveLayer.Clear(PixelColor.Black);
        ctx.PrimaryColor = PixelColor.Green;
        var tool = new FillTool();

        // Act
        tool.OnPointerDown(ctx, 0, 0);

        // Assert
        ctx.ActiveLayer.GetPixel(0, 0).Should().Be(PixelColor.Green);
        ctx.ActiveLayer.GetPixel(31, 0).Should().Be(PixelColor.Green);
        ctx.ActiveLayer.GetPixel(15, 15).Should().Be(PixelColor.Green);
    }

    [Fact]
    public void EyedropperTool_PicksColorFromActiveLayerAndComposite()
    {
        // Arrange
        var ctx = CreateContext();
        ctx.ActiveLayer.SetPixel(7, 7, PixelColor.Magenta);
        var tool = new EyedropperTool();

        // Act
        tool.OnPointerDown(ctx, 7, 7);
        tool.OnPointerMove(ctx, 7, 7);
        tool.OnPointerUp(ctx, 7, 7);

        // Assert
        ctx.PrimaryColor.Should().Be(PixelColor.Magenta);
        tool.GetPreviewPixels(ctx).Should().BeEmpty();
    }

    [Fact]
    public void EyedropperTool_WhenActiveLayerTransparent_PicksFromUnderlyingLayer()
    {
        // Arrange
        var canvas = new PixelCanvas(16, 16);
        var bottom = canvas.ActiveLayer!;
        bottom.SetPixel(3, 3, PixelColor.Orange);

        var top = canvas.AddLayer("Top");
        var history = new UndoRedoService();
        var ctx = new ToolContext(canvas, top, history);
        var tool = new EyedropperTool();

        // Act
        tool.OnPointerDown(ctx, 3, 3);
        tool.OnPointerUp(ctx, 3, 3);

        // Assert
        ctx.PrimaryColor.Should().Be(PixelColor.Orange);
    }

    [Fact]
    public void LineTool_ShowsPreviewDuringDrag_AndCommitsOnPointerUp()
    {
        // Arrange
        var ctx = CreateContext();
        ctx.PrimaryColor = PixelColor.Green;
        var tool = new LineTool();

        // Act
        tool.OnPointerDown(ctx, 0, 0);
        tool.OnPointerMove(ctx, 4, 0);
        var preview = tool.GetPreviewPixels(ctx);

        // Assert preview
        preview.Should().HaveCount(5);
        ctx.ActiveLayer.GetPixel(2, 0).Should().Be(PixelColor.Transparent);

        // Act pointer up
        tool.OnPointerUp(ctx, 4, 0);

        // Assert commit
        ctx.ActiveLayer.GetPixel(0, 0).Should().Be(PixelColor.Green);
        ctx.ActiveLayer.GetPixel(1, 0).Should().Be(PixelColor.Green);
        ctx.ActiveLayer.GetPixel(2, 0).Should().Be(PixelColor.Green);
        ctx.ActiveLayer.GetPixel(3, 0).Should().Be(PixelColor.Green);
        ctx.ActiveLayer.GetPixel(4, 0).Should().Be(PixelColor.Green);
        tool.GetPreviewPixels(ctx).Should().BeEmpty();
    }

    [Fact]
    public void RectangleTool_OutlineMode_DrawsOnlyBorders()
    {
        // Arrange
        var ctx = CreateContext(16, 16);
        ctx.PrimaryColor = PixelColor.White;
        var tool = new RectangleTool(isFilled: false);

        // Act
        tool.OnPointerDown(ctx, 2, 2);
        tool.OnPointerMove(ctx, 5, 5);
        var preview = tool.GetPreviewPixels(ctx);
        preview.Should().NotBeEmpty();

        tool.OnPointerUp(ctx, 5, 5);

        // Assert borders
        ctx.ActiveLayer.GetPixel(2, 2).Should().Be(PixelColor.White);
        ctx.ActiveLayer.GetPixel(5, 5).Should().Be(PixelColor.White);
        ctx.ActiveLayer.GetPixel(2, 5).Should().Be(PixelColor.White);
        ctx.ActiveLayer.GetPixel(5, 2).Should().Be(PixelColor.White);
        // Interior untouched
        ctx.ActiveLayer.GetPixel(3, 3).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(4, 4).Should().Be(PixelColor.Transparent);
    }

    [Fact]
    public void RectangleTool_FilledMode_DrawsBordersAndInterior()
    {
        // Arrange
        var ctx = CreateContext(16, 16);
        ctx.PrimaryColor = PixelColor.White;
        var tool = new RectangleTool(isFilled: true);

        // Act
        tool.OnPointerDown(ctx, 2, 2);
        tool.OnPointerUp(ctx, 4, 4);

        // Assert
        for (int y = 2; y <= 4; y++)
        {
            for (int x = 2; x <= 4; x++)
            {
                ctx.ActiveLayer.GetPixel(x, y).Should().Be(PixelColor.White);
            }
        }
    }

    [Fact]
    public void EllipseTool_OutlineMode_DrawsSymmetricBoundary()
    {
        // Arrange
        var ctx = CreateContext(16, 16);
        ctx.PrimaryColor = PixelColor.Yellow;
        var tool = new EllipseTool(isFilled: false);

        // Act
        tool.OnPointerDown(ctx, 4, 4);
        tool.OnPointerMove(ctx, 10, 10);
        var preview = tool.GetPreviewPixels(ctx);
        preview.Should().NotBeEmpty();

        tool.OnPointerUp(ctx, 10, 10);

        // Assert tips
        ctx.ActiveLayer.GetPixel(7, 4).Should().Be(PixelColor.Yellow);
        ctx.ActiveLayer.GetPixel(7, 10).Should().Be(PixelColor.Yellow);
        ctx.ActiveLayer.GetPixel(4, 7).Should().Be(PixelColor.Yellow);
        ctx.ActiveLayer.GetPixel(10, 7).Should().Be(PixelColor.Yellow);
        ctx.ActiveLayer.GetPixel(7, 7).Should().Be(PixelColor.Transparent);
    }

    [Fact]
    public void EllipseTool_FilledMode_DrawsInteriorPixels()
    {
        // Arrange
        var ctx = CreateContext(16, 16);
        ctx.PrimaryColor = PixelColor.Yellow;
        var tool = new EllipseTool(isFilled: true);

        // Act
        tool.OnPointerDown(ctx, 4, 4);
        tool.OnPointerUp(ctx, 10, 10);

        // Assert center is filled
        ctx.ActiveLayer.GetPixel(7, 7).Should().Be(PixelColor.Yellow);
    }

    [Fact]
    public void EllipseTool_DegenerateLines_DrawsCorrectly()
    {
        // Arrange
        var ctx = CreateContext(16, 16);
        ctx.PrimaryColor = PixelColor.Red;
        var tool = new EllipseTool(isFilled: false);

        // Act 1xN line
        tool.OnPointerDown(ctx, 5, 2);
        tool.OnPointerUp(ctx, 5, 6);

        // Assert
        for (int y = 2; y <= 6; y++)
        {
            ctx.ActiveLayer.GetPixel(5, y).Should().Be(PixelColor.Red);
        }

        // Act Nx1 line
        tool.OnPointerDown(ctx, 1, 8);
        tool.OnPointerUp(ctx, 4, 8);

        // Assert
        for (int x = 1; x <= 4; x++)
        {
            ctx.ActiveLayer.GetPixel(x, 8).Should().Be(PixelColor.Red);
        }
    }

    [Fact]
    public void SelectionTool_SelectCutCopyPasteAndMove_Workflow()
    {
        // Arrange
        var ctx = CreateContext(16, 16);
        ctx.ActiveLayer.SetPixel(2, 2, PixelColor.Red);
        ctx.ActiveLayer.SetPixel(3, 2, PixelColor.Green);
        var tool = new SelectionTool();

        // 1. Select region (2,2) to (3,3)
        tool.OnPointerDown(ctx, 2, 2);
        var selectingPreview = tool.GetPreviewPixels(ctx);
        selectingPreview.Should().NotBeEmpty();

        tool.OnPointerMove(ctx, 3, 3);
        tool.OnPointerUp(ctx, 3, 3);

        ctx.Selection.IsActive.Should().BeTrue();
        ctx.Selection.Bounds.Width.Should().Be(2);
        ctx.Selection.Bounds.Height.Should().Be(2);

        // 2. Copy
        tool.Copy(ctx);
        SelectionTool.Clipboard.Should().NotBeNull();
        SelectionTool.Clipboard!.Value.Width.Should().Be(2);
        SelectionTool.Clipboard!.Value.Height.Should().Be(2);

        // 3. Delete
        tool.Delete(ctx);
        ctx.ActiveLayer.GetPixel(2, 2).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(3, 2).Should().Be(PixelColor.Transparent);

        // 4. Paste
        tool.Paste(ctx);
        ctx.Selection.IsActive.Should().BeTrue();
        ctx.Selection.IsFloating.Should().BeTrue();

        var floatingPreview = tool.GetPreviewPixels(ctx);
        floatingPreview.Should().NotBeEmpty();

        // 5. Move floating selection
        tool.OnPointerDown(ctx, ctx.Selection.Bounds.Left, ctx.Selection.Bounds.Top);
        tool.OnPointerMove(ctx, ctx.Selection.Bounds.Left + 2, ctx.Selection.Bounds.Top + 2);
        tool.OnPointerUp(ctx, ctx.Selection.Bounds.Left + 2, ctx.Selection.Bounds.Top + 2);

        // 6. Stamp
        tool.Stamp(ctx);
        ctx.Selection.IsFloating.Should().BeFalse();

        // 7. Cut workflow
        tool.OnPointerDown(ctx, 0, 0);
        tool.OnPointerUp(ctx, 1, 1);
        tool.Cut(ctx);
        ctx.Selection.IsActive.Should().BeFalse();

        // 8. Deselect
        tool.Deselect(ctx);
    }

    #region Alpha-Lock, Selection Bounds, and Floating Selection Transformation Tests

    [Fact]
    public void PencilTool_WithAlphaLock_DoesNotPaintTransparentPixels_AndSupportsUndoRedo()
    {
        var ctx = CreateContext(16, 16);
        ctx.ActiveLayer.SetPixel(2, 2, PixelColor.Blue);
        ctx.ActiveLayer.IsAlphaLocked = true;
        var tool = new PencilTool();

        // Act: Draw across (1, 2) to (3, 2)
        tool.OnPointerDown(ctx, 1, 2);
        tool.OnPointerMove(ctx, 3, 2);
        tool.OnPointerUp(ctx, 3, 2);

        // Assert: (1, 2) and (3, 2) were transparent, so remain transparent.
        // (2, 2) was opaque Blue, so becomes Red (PrimaryColor).
        ctx.ActiveLayer.GetPixel(1, 2).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(2, 2).Should().Be(PixelColor.Red);
        ctx.ActiveLayer.GetPixel(3, 2).Should().Be(PixelColor.Transparent);

        // Undo
        ctx.History.Undo();
        ctx.ActiveLayer.GetPixel(2, 2).Should().Be(PixelColor.Blue);

        // Redo
        ctx.History.Redo();
        ctx.ActiveLayer.GetPixel(2, 2).Should().Be(PixelColor.Red);
    }

    [Fact]
    public void LineTool_WithAlphaLock_DoesNotPaintTransparentPixels_AndSupportsUndoRedo()
    {
        var ctx = CreateContext(16, 16);
        ctx.ActiveLayer.SetPixel(4, 5, PixelColor.Green);
        ctx.ActiveLayer.IsAlphaLocked = true;
        var tool = new LineTool();

        // Preview check
        tool.OnPointerDown(ctx, 2, 5);
        tool.OnPointerMove(ctx, 6, 5);
        var preview = tool.GetPreviewPixels(ctx);
        preview.Should().ContainSingle(p => p.X == 4 && p.Y == 5);

        // Act
        tool.OnPointerUp(ctx, 6, 5);

        // Assert
        ctx.ActiveLayer.GetPixel(2, 5).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(3, 5).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(4, 5).Should().Be(PixelColor.Red);
        ctx.ActiveLayer.GetPixel(5, 5).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(6, 5).Should().Be(PixelColor.Transparent);

        // Undo
        ctx.History.Undo();
        ctx.ActiveLayer.GetPixel(4, 5).Should().Be(PixelColor.Green);

        // Redo
        ctx.History.Redo();
        ctx.ActiveLayer.GetPixel(4, 5).Should().Be(PixelColor.Red);
    }

    [Fact]
    public void RectangleTool_WithAlphaLock_DoesNotPaintTransparentPixels_OutlineAndFilled()
    {
        var ctx = CreateContext(16, 16);
        ctx.ActiveLayer.SetPixel(3, 3, PixelColor.Yellow);
        ctx.ActiveLayer.SetPixel(4, 4, PixelColor.Yellow);
        ctx.ActiveLayer.IsAlphaLocked = true;

        // Outline rectangle covering (2, 2) to (5, 5)
        var outlineTool = new RectangleTool(isFilled: false);
        outlineTool.OnPointerDown(ctx, 2, 2);
        outlineTool.OnPointerUp(ctx, 5, 5);

        ctx.ActiveLayer.GetPixel(2, 2).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(5, 5).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(3, 3).Should().Be(PixelColor.Yellow);

        // Filled rectangle covering (2, 2) to (5, 5)
        var filledTool = new RectangleTool(isFilled: true);
        filledTool.OnPointerDown(ctx, 2, 2);
        filledTool.OnPointerUp(ctx, 5, 5);

        // (3, 3) and (4, 4) were opaque Yellow, so painted Red.
        // Other pixels in (2, 2) to (5, 5) were transparent, so remain transparent.
        ctx.ActiveLayer.GetPixel(2, 2).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(3, 3).Should().Be(PixelColor.Red);
        ctx.ActiveLayer.GetPixel(4, 4).Should().Be(PixelColor.Red);
        ctx.ActiveLayer.GetPixel(5, 5).Should().Be(PixelColor.Transparent);

        // Undo
        ctx.History.Undo();
        ctx.ActiveLayer.GetPixel(3, 3).Should().Be(PixelColor.Yellow);
        ctx.ActiveLayer.GetPixel(4, 4).Should().Be(PixelColor.Yellow);
    }

    [Fact]
    public void EllipseTool_WithAlphaLock_DoesNotPaintTransparentPixels()
    {
        var ctx = CreateContext(16, 16);
        ctx.ActiveLayer.SetPixel(3, 3, PixelColor.Blue);
        ctx.ActiveLayer.IsAlphaLocked = true;

        var tool = new EllipseTool(isFilled: true);
        tool.OnPointerDown(ctx, 1, 1);
        tool.OnPointerUp(ctx, 5, 5);

        // (3, 3) was opaque -> becomes Red.
        // (1, 1) was transparent -> remains Transparent.
        ctx.ActiveLayer.GetPixel(3, 3).Should().Be(PixelColor.Red);
        ctx.ActiveLayer.GetPixel(1, 1).Should().Be(PixelColor.Transparent);

        // Undo
        ctx.History.Undo();
        ctx.ActiveLayer.GetPixel(3, 3).Should().Be(PixelColor.Blue);
    }

    [Fact]
    public void FillTool_WithAlphaLock_DoesNotPaintTransparentPixels()
    {
        var ctx = CreateContext(16, 16);
        ctx.ActiveLayer.SetPixel(4, 4, PixelColor.Green);
        ctx.ActiveLayer.SetPixel(4, 5, PixelColor.Green);
        ctx.ActiveLayer.IsAlphaLocked = true;
        var tool = new FillTool();

        // 1. Try filling transparent seed (0, 0)
        tool.OnPointerDown(ctx, 0, 0);
        ctx.ActiveLayer.GetPixel(0, 0).Should().Be(PixelColor.Transparent);
        ctx.History.CanUndo.Should().BeFalse();

        // 2. Fill opaque Green seed (4, 4)
        tool.OnPointerDown(ctx, 4, 4);
        ctx.ActiveLayer.GetPixel(4, 4).Should().Be(PixelColor.Red);
        ctx.ActiveLayer.GetPixel(4, 5).Should().Be(PixelColor.Red);
        ctx.ActiveLayer.GetPixel(4, 6).Should().Be(PixelColor.Transparent);

        // Undo
        ctx.History.Undo();
        ctx.ActiveLayer.GetPixel(4, 4).Should().Be(PixelColor.Green);
        ctx.ActiveLayer.GetPixel(4, 5).Should().Be(PixelColor.Green);
    }

    [Fact]
    public void DitherBrushTool_WithAlphaLock_DoesNotPaintTransparentPixels()
    {
        var ctx = CreateContext(16, 16);
        ctx.ActiveLayer.SetPixel(2, 2, PixelColor.Blue);
        ctx.ActiveLayer.IsAlphaLocked = true;
        var tool = new DitherBrushTool();

        tool.OnPointerDown(ctx, 2, 2);
        tool.OnPointerMove(ctx, 3, 2);
        tool.OnPointerUp(ctx, 3, 2);

        // (2, 2) was opaque -> painted
        ctx.ActiveLayer.GetPixel(2, 2).Should().NotBe(PixelColor.Transparent);
        // (3, 2) was transparent -> untouched
        ctx.ActiveLayer.GetPixel(3, 2).Should().Be(PixelColor.Transparent);

        // Undo
        ctx.History.Undo();
        ctx.ActiveLayer.GetPixel(2, 2).Should().Be(PixelColor.Blue);
    }

    [Fact]
    public void EraserTool_WithActiveSelection_OnlyErasesInsideSelection_WithUndoRedo()
    {
        var ctx = CreateContext(16, 16);
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                ctx.ActiveLayer.SetPixel(x, y, PixelColor.Green);
            }
        }

        ctx.Selection.Select(new SKRectI(4, 4, 8, 8)); // Active selection [4..7] x [4..7]
        var eraser = new EraserTool();

        // Stroke diagonally across canvas from (0, 0) to (12, 12)
        eraser.OnPointerDown(ctx, 0, 0);
        eraser.OnPointerMove(ctx, 12, 12);
        eraser.OnPointerUp(ctx, 12, 12);

        // Outside selection: (0, 0), (2, 2), (3, 3), (8, 8) must remain Green
        ctx.ActiveLayer.GetPixel(0, 0).Should().Be(PixelColor.Green);
        ctx.ActiveLayer.GetPixel(2, 2).Should().Be(PixelColor.Green);
        ctx.ActiveLayer.GetPixel(3, 3).Should().Be(PixelColor.Green);
        ctx.ActiveLayer.GetPixel(8, 8).Should().Be(PixelColor.Green);

        // Inside selection: (4, 4), (5, 5), (6, 6), (7, 7) must be erased to Transparent
        ctx.ActiveLayer.GetPixel(4, 4).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(5, 5).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(6, 6).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(7, 7).Should().Be(PixelColor.Transparent);

        // Undo
        ctx.History.Undo();
        ctx.ActiveLayer.GetPixel(4, 4).Should().Be(PixelColor.Green);
        ctx.ActiveLayer.GetPixel(5, 5).Should().Be(PixelColor.Green);

        // Redo
        ctx.History.Redo();
        ctx.ActiveLayer.GetPixel(4, 4).Should().Be(PixelColor.Transparent);
    }

    [Fact]
    public void LineTool_WithActiveSelection_OnlyDrawsInsideSelection_WithUndoRedo()
    {
        var ctx = CreateContext(16, 16);
        ctx.Selection.Select(new SKRectI(4, 4, 8, 8)); // Active selection [4..7] x [4..7]
        var line = new LineTool();

        // Preview check: line from (0, 5) to (10, 5)
        line.OnPointerDown(ctx, 0, 5);
        line.OnPointerMove(ctx, 10, 5);
        var preview = line.GetPreviewPixels(ctx);
        preview.Should().OnlyContain(p => p.X >= 4 && p.X < 8 && p.Y == 5);

        // Commit stroke
        line.OnPointerUp(ctx, 10, 5);

        // Outside selection: x < 4 and x >= 8 must remain transparent
        ctx.ActiveLayer.GetPixel(0, 5).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(3, 5).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(8, 5).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(10, 5).Should().Be(PixelColor.Transparent);

        // Inside selection: x in [4..7] must be Red
        for (int x = 4; x < 8; x++)
        {
            ctx.ActiveLayer.GetPixel(x, 5).Should().Be(PixelColor.Red);
        }

        // Undo
        ctx.History.Undo();
        ctx.ActiveLayer.GetPixel(5, 5).Should().Be(PixelColor.Transparent);

        // Redo
        ctx.History.Redo();
        ctx.ActiveLayer.GetPixel(5, 5).Should().Be(PixelColor.Red);
    }

    [Fact]
    public void RectangleTool_WithActiveSelection_OnlyDrawsInsideSelection()
    {
        var ctx = CreateContext(16, 16);
        ctx.Selection.Select(new SKRectI(4, 4, 8, 8));

        var rectTool = new RectangleTool(isFilled: true);
        rectTool.OnPointerDown(ctx, 1, 1);
        rectTool.OnPointerUp(ctx, 10, 10);

        // Only pixels within [4..7] x [4..7] should be painted Red
        ctx.ActiveLayer.GetPixel(1, 1).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(3, 3).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(4, 4).Should().Be(PixelColor.Red);
        ctx.ActiveLayer.GetPixel(7, 7).Should().Be(PixelColor.Red);
        ctx.ActiveLayer.GetPixel(8, 8).Should().Be(PixelColor.Transparent);
    }

    [Fact]
    public void EllipseTool_WithActiveSelection_OnlyDrawsInsideSelection()
    {
        var ctx = CreateContext(16, 16);
        ctx.Selection.Select(new SKRectI(4, 4, 8, 8));

        var ellipseTool = new EllipseTool(isFilled: true);
        ellipseTool.OnPointerDown(ctx, 1, 1);
        ellipseTool.OnPointerUp(ctx, 10, 10);

        // Pixels outside selection must remain transparent
        ctx.ActiveLayer.GetPixel(1, 1).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(3, 3).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(8, 8).Should().Be(PixelColor.Transparent);
    }

    [Fact]
    public void FloatingSelection_FlipAndRotate_TransformsBuffer_WithUndoRedo()
    {
        var selection = new SelectionModel();
        // 3x2 rectangle
        int w = 3;
        int h = 2;
        var pixels = new PixelColor[]
        {
            PixelColor.Red, PixelColor.Green, PixelColor.Blue,
            PixelColor.Yellow, PixelColor.Cyan, PixelColor.Magenta
        };

        selection.Select(new SKRectI(2, 2, 2 + w, 2 + h), pixels);
        selection.IsFloating = true;

        var history = new UndoRedoService();

        // 1. Flip Horizontal
        var flipH = new FlipFloatingSelectionCommand(selection, FlipDirection.Horizontal);
        history.ExecuteCommand(flipH);

        selection.Pixels[0].Should().Be(PixelColor.Blue);
        selection.Pixels[1].Should().Be(PixelColor.Green);
        selection.Pixels[2].Should().Be(PixelColor.Red);
        selection.Pixels[3].Should().Be(PixelColor.Magenta);
        selection.Pixels[4].Should().Be(PixelColor.Cyan);
        selection.Pixels[5].Should().Be(PixelColor.Yellow);

        history.Undo();
        selection.Pixels[0].Should().Be(PixelColor.Red);
        selection.Pixels[2].Should().Be(PixelColor.Blue);

        history.Redo();
        selection.Pixels[0].Should().Be(PixelColor.Blue);

        // Undo flip before testing rotate
        history.Undo();

        // 2. Rotate 90 CW (swaps 3x2 to 2x3)
        var rotCW = new RotateFloatingSelectionCommand(selection, RotationAngle.Rotate90CW);
        history.ExecuteCommand(rotCW);

        selection.Bounds.Width.Should().Be(2);
        selection.Bounds.Height.Should().Be(3);
        selection.Pixels.Length.Should().Be(6);

        // Rotated 90 CW:
        // (0,0) was (0,1)=Yellow; (1,0) was (0,0)=Red
        // (0,1) was (1,1)=Cyan;   (1,1) was (1,0)=Green
        // (0,2) was (2,1)=Magenta; (1,2) was (2,0)=Blue
        selection.Pixels[0].Should().Be(PixelColor.Yellow);
        selection.Pixels[1].Should().Be(PixelColor.Red);
        selection.Pixels[2].Should().Be(PixelColor.Cyan);
        selection.Pixels[3].Should().Be(PixelColor.Green);
        selection.Pixels[4].Should().Be(PixelColor.Magenta);
        selection.Pixels[5].Should().Be(PixelColor.Blue);

        // Undo
        history.Undo();
        selection.Bounds.Width.Should().Be(3);
        selection.Bounds.Height.Should().Be(2);
        selection.Pixels[0].Should().Be(PixelColor.Red);
        selection.Pixels[1].Should().Be(PixelColor.Green);

        // Redo
        history.Redo();
        selection.Bounds.Width.Should().Be(2);
        selection.Bounds.Height.Should().Be(3);
        selection.Pixels[0].Should().Be(PixelColor.Yellow);

        // 3. SelectionModel helper methods
        selection.Rotate(RotationAngle.Rotate180);
        selection.Bounds.Width.Should().Be(2);
        selection.Bounds.Height.Should().Be(3);
    }

    [Fact]
    public void ToolContext_SymmetryAxisMoveOnEvenCanvas_HasNoOnePixelJump_AndChecksBoundsPerPoint()
    {
        var ctx = CreateContext(16, 16);
        ctx.SymmetryX = true;

        ctx.SymmetryAxisX = 8; // default center: x=2 -> 13
        ctx.GetSymmetricX(2).Should().Be(13);

        ctx.SymmetryAxisX = 7; // shift 1px left -> reflected shifts 2px left (11, not 12)
        ctx.GetSymmetricX(2).Should().Be(11);

        ctx.SymmetryAxisX = 9; // shift 1px right -> reflected shifts 2px right (15)
        ctx.GetSymmetricX(2).Should().Be(15);

        // Independent per-point bounds: (-1, 5) is out of bounds, but with SymmetryAxisX=2 its reflection (4, 5) is in bounds
        ctx.SymmetryAxisX = 2;
        var points = new List<(int X, int Y)>();
        ctx.ForEachSymmetricPoint(-1, 5, (px, py) => points.Add((px, py)));
        points.Should().ContainSingle().Which.Should().Be((4, 5));
    }

    [Fact]
    public void FillTool_GlobalReplace_WithFloatingSelectionAndDifferentSeedColors_RespectsOffsetAndBothColors()
    {
        var ctx = CreateContext(12, 12);
        ctx.SymmetryX = true;
        ctx.SymmetryAxisX = 6;
        ctx.FillContiguous = false;
        ctx.PrimaryColor = PixelColor.Green;

        // Floating selection covers [2..10) x [2..6) via Offset
        var mask = new bool[8 * 4];
        Array.Fill(mask, true);
        mask[0] = false; // Exclude (2, 2) via mask
        ctx.Selection.Select(new SKRectI(0, 0, 8, 4), mask: mask);
        ctx.Selection.IsFloating = true;
        ctx.Selection.OffsetX = 2;
        ctx.Selection.OffsetY = 2;

        // Left seed is Red, right symmetric seed is Blue
        ctx.ActiveLayer.SetPixel(2, 2, PixelColor.Red);  // Unmasked corner -> untouched
        ctx.ActiveLayer.SetPixel(3, 3, PixelColor.Red);  // Seed 1 (Red)
        ctx.ActiveLayer.SetPixel(4, 3, PixelColor.Red);
        ctx.ActiveLayer.SetPixel(8, 3, PixelColor.Blue); // Seed 2 (Blue, symmetric of x=3 around 6 is 11-3=8)
        ctx.ActiveLayer.SetPixel(9, 4, PixelColor.Blue);
        ctx.ActiveLayer.SetPixel(0, 0, PixelColor.Red);  // Outside selection -> untouched

        var fill = new FillTool();
        fill.OnPointerDown(ctx, 3, 3);

        ctx.ActiveLayer.GetPixel(2, 2).Should().Be(PixelColor.Red);
        ctx.ActiveLayer.GetPixel(3, 3).Should().Be(PixelColor.Green);
        ctx.ActiveLayer.GetPixel(4, 3).Should().Be(PixelColor.Green);
        ctx.ActiveLayer.GetPixel(8, 3).Should().Be(PixelColor.Green);
        ctx.ActiveLayer.GetPixel(9, 4).Should().Be(PixelColor.Green);
        ctx.ActiveLayer.GetPixel(0, 0).Should().Be(PixelColor.Red);
    }

    [Fact]
    public void SelectionTool_MaskAndUndoRedo_LiftStampDelete_AreReversibleAndRespectAlphaLock()
    {
        var ctx = CreateContext(10, 10);
        ctx.ActiveLayer.SetPixel(1, 1, PixelColor.Red);
        ctx.ActiveLayer.SetPixel(2, 1, PixelColor.Blue); // Masked out

        var mask = new[] { true, false, false, false };
        ctx.Selection.Select(new SKRectI(1, 1, 3, 3), mask: mask);

        var tool = new SelectionTool();

        // 1. Lift respects mask and is undoable
        tool.Lift(ctx);
        ctx.Selection.IsFloating.Should().BeTrue();
        ctx.ActiveLayer.GetPixel(1, 1).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(2, 1).Should().Be(PixelColor.Blue);

        ctx.History.Undo();
        ctx.Selection.IsFloating.Should().BeFalse();
        ctx.ActiveLayer.GetPixel(1, 1).Should().Be(PixelColor.Red);

        ctx.History.Redo();
        ctx.Selection.IsFloating.Should().BeTrue();
        ctx.ActiveLayer.GetPixel(1, 1).Should().Be(PixelColor.Transparent);

        // 2. Move & Stamp on alpha-locked layer skips transparent destination without recording bogus delta
        ctx.Selection.OffsetX = 4;
        ctx.Selection.OffsetY = 4; // Destination (5,5) is transparent
        ctx.ActiveLayer.IsAlphaLocked = true;
        tool.Stamp(ctx);
        ctx.ActiveLayer.GetPixel(5, 5).Should().Be(PixelColor.Transparent);
        ctx.Selection.IsFloating.Should().BeFalse();

        // Undo Stamp restores floating state
        ctx.History.Undo();
        ctx.Selection.IsFloating.Should().BeTrue();
        ctx.Selection.OffsetX.Should().Be(4);

        // Stamp with alpha lock off writes pixel and is undoable
        ctx.ActiveLayer.IsAlphaLocked = false;
        tool.Stamp(ctx);
        ctx.ActiveLayer.GetPixel(5, 5).Should().Be(PixelColor.Red);

        // 3. Delete on masked selection only deletes masked pixel and is undoable
        ctx.Selection.Select(new SKRectI(1, 1, 3, 3), mask: mask);
        ctx.ActiveLayer.SetPixel(1, 1, PixelColor.Yellow);
        tool.Delete(ctx);
        ctx.ActiveLayer.GetPixel(1, 1).Should().Be(PixelColor.Transparent);
        ctx.ActiveLayer.GetPixel(2, 1).Should().Be(PixelColor.Blue);
        ctx.Selection.IsActive.Should().BeFalse();

        ctx.History.Undo();
        ctx.Selection.IsActive.Should().BeTrue();
        ctx.ActiveLayer.GetPixel(1, 1).Should().Be(PixelColor.Yellow);
    }

    [Fact]
    public void SelectionTool_OutOfBoundsDragAndPreview_DoesNotClampToOnePixelEdgeAndClipsPreview()
    {
        var ctx = CreateContext(8, 8);
        var tool = new SelectionTool();

        // Drag completely outside canvas
        tool.OnPointerDown(ctx, -5, -5);
        tool.OnPointerMove(ctx, -2, -2);
        tool.GetPreviewPixels(ctx).Should().BeEmpty();
        tool.OnPointerUp(ctx, -2, -2);
        ctx.Selection.IsActive.Should().BeFalse();

        // Partially overlapping drag clips preview to canvas bounds
        tool.OnPointerDown(ctx, -2, -2);
        tool.OnPointerMove(ctx, 3, 3);
        var preview = tool.GetPreviewPixels(ctx);
        preview.Should().NotBeEmpty();
        preview.Should().OnlyContain(p => p.X >= 0 && p.X < 8 && p.Y >= 0 && p.Y < 8);

        tool.OnCanceled(ctx);
        tool.GetPreviewPixels(ctx).Should().BeEmpty();
    }

    [Fact]
    public void FreehandAndShapeTools_OnCanceled_RollsBackMidStrokeMutationsAndInvalidatesLayer()
    {
        ITool[] freehandTools =
        [
            new PencilTool(),
            new EraserTool(),
            new DitherBrushTool(),
            new PatternBrushTool(),
            new ShadeBrushTool(),
            new SprayBrushTool(seed: 1) { Density = 1.0f, Radius = 1 }
        ];

        foreach (var tool in freehandTools)
        {
            var ctx = CreateContext(8, 8);
            ctx.ActiveLayer.SetPixel(3, 3, PixelColor.Blue);
            int invalidations = 0;
            ctx.ActiveLayer.PixelsChanged += () => invalidations++;

            tool.OnPointerDown(ctx, 3, 3);
            tool.OnPointerMove(ctx, 4, 3);
            invalidations.Should().BeGreaterThan(0, $"{tool.GetType().Name} must invalidate mid-stroke");

            int beforeCancelInvalidations = invalidations;
            tool.OnCanceled(ctx);

            ctx.ActiveLayer.GetPixel(3, 3).Should().Be(PixelColor.Blue, $"{tool.GetType().Name} must restore pixel on cancel");
            ctx.ActiveLayer.GetPixel(4, 3).Should().Be(PixelColor.Transparent, $"{tool.GetType().Name} must restore new pixel on cancel");
            invalidations.Should().BeGreaterThan(beforeCancelInvalidations, $"{tool.GetType().Name} must invalidate on cancel");
            ctx.History.CanUndo.Should().BeFalse($"{tool.GetType().Name} cancel must not push undo command");

            // OnPointerUp after OnCanceled must be a no-op
            tool.OnPointerUp(ctx, 5, 3);
            ctx.History.CanUndo.Should().BeFalse();
        }

        ITool[] shapeTools = [new LineTool(), new RectangleTool(), new EllipseTool(), new GradientTool()];
        foreach (var shape in shapeTools)
        {
            var ctx = CreateContext(8, 8);
            shape.OnPointerDown(ctx, 1, 1);
            shape.OnPointerMove(ctx, 5, 5);
            shape.GetPreviewPixels(ctx).Should().NotBeEmpty();

            shape.OnCanceled(ctx);
            shape.GetPreviewPixels(ctx).Should().BeEmpty();
            shape.OnPointerUp(ctx, 5, 5);
            ctx.History.CanUndo.Should().BeFalse();
        }
    }

    #endregion
}
