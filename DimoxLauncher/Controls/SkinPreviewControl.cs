using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using DimoxLauncher.Models;
using SkiaSharp;

namespace DimoxLauncher.Controls;

/// <summary>
/// Real-time software 3D renderer for Minecraft skins and capes. Renders base and overlay
/// layers with perspective projection, UV-inset crisp pixel sampling, subtle directional
/// face shading and back-face culling. Drag to rotate, scroll to zoom, double-click to reset.
/// </summary>
public sealed class SkinPreviewControl : Control
{
    public static readonly StyledProperty<byte[]?> SkinBytesProperty =
        AvaloniaProperty.Register<SkinPreviewControl, byte[]?>(nameof(SkinBytes));

    public static readonly StyledProperty<byte[]?> CapeBytesProperty =
        AvaloniaProperty.Register<SkinPreviewControl, byte[]?>(nameof(CapeBytes));

    public static readonly StyledProperty<SkinModel> SkinModelProperty =
        AvaloniaProperty.Register<SkinPreviewControl, SkinModel>(nameof(SkinModel));

    public static readonly StyledProperty<bool> ShowCapeProperty =
        AvaloniaProperty.Register<SkinPreviewControl, bool>(nameof(ShowCape), true);

    private const float DefaultYaw = 0.42f;
    private const float DefaultPitch = 0.08f;
    private const float DefaultZoom = 1.12f;

    private readonly DispatcherTimer _turntable;
    private SKBitmap? _skinBitmap;
    private SKShader? _skinShader;
    private SKBitmap? _capeBitmap;
    private SKShader? _capeShader;
    private int _textureHeight = 64;
    private float _yaw = DefaultYaw;
    private float _pitch = DefaultPitch;
    private float _zoom = DefaultZoom;
    private bool _dragging;
    private Point _lastPointer;
    private DateTime _lastInteractionUtc = DateTime.UtcNow;

    static SkinPreviewControl()
    {
        AffectsRender<SkinPreviewControl>(SkinBytesProperty, CapeBytesProperty, SkinModelProperty, ShowCapeProperty);
    }

