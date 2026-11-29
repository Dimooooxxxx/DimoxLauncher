using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using DimoxLauncher.Services;

namespace DimoxLauncher.Controls;

/// <summary>
/// Draws a pixel-art isometric block for built-in installation icons, or a rounded custom
/// image when one has been uploaded. Rendering is vector-based and fully cross-platform.
/// </summary>
public sealed class InstallationIcon : Control
{
    public static readonly StyledProperty<string?> IconKeyProperty =
        AvaloniaProperty.Register<InstallationIcon, string?>(nameof(IconKey), "grass");

    public static readonly StyledProperty<string?> CustomIconPathProperty =
        AvaloniaProperty.Register<InstallationIcon, string?>(nameof(CustomIconPath));

    private Bitmap? _customBitmap;
    private string? _loadedPath;

    static InstallationIcon()
    {
        AffectsRender<InstallationIcon>(IconKeyProperty, CustomIconPathProperty);
        AffectsMeasure<InstallationIcon>(IconKeyProperty, CustomIconPathProperty);
    }

    public string? IconKey
    {
        get => GetValue(IconKeyProperty);
        set => SetValue(IconKeyProperty, value);
    }

    public string? CustomIconPath
    {
        get => GetValue(CustomIconPathProperty);
        set => SetValue(CustomIconPathProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 4) return;

        var customPath = CustomIconPath;
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
        {
            DrawCustom(context, customPath, size);
            return;
        }

        DrawBuiltIn(context, size, IconService.NormalizeKey(IconKey));
    }

    private void DrawCustom(DrawingContext context, string path, double size)
    {
        try
        {
            if (_customBitmap is null || !string.Equals(_loadedPath, path, StringComparison.OrdinalIgnoreCase))
            {
                _customBitmap?.Dispose();
                _customBitmap = new Bitmap(path);
                _loadedPath = path;
            }

            var image = _customBitmap;
            var source = new Rect(0, 0, image.PixelSize.Width, image.PixelSize.Height);
            var scale = Math.Max(size / source.Width, size / source.Height);
            var sourceWidth = size / scale;
            var sourceHeight = size / scale;
            var crop = new Rect((source.Width - sourceWidth) / 2, (source.Height - sourceHeight) / 2, sourceWidth, sourceHeight);

            var bounds = new Rect(0, 0, size, size);
            var radius = size * 0.16;
            using (context.PushClip(new RoundedRect(bounds, radius)))
            {
                context.DrawImage(image, crop, new Rect(0, 0, size, size));
                context.DrawRectangle(null, BorderPen(size), new RoundedRect(bounds.Deflate(size * 0.012), radius));
            }
        }
        catch
        {
            DrawBuiltIn(context, size, IconService.NormalizeKey(IconKey));
        }
    }

