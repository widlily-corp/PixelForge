using PixelForge.Core.History;
using PixelForge.Core.Models;
using PixelForge.Core.Transforms;
using SkiaSharp;

namespace PixelForge.Core.Tools;

/// <summary>
/// Dedicated free transform tool providing direct manipulation of bounding box scale, rotation, translation, and pixel resampling.
/// </summary>
public class TransformTool : ITool
{
    private readonly List<PixelDelta> _deltas = new();
    private readonly Dictionary<int, int> _deltaIndexByKey = new();

    private TransformSession? _activeSession;
    private TransformHandle _activeHandle = TransformHandle.None;
    private TransformHandle _hoveredHandle = TransformHandle.None;
    private bool _startedFromFloating;
    private SelectionTool.SelectionSnapshot _floatingSelectionBefore;
    private bool[]? _liftedMask;

    private float _dragStartX;
    private float _dragStartY;
    private float _initScaleX = 1.0f;
    private float _initScaleY = 1.0f;
    private float _initRotation = 0.0f;
    private float _initTransX = 0.0f;
    private float _initTransY = 0.0f;
    private float _initAngleRad = 0.0f;

    public string Name => "Transform";
    public string Shortcut => "Ctrl+T";
    public string IconKey => "IconTransform";

    public TransformSession? ActiveSession => _activeSession;
    public TransformHandle ActiveHandle => _activeHandle;
    public TransformHandle HoveredHandle => _hoveredHandle;

    public bool IsShiftDown { get; set; }
    public bool IsCtrlDown { get; set; }