    public SkinPreviewControl()
    {
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.SizeAll);
        _turntable = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Background, OnTurntableTick);
        AttachedToVisualTree += (_, _) => _turntable.Start();
        DetachedFromVisualTree += (_, _) => _turntable.Stop();
    }

    public byte[]? SkinBytes
    {
        get => GetValue(SkinBytesProperty);
        set => SetValue(SkinBytesProperty, value);
    }

    public byte[]? CapeBytes
    {
        get => GetValue(CapeBytesProperty);
        set => SetValue(CapeBytesProperty, value);
    }

    public SkinModel SkinModel
    {
        get => GetValue(SkinModelProperty);
        set => SetValue(SkinModelProperty, value);
    }

    public bool ShowCape
    {
        get => GetValue(ShowCapeProperty);
        set => SetValue(ShowCapeProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SkinBytesProperty)
            UpdateSkin(change.GetNewValue<byte[]?>());
        else if (change.Property == CapeBytesProperty)
            UpdateCape(change.GetNewValue<byte[]?>());
        else if (change.Property == SkinModelProperty)
            InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width < 2 || Bounds.Height < 2) return;
        // Ensure the entire viewport is hit-testable for pointer drag and scroll zoom.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_skinShader is null) return;
        var operation = new SkinDrawOperation(
            new Rect(Bounds.Size), _skinShader, _textureHeight,
            ShowCape ? _capeShader : null, _yaw, _pitch, _zoom, SkinModel);
        context.Custom(operation);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount >= 2)
        {
            _yaw = DefaultYaw;
            _pitch = DefaultPitch;
            _zoom = DefaultZoom;
            _lastInteractionUtc = DateTime.UtcNow;
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        _dragging = true;
        _lastPointer = e.GetPosition(this);
        _lastInteractionUtc = DateTime.UtcNow;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging) return;
        var position = e.GetPosition(this);
        var delta = position - _lastPointer;
        _lastPointer = position;
        _yaw += (float)delta.X * 0.012f;
        _pitch = Math.Clamp(_pitch + (float)delta.Y * 0.012f, -0.75f, 0.75f);
        _lastInteractionUtc = DateTime.UtcNow;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        _dragging = false;
        _lastInteractionUtc = DateTime.UtcNow;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = false;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        _zoom = Math.Clamp(_zoom * (float)Math.Exp(e.Delta.Y * 0.12), 0.55f, 2.6f);
        _lastInteractionUtc = DateTime.UtcNow;
        InvalidateVisual();
        e.Handled = true;
    }

    private void OnTurntableTick(object? sender, EventArgs e)
    {
        if (_dragging || !IsEffectivelyVisible) return;
        if ((DateTime.UtcNow - _lastInteractionUtc).TotalSeconds < 4) return;
        _yaw += 0.0075f;
        InvalidateVisual();
    }

    private void UpdateSkin(byte[]? bytes)
    {
        _skinShader?.Dispose();
        _skinShader = null;
        _skinBitmap?.Dispose();
        _skinBitmap = null;
        if (bytes is not { Length: > 0 }) return;
        try
        {
            var bitmap = SKBitmap.Decode(bytes);
            if (bitmap is null || bitmap.Width != 64 || bitmap.Height is not (32 or 64)) return;
            _skinBitmap = bitmap;
            _textureHeight = bitmap.Height;
            _skinShader = SKShader.CreateBitmap(bitmap, SKShaderTileMode.Clamp, SKShaderTileMode.Clamp);
        }
        catch
        {
            // Invalid textures are simply not rendered; validation happens in SkinService.
        }

        InvalidateVisual();
    }

    private void UpdateCape(byte[]? bytes)
    {
        _capeShader?.Dispose();
        _capeShader = null;
        _capeBitmap?.Dispose();
        _capeBitmap = null;
        if (bytes is not { Length: > 0 }) return;
        try
        {
            var bitmap = SKBitmap.Decode(bytes);
            if (bitmap is null || bitmap.Width < 22 || bitmap.Height < 17) return;
            _capeBitmap = bitmap;
            _capeShader = SKShader.CreateBitmap(bitmap, SKShaderTileMode.Clamp, SKShaderTileMode.Clamp);
        }
        catch
        {
        }

        InvalidateVisual();
    }
}