    private void DrawBuiltIn(DrawingContext context, double size, string key)
    {
        var palette = Palette.For(key);
        var outer = new Rect(0, 0, size, size);
        var padding = size * 0.08;
        var cubeWidth = size - padding * 2;
        var cubeHeight = cubeWidth * 0.92;
        var cx = size / 2;
        var top = (size - cubeHeight) / 2;
        var left = cx - cubeWidth / 2;
        var right = cx + cubeWidth / 2;

        var topFace = new[]
        {
            new Point(cx, top),
            new Point(right, top + cubeHeight * 0.24),
            new Point(cx, top + cubeHeight * 0.48),
            new Point(left, top + cubeHeight * 0.24)
        };
        var leftFace = new[]
        {
            new Point(left, top + cubeHeight * 0.24),
            new Point(cx, top + cubeHeight * 0.48),
            new Point(cx, top + cubeHeight * 0.96),
            new Point(left, top + cubeHeight * 0.72)
        };
        var rightFace = new[]
        {
            new Point(cx, top + cubeHeight * 0.48),
            new Point(right, top + cubeHeight * 0.24),
            new Point(right, top + cubeHeight * 0.72),
            new Point(cx, top + cubeHeight * 0.96)
        };

        var topGeometry = Polygon(topFace);
        var leftGeometry = Polygon(leftFace);
        var rightGeometry = Polygon(rightFace);

        // Soft footprint under the block keeps it grounded on dark and light themes.
        var shadow = new EllipseGeometry(new Rect(left + cubeWidth * 0.06, top + cubeHeight * 0.86,
            cubeWidth * 0.88, cubeHeight * 0.17));
        context.DrawGeometry(new SolidColorBrush(Color.FromArgb(56, 0, 0, 0)), null, shadow);

        context.DrawGeometry(palette.Top, null, topGeometry);
        context.DrawGeometry(palette.Left, null, leftGeometry);
        context.DrawGeometry(palette.Right, null, rightGeometry);

        var seed = StableSeed(key);
        DrawTexture(context, topGeometry, new Rect(cx - cubeWidth / 2, top, cubeWidth, cubeHeight * 0.48), palette,
            seed, 7, size);
        DrawTexture(context, leftGeometry, new Rect(left, top + cubeHeight * 0.24, cubeWidth / 2, cubeHeight * 0.72),
            palette, seed + 17, 6, size);
        DrawTexture(context, rightGeometry, new Rect(cx, top + cubeHeight * 0.24, cubeWidth / 2, cubeHeight * 0.72),
            palette, seed + 31, 5, size);

        if (key is "grass")
        {
            var rimLeft = Polygon(new[]
            {
                new Point(left, top + cubeHeight * 0.24),
                new Point(cx, top + cubeHeight * 0.48),
                new Point(cx, top + cubeHeight * 0.55),
                new Point(left, top + cubeHeight * 0.31)
            });
            var rimRight = Polygon(new[]
            {
                new Point(cx, top + cubeHeight * 0.48),
                new Point(right, top + cubeHeight * 0.24),
                new Point(right, top + cubeHeight * 0.31),
                new Point(cx, top + cubeHeight * 0.55)
            });
            context.DrawGeometry(palette.Accent, null, rimLeft);
            context.DrawGeometry(palette.Accent, null, rimRight);
        }
        else if (key is "tnt")
        {
            DrawBand(context, leftGeometry, left, top + cubeHeight * 0.44, cubeWidth / 2, cubeHeight * 0.14);
            DrawBand(context, rightGeometry, cx, top + cubeHeight * 0.38, cubeWidth / 2, cubeHeight * 0.14);
        }
        else if (key is "oak")
        {
            var linePen = new Pen(new SolidColorBrush(Color.FromArgb(90, 40, 24, 12)), Math.Max(1, size * 0.018));
            context.DrawLine(linePen, new Point(left + cubeWidth * 0.06, top + cubeHeight * 0.42),
                new Point(cx - cubeWidth * 0.06, top + cubeHeight * 0.62));
            context.DrawLine(linePen, new Point(cx + cubeWidth * 0.06, top + cubeHeight * 0.62),
                new Point(right - cubeWidth * 0.06, top + cubeHeight * 0.42));
        }
        else if (key is "bookshelf")
        {
            DrawBand(context, leftGeometry, left, top + cubeHeight * 0.52, cubeWidth / 2, cubeHeight * 0.12);
            DrawBand(context, rightGeometry, cx, top + cubeHeight * 0.46, cubeWidth / 2, cubeHeight * 0.12);
        }

        var outline = new Pen(new SolidColorBrush(Color.FromArgb(150, 8, 10, 14)), Math.Max(1, size * 0.018));
        context.DrawGeometry(null, outline, topGeometry);
        context.DrawGeometry(null, outline, leftGeometry);
        context.DrawGeometry(null, outline, rightGeometry);

        // A one-pixel highlight on the top rim adds the final hand-made touch.
        var highlight = new Pen(new SolidColorBrush(Color.FromArgb(72, 255, 255, 255)), Math.Max(1, size * 0.012));
        context.DrawLine(highlight, topFace[0], topFace[1]);
        context.DrawLine(highlight, topFace[0], topFace[3]);

        _ = outer;
    }

