using PixelForge.Core.History;
using PixelForge.Core.Models;
using SkiaSharp;

namespace PixelForge.Core.Tools;

/// <summary>
/// Clipboard data structure storing copied or cut pixel regions.
/// </summary>
public readonly record struct SelectionClipboardData(int Width, int Height, PixelColor[] Pixels);

/// <summary>
/// Selection tool providing rectangular region selection, cut, copy, paste, floating pixel movement, and deletion.
/// </summary>
public class SelectionTool : ITool
{
    private static SelectionClipboardData? _clipboard;

    private readonly List<(int X, int Y, PixelColor Color)> _previewPixels = new();
    private readonly List<PixelDelta> _deltas = new();

    private bool _isSelecting;
    private bool _isMoving;
    private int _startX;
    private int _startY;
    private int _currentX;
    private int _currentY;
    private int _dragStartX;
    private int _dragStartY;
    private int _initialOffsetX;
    private int _initialOffsetY;

    public string Name => "Selection";
    public string Shortcut => "M";
    public string IconKey => "IconSelection";

    /// <summary>
    /// Gets the current shared clipboard content.
    /// </summary>
    public static SelectionClipboardData? Clipboard
    {
        get => _clipboard;
        set => _clipboard = value;
    }

    public void OnPointerDown(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (ctx.Selection.IsActive && ctx.Selection.Contains(x, y))
        {
            if (!ctx.Selection.IsFloating)
            {
                Lift(ctx);
            }

            _isMoving = true;
            _dragStartX = x;
            _dragStartY = y;
            _initialOffsetX = ctx.Selection.OffsetX;
            _initialOffsetY = ctx.Selection.OffsetY;
            return;
        }

        if (ctx.Selection.IsFloating)
        {
            Stamp(ctx);
        }

        ctx.Selection.Clear();
        _isSelecting = true;
        _isMoving = false;
        _startX = x;
        _startY = y;
        _currentX = x;
        _currentY = y;
    }

    public void OnPointerMove(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (_isMoving)
        {
            int dx = x - _dragStartX;
            int dy = y - _dragStartY;
            ctx.Selection.OffsetX = _initialOffsetX + dx;
            ctx.Selection.OffsetY = _initialOffsetY + dy;
            return;
        }

        if (_isSelecting)
        {
            _currentX = x;
            _currentY = y;
        }
    }

    public void OnPointerUp(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (_isMoving)
        {
            int dx = x - _dragStartX;
            int dy = y - _dragStartY;
            ctx.Selection.OffsetX = _initialOffsetX + dx;
            ctx.Selection.OffsetY = _initialOffsetY + dy;
            _isMoving = false;
            return;
        }

        if (_isSelecting)
        {
            _currentX = x;
            _currentY = y;

            int rawMinX = Math.Min(_startX, _currentX);
            int rawMaxX = Math.Max(_startX, _currentX);
            int rawMinY = Math.Min(_startY, _currentY);
            int rawMaxY = Math.Max(_startY, _currentY);

            if (rawMaxX < 0 || rawMinX >= ctx.Canvas.Width || rawMaxY < 0 || rawMinY >= ctx.Canvas.Height)
            {
                ctx.Selection.Clear();
            }
            else
            {
                int minX = Math.Clamp(rawMinX, 0, ctx.Canvas.Width - 1);
                int maxX = Math.Clamp(rawMaxX, 0, ctx.Canvas.Width - 1);
                int minY = Math.Clamp(rawMinY, 0, ctx.Canvas.Height - 1);
                int maxY = Math.Clamp(rawMaxY, 0, ctx.Canvas.Height - 1);

                int width = maxX - minX + 1;
                int height = maxY - minY + 1;

                if (width > 0 && height > 0)
                {
                    var rect = new SKRectI(minX, minY, minX + width, minY + height);
                    ctx.Selection.Select(rect);
                }
                else
                {
                    ctx.Selection.Clear();
                }
            }

            _isSelecting = false;
            _previewPixels.Clear();
        }
    }

    public void OnCanceled(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (_isMoving)
        {
            ctx.Selection.OffsetX = _initialOffsetX;
            ctx.Selection.OffsetY = _initialOffsetY;
            _isMoving = false;
        }

        _isSelecting = false;
        _previewPixels.Clear();
    }