    /// <summary>
    /// Initializes an active transform session for the current selection or active layer content.
    /// </summary>
    public void InitializeSession(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (ctx.ActiveLayer == null) return;

        if (_activeSession != null)
        {
            Commit(ctx);
        }

        SKRectI bounds;
        PixelColor[] pixels;
        int layerW = ctx.ActiveLayer.Width;
        int layerH = ctx.ActiveLayer.Height;

        if (ctx.Selection != null && ctx.Selection.IsActive && ctx.Selection.Bounds.Width > 0 && ctx.Selection.Bounds.Height > 0)
        {
            if (ctx.Selection.IsFloating)
            {
                _startedFromFloating = true;
                _floatingSelectionBefore = SelectionTool.SelectionSnapshot.Capture(ctx.Selection);
                _liftedMask = null;

                int w = ctx.Selection.Bounds.Width;
                int h = ctx.Selection.Bounds.Height;
                bounds = new SKRectI(
                    ctx.Selection.Bounds.Left + ctx.Selection.OffsetX,
                    ctx.Selection.Bounds.Top + ctx.Selection.OffsetY,
                    ctx.Selection.Bounds.Right + ctx.Selection.OffsetX,
                    ctx.Selection.Bounds.Bottom + ctx.Selection.OffsetY);

                pixels = new PixelColor[w * h];
                if (ctx.Selection.Pixels.Length == pixels.Length)
                {
                    bool hasMask = ctx.Selection.Mask != null && ctx.Selection.Mask.Length == pixels.Length;
                    if (hasMask)
                    {
                        for (int i = 0; i < pixels.Length; i++)
                        {
                            if (ctx.Selection.Mask![i])
                            {
                                pixels[i] = ctx.Selection.Pixels[i];
                            }
                        }
                    }
                    else
                    {
                        Array.Copy(ctx.Selection.Pixels, pixels, pixels.Length);
                    }
                }

                _activeSession = new TransformSession(bounds, pixels);
                return;
            }

            _startedFromFloating = false;
            bounds = ctx.Selection.Bounds;
            int selW = bounds.Width;
            int selH = bounds.Height;
            int total = selW * selH;
            bool hasSelMask = ctx.Selection.Mask != null && ctx.Selection.Mask.Length == total;
            _liftedMask = hasSelMask ? (bool[])ctx.Selection.Mask!.Clone() : null;
            pixels = new PixelColor[total];

            for (int y = 0; y < selH; y++)
            {
                int srcY = bounds.Top + y;
                if ((uint)srcY >= (uint)layerH) continue;

                int rowOffset = y * selW;
                for (int x = 0; x < selW; x++)
                {
                    int idx = rowOffset + x;
                    if (hasSelMask && !_liftedMask![idx])
                    {
                        continue;
                    }

                    int srcX = bounds.Left + x;
                    if ((uint)srcX >= (uint)layerW) continue;

                    pixels[idx] = ctx.ActiveLayer.GetPixel(srcX, srcY);
                    ctx.ActiveLayer.SetPixelRaw(srcX, srcY, PixelColor.Transparent);
                }
            }
        }
        else
        {
            _startedFromFloating = false;
            _liftedMask = null;

            // Find content bounds on the active layer
            int minX = layerW;
            int minY = layerH;
            int maxX = -1;
            int maxY = -1;

            for (int y = 0; y < layerH; y++)
            {
                for (int x = 0; x < layerW; x++)
                {
                    if (ctx.ActiveLayer.GetPixel(x, y).A > 0)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }

            if (maxX < minX || maxY < minY)
            {
                bounds = new SKRectI(0, 0, Math.Min(16, layerW), Math.Min(16, layerH));
            }
            else
            {
                bounds = new SKRectI(minX, minY, maxX + 1, maxY + 1);
            }

            int w = bounds.Width;
            int h = bounds.Height;
            pixels = new PixelColor[w * h];

            for (int y = 0; y < h; y++)
            {
                int srcY = bounds.Top + y;
                for (int x = 0; x < w; x++)
                {
                    int srcX = bounds.Left + x;
                    pixels[y * w + x] = ctx.ActiveLayer.GetPixel(srcX, srcY);
                    ctx.ActiveLayer.SetPixelRaw(srcX, srcY, PixelColor.Transparent);
                }
            }
        }

        ctx.ActiveLayer.Invalidate();
        _activeSession = new TransformSession(bounds, pixels);
    }

    /// <summary>
    /// Performs hit-testing against transform handles and bounding quad.
    /// </summary>
    public TransformHandle HitTest(float x, float y, float handleHitRadius = 8.0f)
    {
        if (_activeSession == null) return TransformHandle.None;

        var matrix = _activeSession.ComputeMatrix();
        float left = _activeSession.OriginalBounds.Left;
        float top = _activeSession.OriginalBounds.Top;
        float right = _activeSession.OriginalBounds.Right;
        float bottom = _activeSession.OriginalBounds.Bottom;
        float midX = left + _activeSession.OriginalBounds.Width / 2.0f;
        float midY = top + _activeSession.OriginalBounds.Height / 2.0f;

        // Rotation handle point: 20 pixels above top midpoint
        var rotPt = matrix.MapPoint(midX, top - 20.0f);
        if (DistanceSquared(x, y, rotPt.X, rotPt.Y) <= handleHitRadius * handleHitRadius)
        {
            return TransformHandle.Rotate;
        }

        // Corner handles
        var tl = matrix.MapPoint(left, top);
        if (DistanceSquared(x, y, tl.X, tl.Y) <= handleHitRadius * handleHitRadius) return TransformHandle.TopLeft;

        var tr = matrix.MapPoint(right, top);
        if (DistanceSquared(x, y, tr.X, tr.Y) <= handleHitRadius * handleHitRadius) return TransformHandle.TopRight;

        var br = matrix.MapPoint(right, bottom);
        if (DistanceSquared(x, y, br.X, br.Y) <= handleHitRadius * handleHitRadius) return TransformHandle.BottomRight;

        var bl = matrix.MapPoint(left, bottom);
        if (DistanceSquared(x, y, bl.X, bl.Y) <= handleHitRadius * handleHitRadius) return TransformHandle.BottomLeft;

        // Edge midpoint handles
        var tm = matrix.MapPoint(midX, top);
        if (DistanceSquared(x, y, tm.X, tm.Y) <= handleHitRadius * handleHitRadius) return TransformHandle.Top;

        var rm = matrix.MapPoint(right, midY);
        if (DistanceSquared(x, y, rm.X, rm.Y) <= handleHitRadius * handleHitRadius) return TransformHandle.Right;

        var bm = matrix.MapPoint(midX, bottom);
        if (DistanceSquared(x, y, bm.X, bm.Y) <= handleHitRadius * handleHitRadius) return TransformHandle.Bottom;

        var lm = matrix.MapPoint(left, midY);
        if (DistanceSquared(x, y, lm.X, lm.Y) <= handleHitRadius * handleHitRadius) return TransformHandle.Left;

        // Check inside quad via inverse transform
        if (matrix.TryInvert(out var inv))
        {
            var localPt = inv.MapPoint(x, y);
            if (localPt.X >= left && localPt.X <= right && localPt.Y >= top && localPt.Y <= bottom)
            {
                return TransformHandle.Move;
            }
        }

        return TransformHandle.None;
    }

    private static float DistanceSquared(float x1, float y1, float x2, float y2)
    {
        float dx = x1 - x2;
        float dy = y1 - y2;
        return dx * dx + dy * dy;
    }

    public void OnPointerDown(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        bool createdSession = false;
        if (_activeSession == null)
        {
            InitializeSession(ctx);
            createdSession = true;
        }

        _activeHandle = HitTest(x, y);

        if (_activeHandle == TransformHandle.None)
        {
            if (!createdSession)
            {
                Commit(ctx);
            }
            return;
        }

        _dragStartX = x;
        _dragStartY = y;
        _initScaleX = _activeSession!.ScaleX;
        _initScaleY = _activeSession.ScaleY;
        _initRotation = _activeSession.RotationDegrees;
        _initTransX = _activeSession.TranslationX;
        _initTransY = _activeSession.TranslationY;

        var pivotWorld = new SKPoint(
            _activeSession.Pivot.X + _activeSession.TranslationX,
            _activeSession.Pivot.Y + _activeSession.TranslationY);
        _initAngleRad = MathF.Atan2(y - pivotWorld.Y, x - pivotWorld.X);
    }

    public void OnPointerMove(ToolContext ctx, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (_activeSession == null)
        {
            return;
        }

        if (_activeHandle == TransformHandle.None)
        {
            _hoveredHandle = HitTest(x, y);
            return;
        }

        float dx = x - _dragStartX;
        float dy = y - _dragStartY;

        switch (_activeHandle)
        {
            case TransformHandle.Move:
                _activeSession.TranslationX = _initTransX + dx;
                _activeSession.TranslationY = _initTransY + dy;
                break;

            case TransformHandle.Rotate:
                var pivotWorld = new SKPoint(
                    _activeSession.Pivot.X + _activeSession.TranslationX,
                    _activeSession.Pivot.Y + _activeSession.TranslationY);
                float curAngleRad = MathF.Atan2(y - pivotWorld.Y, x - pivotWorld.X);
                float deltaDeg = (curAngleRad - _initAngleRad) * (180.0f / MathF.PI);
                float totalAngle = _initRotation + deltaDeg;

                if (IsCtrlDown)
                {
                    totalAngle = MathF.Round(totalAngle / 15.0f) * 15.0f;
                }
                _activeSession.RotationDegrees = totalAngle;
                break;

            case TransformHandle.BottomRight:
            case TransformHandle.TopLeft:
            case TransformHandle.TopRight:
            case TransformHandle.BottomLeft:
            case TransformHandle.Right:
            case TransformHandle.Bottom:
            case TransformHandle.Left:
            case TransformHandle.Top:
                ApplyScaleDelta(_activeHandle, dx, dy);
                break;
        }
    }

    private void ApplyScaleDelta(TransformHandle handle, float dx, float dy)
    {
        if (_activeSession == null) return;

        float origW = Math.Max(1.0f, _activeSession.OriginalBounds.Width);
        float origH = Math.Max(1.0f, _activeSession.OriginalBounds.Height);

        // Project world delta into local unrotated coordinate space
        float rad = -_activeSession.RotationDegrees * (MathF.PI / 180.0f);
        float cos = MathF.Cos(rad);
        float sin = MathF.Sin(rad);
        float localDx = dx * cos - dy * sin;
        float localDy = dx * sin + dy * cos;

        // Scaling occurs symmetrically around center Pivot, so moving an edge by delta changes full extent by 2 * delta
        float factorX = 1.0f;
        float factorY = 1.0f;

        switch (handle)
        {
            case TransformHandle.BottomRight:
                factorX = (_initScaleX * origW + 2.0f * localDx) / origW;
                factorY = (_initScaleY * origH + 2.0f * localDy) / origH;
                break;
            case TransformHandle.Right:
                factorX = (_initScaleX * origW + 2.0f * localDx) / origW;
                factorY = _initScaleY;
                break;
            case TransformHandle.Bottom:
                factorX = _initScaleX;
                factorY = (_initScaleY * origH + 2.0f * localDy) / origH;
                break;
            case TransformHandle.TopLeft:
                factorX = (_initScaleX * origW - 2.0f * localDx) / origW;
                factorY = (_initScaleY * origH - 2.0f * localDy) / origH;
                break;
            case TransformHandle.Top:
                factorX = _initScaleX;
                factorY = (_initScaleY * origH - 2.0f * localDy) / origH;
                break;
            case TransformHandle.Left:
                factorX = (_initScaleX * origW - 2.0f * localDx) / origW;
                factorY = _initScaleY;
                break;
            case TransformHandle.TopRight:
                factorX = (_initScaleX * origW + 2.0f * localDx) / origW;
                factorY = (_initScaleY * origH - 2.0f * localDy) / origH;
                break;
            case TransformHandle.BottomLeft:
                factorX = (_initScaleX * origW - 2.0f * localDx) / origW;
                factorY = (_initScaleY * origH + 2.0f * localDy) / origH;
                break;
        }

        if (IsShiftDown)
        {
            float maxFactor = MathF.Max(MathF.Abs(factorX), MathF.Abs(factorY));
            factorX = MathF.Sign(factorX == 0 ? 1 : factorX) * maxFactor;
            factorY = MathF.Sign(factorY == 0 ? 1 : factorY) * maxFactor;
        }

        if (MathF.Abs(factorX) > 0.01f) _activeSession.ScaleX = factorX;
        if (MathF.Abs(factorY) > 0.01f) _activeSession.ScaleY = factorY;
    }

    public void OnPointerUp(ToolContext ctx, int x, int y)
    {
        _activeHandle = TransformHandle.None;
    }

    public void OnCanceled(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        Cancel(ctx);
    }

    public void Commit(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (_activeSession == null || ctx.ActiveLayer == null) return;

        var result = PixelTransform.Transform(_activeSession);
        int layerW = ctx.ActiveLayer.Width;
        int layerH = ctx.ActiveLayer.Height;

        _deltas.Clear();
        _deltaIndexByKey.Clear();

        // 1. Clear original bounds deltas (only when lifted from ActiveLayer)
        if (!_startedFromFloating)
        {
            int origW = _activeSession.OriginalBounds.Width;
            int origH = _activeSession.OriginalBounds.Height;
            for (int y = 0; y < origH; y++)
            {
                int srcY = _activeSession.OriginalBounds.Top + y;
                if ((uint)srcY >= (uint)layerH) continue;

                int rowOffset = y * origW;
                for (int x = 0; x < origW; x++)
                {
                    int srcX = _activeSession.OriginalBounds.Left + x;
                    if ((uint)srcX >= (uint)layerW) continue;

                    var oldC = _activeSession.OriginalPixels[rowOffset + x];
                    if (oldC.A > 0)
                    {
                        int key = srcY * layerW + srcX;
                        _deltaIndexByKey[key] = _deltas.Count;
                        _deltas.Add(new PixelDelta(srcX, srcY, oldC, PixelColor.Transparent));
                    }
                }
            }
        }

        // 2. Record new transformed pixels (bounds-checked, O(1) lookup, no double-writing)
        for (int dy = 0; dy < result.Height; dy++)
        {
            int dstY = result.Bounds.Top + dy;
            if ((uint)dstY >= (uint)layerH) continue;

            int rowOffset = dy * result.Width;
            for (int dx = 0; dx < result.Width; dx++)
            {
                int dstX = result.Bounds.Left + dx;
                if ((uint)dstX >= (uint)layerW) continue;

                var newC = result.Pixels[rowOffset + dx];
                if (newC.A == 0) continue;

                int key = dstY * layerW + dstX;
                if (_deltaIndexByKey.TryGetValue(key, out int existingIdx))
                {
                    _deltas[existingIdx] = new PixelDelta(dstX, dstY, _deltas[existingIdx].OldColor, newC);
                }
                else
                {
                    var existingC = ctx.ActiveLayer.GetPixel(dstX, dstY);
                    if (ctx.ActiveLayer.IsAlphaLocked && existingC.A == 0)
                    {
                        continue;
                    }

                    if (existingC != newC)
                    {
                        _deltaIndexByKey[key] = _deltas.Count;
                        _deltas.Add(new PixelDelta(dstX, dstY, existingC, newC));
                    }
                }
            }
        }

        var deltaArray = _deltas.Count > 0 ? _deltas.ToArray() : Array.Empty<PixelDelta>();
        var cmd = new ApplyTransformCommand(
            ctx.ActiveLayer,
            deltaArray,
            _activeSession.OriginalBounds,
            result.Bounds,
            ctx.Selection,
            ctx.Canvas);

        var origBounds = _activeSession.OriginalBounds;
        bool wasFloating = _startedFromFloating;

        if (ctx.History != null)
        {
            ctx.History.ExecuteCommand(cmd);
        }
        else
        {
            cmd.Execute();
        }

        if (ctx.Selection != null && ctx.Selection.IsActive &&
            (wasFloating || ctx.Selection.Bounds == origBounds || ctx.Selection.Bounds == result.Bounds))
        {
            ctx.Selection.Select(result.Bounds);
        }

        _deltas.Clear();
        _deltaIndexByKey.Clear();
        _activeSession = null;
        _activeHandle = TransformHandle.None;
        _hoveredHandle = TransformHandle.None;
        _startedFromFloating = false;
        _liftedMask = null;
    }

    public void Cancel(ToolContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (_activeSession == null || ctx.ActiveLayer == null) return;

        if (_startedFromFloating)
        {
            if (ctx.Selection != null)
            {
                _floatingSelectionBefore.Restore(ctx.Selection);
            }
        }
        else
        {
            int w = _activeSession.OriginalBounds.Width;
            int h = _activeSession.OriginalBounds.Height;
            int layerW = ctx.ActiveLayer.Width;
            int layerH = ctx.ActiveLayer.Height;
            bool hasMask = _liftedMask != null && _liftedMask.Length == w * h;

            for (int y = 0; y < h; y++)
            {
                int dstY = _activeSession.OriginalBounds.Top + y;
                if ((uint)dstY >= (uint)layerH) continue;

                int rowOffset = y * w;
                for (int x = 0; x < w; x++)
                {
                    int idx = rowOffset + x;
                    if (hasMask && !_liftedMask![idx])
                    {
                        continue;
                    }

                    int dstX = _activeSession.OriginalBounds.Left + x;
                    if ((uint)dstX >= (uint)layerW) continue;

                    ctx.ActiveLayer.SetPixelRaw(dstX, dstY, _activeSession.OriginalPixels[idx]);
                }
            }

            ctx.ActiveLayer.Invalidate();
        }

        _activeSession = null;
        _activeHandle = TransformHandle.None;
        _hoveredHandle = TransformHandle.None;
        _startedFromFloating = false;
        _liftedMask = null;
    }

    public IReadOnlyList<(int X, int Y, PixelColor Color)> GetPreviewPixels(ToolContext ctx)
    {
        return Array.Empty<(int X, int Y, PixelColor Color)>();
    }
}