internal readonly record struct SkinPoint(float X, float Y, float Z)
{
    public static SkinPoint operator +(SkinPoint a, SkinPoint b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static SkinPoint operator -(SkinPoint a, SkinPoint b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
}

internal readonly record struct SkinFace(SkinPoint[] Corners, SkinPoint Normal, SKRect Uv, bool Overlay, bool Cape = false);

internal sealed class SkinDrawOperation : ICustomDrawOperation
{
    private const float CameraDistance = 78f;
    private readonly SKShader _skinShader;
    private readonly SKShader? _capeShader;
    private readonly int _textureHeight;
    private readonly float _yaw;
    private readonly float _pitch;
    private readonly float _zoom;
    private readonly SkinModel _model;

    public SkinDrawOperation(Rect bounds, SKShader skinShader, int textureHeight, SKShader? capeShader,
        float yaw, float pitch, float zoom, SkinModel model)
    {
        Bounds = bounds;
        _skinShader = skinShader;
        _textureHeight = textureHeight;
        _capeShader = capeShader;
        _yaw = yaw;
        _pitch = pitch;
        _zoom = zoom;
        _model = model;
    }

    public Rect Bounds { get; }

    public bool HitTest(Point p) => Bounds.Contains(p);

    public bool Equals(ICustomDrawOperation? other) => false;

    public void Dispose()
    {
    }

    public void Render(ImmediateDrawingContext context)
    {
        if (context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) is not ISkiaSharpApiLeaseFeature feature) return;
        using var lease = feature.Lease();
        var canvas = lease.SkCanvas;
        canvas.Save();
        canvas.ClipRect(SKRect.Create(0, 0, (float)Bounds.Width, (float)Bounds.Height));

        var faces = BuildFaces();
        var projected = new List<ProjectedFace>(faces.Count);
        foreach (var face in faces)
        {
            var rotated = new SkinPoint[4];
            var sumX = 0f;
            var sumY = 0f;
            var sumZ = 0f;
            for (var i = 0; i < 4; i++)
            {
                rotated[i] = Rotate(face.Corners[i] - new SkinPoint(0, 16, 0));
                sumX += rotated[i].X;
                sumY += rotated[i].Y;
                sumZ += rotated[i].Z;
            }

            var normal = Rotate(face.Normal);
            var cx = sumX / 4f;
            var cy = sumY / 4f;
            var cz = sumZ / 4f;
            var dz = CameraDistance - cz;
            var toCamera = new SkinPoint(-cx, -cy, dz);
            if (normal.X * toCamera.X + normal.Y * toCamera.Y + normal.Z * toCamera.Z <= 0) continue;

            var distSq = cx * cx + cy * cy + dz * dz;
            var shade = ComputeShade(normal);
            projected.Add(new ProjectedFace(rotated, face.Uv, distSq, face.Overlay, face.Cape, shade));
        }

        // Draw farthest faces first; break ties so overlays render cleanly over base layers.
        projected.Sort((left, right) =>
        {
            var dist = right.DistanceSq.CompareTo(left.DistanceSq);
            if (dist != 0) return dist;
            return left.Overlay.CompareTo(right.Overlay);
        });

        var scale = MathF.Min((float)Bounds.Width, (float)Bounds.Height) / 39f * _zoom;
        var screenCenterX = (float)Bounds.Width / 2f;
        var screenCenterY = (float)Bounds.Height / 2f + 4f;
        using var paint = new SKPaint
        {
            IsAntialias = false,
            FilterQuality = SKFilterQuality.None,
            Shader = _skinShader
        };

        foreach (var face in projected)
        {
            var points = new SKPoint[6];
            var texture = new SKPoint[6];
            for (var i = 0; i < 4; i++)
            {
                var point = face.Points[i];
                var perspective = CameraDistance / (CameraDistance - point.Z);
                points[i] = new SKPoint(
                    screenCenterX + point.X * perspective * scale,
                    screenCenterY - point.Y * perspective * scale);
            }

            var bottomRight = points[2];
            var bottomLeft = points[3];
            points[3] = points[0];
            points[4] = bottomRight;
            points[5] = bottomLeft;

            // Inset UVs microscopically to avoid sampling neighbor atlas pixels on voxel seams.
            var left = face.Uv.Left + 0.02f * MathF.Sign(face.Uv.Width);
            var right = face.Uv.Right - 0.02f * MathF.Sign(face.Uv.Width);
            var top = face.Uv.Top + 0.02f * MathF.Sign(face.Uv.Height);
            var bottom = face.Uv.Bottom - 0.02f * MathF.Sign(face.Uv.Height);

            texture[0] = new SKPoint(left, top);
            texture[1] = new SKPoint(right, top);
            texture[2] = new SKPoint(right, bottom);
            texture[3] = new SKPoint(left, top);
            texture[4] = new SKPoint(right, bottom);
            texture[5] = new SKPoint(left, bottom);

            var c = new SKColor(face.Shade, face.Shade, face.Shade);
            var colors = new[] { c, c, c, c, c, c };
            paint.Shader = face.Cape && _capeShader is not null ? _capeShader : _skinShader;
            canvas.DrawVertices(SKVertexMode.Triangles, points, texture, colors, paint);
        }

        canvas.Restore();
    }

    private List<SkinFace> BuildFaces()
    {
        var faces = new List<SkinFace>(96);
        var modern = _textureHeight >= 64;
        var slim = _model == SkinModel.Slim;
        var armWidth = slim ? 3f : 4f;
        const float armOffset = 4f;

        // Head
        AddBox(faces, -4, 24, -4, 4, 32, 4, HeadUv(0, 0), overlay: false);
        if (modern) AddBox(faces, -4.42f, 23.58f, -4.42f, 4.42f, 32.42f, 4.42f, HeadUv(32, 0), overlay: true);

        // Torso
        AddBox(faces, -4, 12, -2, 4, 24, 2, BodyUv(20, 20), overlay: false);
        if (modern) AddBox(faces, -4.24f, 11.76f, -2.26f, 4.24f, 24.24f, 2.26f, BodyUv(20, 36), overlay: true);

        // Right arm (viewer left)
        AddBox(faces, -armOffset - armWidth, 12, -2, -armOffset, 24, 2, ArmUv(44, 20, armWidth), overlay: false);
        if (modern)
            AddBox(faces, -armOffset - armWidth - 0.25f, 11.75f, -2.25f, -armOffset + 0.08f, 24.25f, 2.25f,
                ArmUv(44, 36, armWidth), overlay: true);

        // Left arm (viewer right)
        var leftArmUv = modern ? ArmUv(36, 52, armWidth) : MirrorHorizontally(ArmUv(44, 20, armWidth));
        AddBox(faces, armOffset, 12, -2, armOffset + armWidth, 24, 2, leftArmUv, overlay: false);
        if (modern)
            AddBox(faces, armOffset - 0.08f, 11.75f, -2.25f, armOffset + armWidth + 0.25f, 24.25f, 2.25f,
                ArmUv(52, 52, armWidth), overlay: true);

        // Right leg (viewer left)
        AddBox(faces, -4, 0, -2, 0, 12, 2, LegUv(4, 20), overlay: false);
        if (modern) AddBox(faces, -4.25f, -0.25f, -2.25f, -0.02f, 12.25f, 2.25f, LegUv(4, 36), overlay: true);

        // Left leg (viewer right)
        var leftLegUv = modern ? LegUv(20, 52) : MirrorHorizontally(LegUv(4, 20));
        AddBox(faces, 0, 0, -2, 4, 12, 2, leftLegUv, overlay: false);
        if (modern) AddBox(faces, 0.02f, -0.25f, -2.25f, 4.25f, 12.25f, 2.25f, LegUv(4, 52), overlay: true);

        // Cape behind torso
        if (_capeShader is not null)
            AddBox(faces, -5, 8, -3.35f, 5, 24, -2.35f, CapeUv(), overlay: false, cape: true);

        return faces;
    }

    private static byte ComputeShade(SkinPoint normal)
    {
        // Subtle Mojang-style directional lighting so faces remain clearly distinguishable.
        var light = MathF.Max(0f, normal.X * 0.25f + normal.Y * 0.55f + normal.Z * 0.45f);
        var val = 205f + light * 50f;
        return (byte)Math.Clamp((int)val, 185, 255);
    }

    private static void AddBox(List<SkinFace> faces, float x0, float y0, float z0, float x1, float y1, float z1,
        BoxUv uv, bool overlay, bool cape = false)
    {
        // Front (+Z)
        faces.Add(new SkinFace(new[]
        {
            new SkinPoint(x0, y1, z1), new SkinPoint(x1, y1, z1),
            new SkinPoint(x1, y0, z1), new SkinPoint(x0, y0, z1)
        }, new SkinPoint(0, 0, 1), uv.Front, overlay, cape));
        // Back (-Z)
        faces.Add(new SkinFace(new[]
        {
            new SkinPoint(x1, y1, z0), new SkinPoint(x0, y1, z0),
            new SkinPoint(x0, y0, z0), new SkinPoint(x1, y0, z0)
        }, new SkinPoint(0, 0, -1), uv.Back, overlay, cape));
        // Character Left (+X, viewer right)
        faces.Add(new SkinFace(new[]
        {
            new SkinPoint(x1, y1, z1), new SkinPoint(x1, y1, z0),
            new SkinPoint(x1, y0, z0), new SkinPoint(x1, y0, z1)
        }, new SkinPoint(1, 0, 0), uv.Left, overlay, cape));
        // Character Right (-X, viewer left)
        faces.Add(new SkinFace(new[]
        {
            new SkinPoint(x0, y1, z0), new SkinPoint(x0, y1, z1),
            new SkinPoint(x0, y0, z1), new SkinPoint(x0, y0, z0)
        }, new SkinPoint(-1, 0, 0), uv.Right, overlay, cape));
        // Top (+Y)
        faces.Add(new SkinFace(new[]
        {
            new SkinPoint(x0, y1, z0), new SkinPoint(x1, y1, z0),
            new SkinPoint(x1, y1, z1), new SkinPoint(x0, y1, z1)
        }, new SkinPoint(0, 1, 0), uv.Top, overlay, cape));
        // Bottom (-Y)
        faces.Add(new SkinFace(new[]
        {
            new SkinPoint(x0, y0, z1), new SkinPoint(x1, y0, z1),
            new SkinPoint(x1, y0, z0), new SkinPoint(x0, y0, z0)
        }, new SkinPoint(0, -1, 0), uv.Bottom, overlay, cape));
    }

    private static BoxUv MirrorHorizontally(BoxUv uv)
    {
        static SKRect FlipX(SKRect r) => new(r.Right, r.Top, r.Left, r.Bottom);
        return new BoxUv(
            FlipX(uv.Top),
            FlipX(uv.Bottom),
            FlipX(uv.Left),
            FlipX(uv.Front),
            FlipX(uv.Right),
            FlipX(uv.Back));
    }

    private static BoxUv CapeUv() => new(
        SKRect.Create(1, 0, 10, 1),
        SKRect.Create(11, 0, 10, 1),
        SKRect.Create(0, 1, 1, 16),
        SKRect.Create(12, 1, 10, 16),
        SKRect.Create(11, 1, 1, 16),
        SKRect.Create(1, 1, 10, 16));

    private static BoxUv HeadUv(float x, float y) => new(
        SKRect.Create(x + 8, y, 8, 8),
        SKRect.Create(x + 16, y, 8, 8),
        SKRect.Create(x, y + 8, 8, 8),
        SKRect.Create(x + 8, y + 8, 8, 8),
        SKRect.Create(x + 16, y + 8, 8, 8),
        SKRect.Create(x + 24, y + 8, 8, 8));

    private static BoxUv BodyUv(float x, float y) => new(
        SKRect.Create(x, y - 4, 8, 4),
        SKRect.Create(x + 8, y - 4, 8, 4),
        SKRect.Create(x - 4, y, 4, 12),
        SKRect.Create(x, y, 8, 12),
        SKRect.Create(x + 8, y, 4, 12),
        SKRect.Create(x + 12, y, 8, 12));

    private static BoxUv ArmUv(float x, float y, float width)
    {
        const float side = 4f;
        return new BoxUv(
            SKRect.Create(x, y - 4, width, 4),
            SKRect.Create(x + width, y - 4, width, 4),
            SKRect.Create(x - side, y, side, 12),
            SKRect.Create(x, y, width, 12),
            SKRect.Create(x + width, y, side, 12),
            SKRect.Create(x + width + side, y, width, 12));
    }

    private static BoxUv LegUv(float x, float y) => new(
        SKRect.Create(x, y - 4, 4, 4),
        SKRect.Create(x + 4, y - 4, 4, 4),
        SKRect.Create(x - 4, y, 4, 12),
        SKRect.Create(x, y, 4, 12),
        SKRect.Create(x + 4, y, 4, 12),
        SKRect.Create(x + 8, y, 4, 12));

    private SkinPoint Rotate(SkinPoint point)
    {
        var cosYaw = MathF.Cos(_yaw);
        var sinYaw = MathF.Sin(_yaw);
        var x = point.X * cosYaw + point.Z * sinYaw;
        var z = -point.X * sinYaw + point.Z * cosYaw;
        var cosPitch = MathF.Cos(_pitch);
        var sinPitch = MathF.Sin(_pitch);
        var y = point.Y * cosPitch - z * sinPitch;
        z = point.Y * sinPitch + z * cosPitch;
        return new SkinPoint(x, y, z);
    }

    private readonly record struct ProjectedFace(SkinPoint[] Points, SKRect Uv, float DistanceSq, bool Overlay,
        bool Cape, byte Shade);

    private readonly record struct BoxUv(SKRect Top, SKRect Bottom, SKRect Right, SKRect Front, SKRect Left, SKRect Back);
}