    public IReadOnlyList<(int X, int Y, PixelColor Color)> GetPreviewPixels(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        int canvasW = ctx.Canvas.Width;
        int canvasH = ctx.Canvas.Height;

        if (_isSelecting)
        {
            _previewPixels.Clear();
            int minX = Math.Min(_startX, _currentX);
            int maxX = Math.Max(_startX, _currentX);
            int minY = Math.Min(_startY, _currentY);
            int maxY = Math.Max(_startY, _currentY);

            int clampedMinX = Math.Max(0, minX);
            int clampedMaxX = Math.Min(canvasW - 1, maxX);
            int clampedMinY = Math.Max(0, minY);
            int clampedMaxY = Math.Min(canvasH - 1, maxY);

            if (clampedMinX <= clampedMaxX)
            {
                bool drawTop = (uint)minY < (uint)canvasH;
                bool drawBottom = minY != maxY && (uint)maxY < (uint)canvasH;
                if (drawTop || drawBottom)
                {
                    for (int x = clampedMinX; x <= clampedMaxX; x++)
                    {
                        if (drawTop) _previewPixels.Add((x, minY, PixelColor.Cyan));
                        if (drawBottom) _previewPixels.Add((x, maxY, PixelColor.Cyan));
                    }
                }
            }

            int innerMinY = Math.Max(0, minY + 1);
            int innerMaxY = Math.Min(canvasH - 1, maxY - 1);
            if (innerMinY <= innerMaxY)
            {
                bool drawLeft = (uint)minX < (uint)canvasW;
                bool drawRight = minX != maxX && (uint)maxX < (uint)canvasW;
                if (drawLeft || drawRight)
                {
                    for (int y = innerMinY; y <= innerMaxY; y++)
                    {
                        if (drawLeft) _previewPixels.Add((minX, y, PixelColor.Cyan));
                        if (drawRight) _previewPixels.Add((maxX, y, PixelColor.Cyan));
                    }
                }
            }

            return _previewPixels;
        }

        if (ctx.Selection.IsActive && ctx.Selection.IsFloating && ctx.Selection.Pixels.Length > 0)
        {
            _previewPixels.Clear();
            int w = ctx.Selection.Bounds.Width;
            int h = ctx.Selection.Bounds.Height;
            bool hasMask = ctx.Selection.Mask != null && ctx.Selection.Mask.Length == w * h;
            int destX = ctx.Selection.Bounds.Left + ctx.Selection.OffsetX;
            int destY = ctx.Selection.Bounds.Top + ctx.Selection.OffsetY;

            int yStart = Math.Max(0, -destY);
            int yEnd = Math.Min(h, canvasH - destY);
            int xStart = Math.Max(0, -destX);
            int xEnd = Math.Min(w, canvasW - destX);

            for (int y = yStart; y < yEnd; y++)
            {
                int py = destY + y;
                int rowOffset = y * w;
                for (int x = xStart; x < xEnd; x++)
                {
                    int idx = rowOffset + x;
                    if (hasMask && !ctx.Selection.Mask![idx])
                    {
                        continue;
                    }

                    var color = ctx.Selection.Pixels[idx];
                    if (color.A > 0)
                    {
                        _previewPixels.Add((destX + x, py, color));
                    }
                }
            }

            return _previewPixels;
        }

        return Array.Empty<(int X, int Y, PixelColor Color)>();
    }

    /// <summary>
    /// Copies selected pixels to the clipboard.
    /// </summary>
    public void Copy(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!ctx.Selection.IsActive || ctx.Selection.Bounds.Width <= 0 || ctx.Selection.Bounds.Height <= 0)
        {
            return;
        }

        int w = ctx.Selection.Bounds.Width;
        int h = ctx.Selection.Bounds.Height;
        bool hasMask = ctx.Selection.Mask != null && ctx.Selection.Mask.Length == w * h;
        var copy = new PixelColor[w * h];