    private static void DrawBand(DrawingContext context, Geometry clip, double x, double y, double width, double height)
    {
        using (context.PushGeometryClip(clip))
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(230, 238, 236, 220)), null,
                new Rect(x, y, width, height));
            var markBrush = new SolidColorBrush(Color.FromArgb(210, 42, 30, 24));
            var unit = height * 0.22;
            context.DrawRectangle(markBrush, null, new Rect(x + width * 0.12, y + height * 0.35, width * 0.76, unit));
        }
    }

    private static void DrawTexture(DrawingContext context, Geometry clip, Rect area, Palette palette, int seed,
        int count, double size)
    {
        using (context.PushGeometryClip(clip))
        {
            var random = new Random(seed);
            var pixel = Math.Max(1.2, size * 0.028);
            for (var i = 0; i < count; i++)
            {
                var x = area.X + random.NextDouble() * Math.Max(1, area.Width - pixel);
                var y = area.Y + random.NextDouble() * Math.Max(1, area.Height - pixel);
                var brush = i % 3 == 0 ? palette.Accent : palette.Speckle;
                context.DrawRectangle(brush, null, new Rect(x, y, pixel, pixel));
            }

            if (palette.Shine is not null)
            {
                var shineSize = pixel * 1.35;
                context.DrawRectangle(palette.Shine, null,
                    new Rect(area.X + area.Width * 0.34, area.Y + area.Height * 0.36, shineSize, shineSize));
            }
        }
    }

    private static StreamGeometry Polygon(IReadOnlyList<Point> points)
    {
        var geometry = new StreamGeometry();
        using var stream = geometry.Open();
        stream.BeginFigure(points[0], true);
        for (var i = 1; i < points.Count; i++)
            stream.LineTo(points[i]);
        stream.EndFigure(true);
        return geometry;
    }

    private static int StableSeed(string value)
    {
        var hash = 17;
        foreach (var c in value)
            hash = unchecked(hash * 31 + c);
        return hash & 0x7FFFFFFF;
    }

    private static IPen BorderPen(double size)
        => new Pen(Brush("BorderStrongBrush", Color.FromArgb(120, 220, 228, 240)), Math.Max(1, size * 0.014));

    private static IBrush Brush(string resourceKey, Color fallback)
    {
        if (Application.Current is not null &&
            Application.Current.Resources.TryGetResource(resourceKey, null, out var value) && value is IBrush brush)
            return brush;
        return new SolidColorBrush(fallback);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _customBitmap?.Dispose();
        _customBitmap = null;
        _loadedPath = null;
    }

    private sealed record Palette(IBrush Top, IBrush Left, IBrush Right, IBrush Accent, IBrush Speckle, IBrush? Shine)
    {
        private static readonly Color DarkOutline = Color.FromArgb(130, 8, 10, 14);

        public static Palette For(string key)
        {
            var baseColor = key switch
            {
                "grass" => Color.Parse("#6DBE45"),
                "dirt" => Color.Parse("#8A5A35"),
                "stone" => Color.Parse("#8C939D"),
                "cobblestone" => Color.Parse("#727A85"),
                "oak" => Color.Parse("#B98B5E"),
                "diamond" => Color.Parse("#49D3E6"),
                "gold" => Color.Parse("#F2C64E"),
                "iron" => Color.Parse("#D6DCE4"),
                "emerald" => Color.Parse("#37D695"),
                "redstone" => Color.Parse("#E5484D"),
                "lapis" => Color.Parse("#3F6BD8"),
                "amethyst" => Color.Parse("#B68CFF"),
                "nether" => Color.Parse("#7D3338"),
                "ender" => Color.Parse("#DDD8A6"),
                "obsidian" => Color.Parse("#352B46"),
                "tnt" => Color.Parse("#D94B3F"),
                _ => Color.Parse("#84E15A")
            };

            var accent = key switch
            {
                "grass" => Color.Parse("#7BD94F"),
                "diamond" => Color.Parse("#A9F4FF"),
                "emerald" => Color.Parse("#8CF0C4"),
                "redstone" => Color.Parse("#FF8688"),
                "lapis" => Color.Parse("#8FA9FF"),
                "amethyst" => Color.Parse("#DDC6FF"),
                "gold" => Color.Parse("#FFE6A1"),
                "iron" => Color.Parse("#F2F5F8"),
                "obsidian" => Color.Parse("#5E4B7A"),
                "nether" => Color.Parse("#B85A55"),
                "ender" => Color.Parse("#F5F0C8"),
                _ => baseColor
            };

            var top = new SolidColorBrush(Lighten(baseColor, 0.22));
            var left = new SolidColorBrush(Darken(baseColor, 0.28));
            var right = new SolidColorBrush(Darken(baseColor, 0.10));
            var accentBrush = new SolidColorBrush(WithAlpha(accent, 200));
            var speckle = new SolidColorBrush(Color.FromArgb(75, 20, 24, 30));
            IBrush? shine = key is "diamond" or "gold" or "emerald" or "iron" or "lapis" or "amethyst" or "ender"
                ? new SolidColorBrush(Color.FromArgb(210, 255, 255, 255))
                : null;
            _ = DarkOutline;
            return new Palette(top, left, right, accentBrush, speckle, shine);
        }

        private static Color Lighten(Color color, double amount)
            => Color.FromRgb(
                (byte)Math.Clamp(color.R + (255 - color.R) * amount, 0, 255),
                (byte)Math.Clamp(color.G + (255 - color.G) * amount, 0, 255),
                (byte)Math.Clamp(color.B + (255 - color.B) * amount, 0, 255));

        private static Color Darken(Color color, double amount)
            => Color.FromRgb(
                (byte)Math.Clamp(color.R * (1 - amount), 0, 255),
                (byte)Math.Clamp(color.G * (1 - amount), 0, 255),
                (byte)Math.Clamp(color.B * (1 - amount), 0, 255));

        private static Color WithAlpha(Color color, byte alpha)
            => Color.FromArgb(alpha, color.R, color.G, color.B);
    }
}