        if (ctx.Selection.IsFloating && ctx.Selection.Pixels.Length == w * h)
        {
            if (hasMask)
            {
                for (int i = 0; i < copy.Length; i++)
                {
                    if (ctx.Selection.Mask![i])
                    {
                        copy[i] = ctx.Selection.Pixels[i];
                    }
                }
            }
            else
            {
                Array.Copy(ctx.Selection.Pixels, copy, copy.Length);
            }
        }
        else
        {
            for (int y = 0; y < h; y++)
            {
                int srcY = ctx.Selection.Bounds.Top + y;
                int rowOffset = y * w;
                for (int x = 0; x < w; x++)
                {
                    int idx = rowOffset + x;
                    if (hasMask && !ctx.Selection.Mask![idx])
                    {
                        continue;
                    }

                    int srcX = ctx.Selection.Bounds.Left + x;
                    copy[idx] = ctx.ActiveLayer.GetPixel(srcX, srcY);
                }
            }
        }

        Clipboard = new SelectionClipboardData(w, h, copy);
    }

    /// <summary>
    /// Copies selected pixels to clipboard and removes them from the active layer.
    /// </summary>
    public void Cut(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!ctx.Selection.IsActive)
        {
            return;
        }

        Copy(ctx);
        Delete(ctx);
    }

    /// <summary>
    /// Pastes pixel buffer from clipboard into a floating selection.
    /// </summary>
    public void Paste(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (Clipboard == null || Clipboard.Value.Width <= 0 || Clipboard.Value.Height <= 0)
        {
            return;
        }

        if (ctx.Selection.IsFloating)
        {
            Stamp(ctx);
        }

        var data = Clipboard.Value;
        int startX = Math.Max(0, (ctx.Canvas.Width - data.Width) / 2);
        int startY = Math.Max(0, (ctx.Canvas.Height - data.Height) / 2);

        var pixels = new PixelColor[data.Pixels.Length];
        Array.Copy(data.Pixels, pixels, pixels.Length);

        ctx.Selection.Select(new SKRectI(startX, startY, startX + data.Width, startY + data.Height), pixels);
        ctx.Selection.IsFloating = true;
    }

    /// <summary>
    /// Clears selected pixels to transparent and records reversible undo deltas + selection state.
    /// </summary>
    public void Delete(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!ctx.Selection.IsActive)
        {
            return;
        }

        var before = SelectionSnapshot.Capture(ctx.Selection);
        var after = SelectionSnapshot.Empty;

        if (ctx.Selection.IsFloating)
        {
            ExecuteSelectionCommand(ctx, Array.Empty<PixelDelta>(), before, after, "Delete Floating Selection");
            return;
        }

        int w = ctx.Selection.Bounds.Width;
        int h = ctx.Selection.Bounds.Height;
        bool hasMask = ctx.Selection.Mask != null && ctx.Selection.Mask.Length == w * h;
        int canvasW = ctx.Canvas.Width;
        int canvasH = ctx.Canvas.Height;
        _deltas.Clear();

        for (int y = 0; y < h; y++)
        {
            int py = ctx.Selection.Bounds.Top + y;
            if ((uint)py >= (uint)canvasH) continue;

            int rowOffset = y * w;
            for (int x = 0; x < w; x++)
            {
                if (hasMask && !ctx.Selection.Mask![rowOffset + x])
                {
                    continue;
                }

                int px = ctx.Selection.Bounds.Left + x;
                if ((uint)px >= (uint)canvasW) continue;

                var oldColor = ctx.ActiveLayer.GetPixel(px, py);
                if (ctx.ActiveLayer.IsAlphaLocked && oldColor.A == 0)
                {
                    continue;
                }

                if (oldColor != PixelColor.Transparent)
                {
                    _deltas.Add(new PixelDelta(px, py, oldColor, PixelColor.Transparent));
                }
            }
        }

        if (_deltas.Count > 0)
        {
            var deltaArray = _deltas.ToArray();
            _deltas.Clear();
            ExecuteSelectionCommand(ctx, deltaArray, before, after, "Delete Selection");
        }
        else
        {
            ctx.Selection.Clear();
        }
    }

    /// <summary>
    /// Lifts selected pixels from the active layer into the floating selection and records reversible undo state.
    /// </summary>
    public void Lift(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!ctx.Selection.IsActive || ctx.Selection.IsFloating || ctx.Selection.Bounds.Width <= 0 || ctx.Selection.Bounds.Height <= 0)
        {
            return;
        }

        int w = ctx.Selection.Bounds.Width;
        int h = ctx.Selection.Bounds.Height;
        bool hasMask = ctx.Selection.Mask != null && ctx.Selection.Mask.Length == w * h;
        int canvasW = ctx.Canvas.Width;
        int canvasH = ctx.Canvas.Height;

        var before = SelectionSnapshot.Capture(ctx.Selection);
        var capturedPixels = new PixelColor[w * h];
        _deltas.Clear();

        for (int y = 0; y < h; y++)
        {
            int py = ctx.Selection.Bounds.Top + y;
            int rowOffset = y * w;
            for (int x = 0; x < w; x++)
            {
                int idx = rowOffset + x;
                if (hasMask && !ctx.Selection.Mask![idx])
                {
                    continue;
                }

                int px = ctx.Selection.Bounds.Left + x;
                if ((uint)px >= (uint)canvasW || (uint)py >= (uint)canvasH)
                {
                    continue;
                }

                var oldColor = ctx.ActiveLayer.GetPixel(px, py);
                capturedPixels[idx] = oldColor;
                if (ctx.ActiveLayer.IsAlphaLocked && oldColor.A == 0)
                {
                    continue;
                }

                if (oldColor != PixelColor.Transparent)
                {
                    _deltas.Add(new PixelDelta(px, py, oldColor, PixelColor.Transparent));
                }
            }
        }

        var deltaArray = _deltas.Count > 0 ? _deltas.ToArray() : Array.Empty<PixelDelta>();
        _deltas.Clear();

        var after = new SelectionSnapshot(
            ctx.Selection.Bounds,
            capturedPixels,
            before.Mask,
            IsActive: true,
            IsFloating: true,
            OffsetX: 0,
            OffsetY: 0);

        ExecuteSelectionCommand(ctx, deltaArray, before, after, "Lift Selection");
    }

    /// <summary>
    /// Stamps floating selection onto the active layer and records reversible undo deltas.
    /// </summary>
    public void Stamp(ToolContext ctx)
    {
        StampWithHistory(ctx, _deltas);
    }

    internal static void StampWithHistory(ToolContext ctx, List<PixelDelta>? scratchDeltas = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!ctx.Selection.IsActive || !ctx.Selection.IsFloating || ctx.Selection.Pixels.Length == 0)
        {
            return;
        }

        int w = ctx.Selection.Bounds.Width;
        int h = ctx.Selection.Bounds.Height;
        if (w <= 0 || h <= 0 || ctx.Selection.Pixels.Length != w * h)
        {
            return;
        }

        bool hasMask = ctx.Selection.Mask != null && ctx.Selection.Mask.Length == w * h;
        int destStartX = ctx.Selection.Bounds.Left + ctx.Selection.OffsetX;
        int destStartY = ctx.Selection.Bounds.Top + ctx.Selection.OffsetY;
        int canvasW = ctx.Canvas.Width;
        int canvasH = ctx.Canvas.Height;

        var before = SelectionSnapshot.Capture(ctx.Selection);
        var deltas = scratchDeltas ?? new List<PixelDelta>();
        deltas.Clear();

        for (int y = 0; y < h; y++)
        {
            int dstY = destStartY + y;
            if ((uint)dstY >= (uint)canvasH) continue;

            int rowOffset = y * w;
            for (int x = 0; x < w; x++)
            {
                int idx = rowOffset + x;
                if (hasMask && !ctx.Selection.Mask![idx])
                {
                    continue;
                }

                int dstX = destStartX + x;
                if ((uint)dstX >= (uint)canvasW) continue;

                var newColor = ctx.Selection.Pixels[idx];
                if (newColor.A == 0) continue;

                var oldColor = ctx.ActiveLayer.GetPixel(dstX, dstY);
                if (ctx.ActiveLayer.IsAlphaLocked && oldColor.A == 0)
                {
                    continue;
                }

                if (oldColor != newColor)
                {
                    deltas.Add(new PixelDelta(dstX, dstY, oldColor, newColor));
                }
            }
        }

        var deltaArray = deltas.Count > 0 ? deltas.ToArray() : Array.Empty<PixelDelta>();
        deltas.Clear();

        var after = new SelectionSnapshot(
            ctx.Selection.Bounds,
            before.Pixels,
            before.Mask,
            IsActive: true,
            IsFloating: false,
            OffsetX: 0,
            OffsetY: 0);

        ExecuteSelectionCommand(ctx, deltaArray, before, after, "Stamp Floating Selection");
    }

    /// <summary>
    /// Deselects the current region, stamping any floating pixels first.
    /// </summary>
    public void Deselect(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (ctx.Selection.IsFloating)
        {
            Stamp(ctx);
        }

        ctx.Selection.Clear();
    }

    private static void ExecuteSelectionCommand(
        ToolContext ctx,
        IReadOnlyList<PixelDelta> deltas,
        SelectionSnapshot before,
        SelectionSnapshot after,
        string description)
    {
        var command = new SelectionMutationCommand(
            ctx.ActiveLayer,
            ctx.Selection,
            deltas,
            before,
            after,
            ctx.Canvas,
            ctx.Canvas?.CurrentFrameIndex,
            description);

        if (ctx.History != null)
        {
            ctx.History.ExecuteCommand(command);
        }
        else
        {
            command.Execute();
        }
    }

    internal readonly record struct SelectionSnapshot(
        SKRectI Bounds,
        PixelColor[] Pixels,
        bool[]? Mask,
        bool IsActive,
        bool IsFloating,
        int OffsetX,
        int OffsetY)
    {
        public static SelectionSnapshot Empty => new(
            SKRectI.Empty,
            Array.Empty<PixelColor>(),
            null,
            false,
            false,
            0,
            0);

        public static SelectionSnapshot Capture(SelectionModel sel) => new(
            sel.Bounds,
            sel.Pixels.Length > 0 ? (PixelColor[])sel.Pixels.Clone() : Array.Empty<PixelColor>(),
            sel.Mask != null ? (bool[])sel.Mask.Clone() : null,
            sel.IsActive,
            sel.IsFloating,
            sel.OffsetX,
            sel.OffsetY);

        public void Restore(SelectionModel sel)
        {
            sel.Bounds = Bounds;
            sel.Pixels = Pixels.Length > 0 ? (PixelColor[])Pixels.Clone() : Array.Empty<PixelColor>();
            sel.Mask = Mask != null ? (bool[])Mask.Clone() : null;
            sel.IsActive = IsActive;
            sel.IsFloating = IsFloating;
            sel.OffsetX = OffsetX;
            sel.OffsetY = OffsetY;
        }
    }

    private sealed class SelectionMutationCommand(
        Layer layer,
        SelectionModel selection,
        IReadOnlyList<PixelDelta> deltas,
        SelectionSnapshot before,
        SelectionSnapshot after,
        PixelCanvas? canvas,
        int? frameIndex,
        string description) : IUndoableCommand
    {
        public string Description { get; } = description;

        public void Execute()
        {
            if (canvas != null && frameIndex.HasValue && canvas.CurrentFrameIndex != frameIndex.Value)
            {
                canvas.SwitchToFrame(frameIndex.Value);
            }

            if (deltas.Count > 0)
            {
                for (int i = 0; i < deltas.Count; i++)
                {
                    var d = deltas[i];
                    layer.SetPixelRaw(d.X, d.Y, d.NewColor);
                }
                layer.Invalidate();
            }

            after.Restore(selection);
        }

        public void Undo()
        {
            if (canvas != null && frameIndex.HasValue && canvas.CurrentFrameIndex != frameIndex.Value)
            {
                canvas.SwitchToFrame(frameIndex.Value);
            }

            if (deltas.Count > 0)
            {
                for (int i = 0; i < deltas.Count; i++)
                {
                    var d = deltas[i];
                    layer.SetPixelRaw(d.X, d.Y, d.OldColor);
                }
                layer.Invalidate();
            }

            before.Restore(selection);
        }
    }
}
