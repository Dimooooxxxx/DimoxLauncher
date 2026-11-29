using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace DimoxLauncher.Controls;

/// <summary>Interactive, pixel-crisp crop viewport used by the icon upload flow.</summary>
public sealed class IconCropView : Control
{
    public static readonly StyledProperty<Bitmap?> SourceProperty =
        AvaloniaProperty.Register<IconCropView, Bitmap?>(nameof(Source));

    public static readonly StyledProperty<double> ZoomProperty =
        AvaloniaProperty.Register<IconCropView, double>(nameof(Zoom), 1);

    public static readonly StyledProperty<double> OffsetXProperty =
        AvaloniaProperty.Register<IconCropView, double>(nameof(OffsetX));

    public static readonly StyledProperty<double> OffsetYProperty =
        AvaloniaProperty.Register<IconCropView, double>(nameof(OffsetY));

    static IconCropView()
    {
        AffectsRender<IconCropView>(SourceProperty, ZoomProperty, OffsetXProperty, OffsetYProperty);
    }

    public Bitmap? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public double Zoom
    {
        get => GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    public double OffsetX
    {
        get => GetValue(OffsetXProperty);
        set => SetValue(OffsetXProperty, value);
    }

    public double OffsetY
    {
        get => GetValue(OffsetYProperty);
        set => SetValue(OffsetYProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 4) return;

        var viewport = new Rect((Bounds.Width - size) / 2, (Bounds.Height - size) / 2, size, size);
        var radius = 12.0;

        // Transparency checkerboard.
        var backdrop = ResourceBrush("PreviewBackdropBrush", Color.Parse("#101720"));
        var tile = ResourceBrush("SurfaceSunkenBrush", Color.Parse("#0F141C"));
        using (context.PushClip(new RoundedRect(viewport, radius)))
        {
            context.FillRectangle(backdrop, viewport);
            var cell = Math.Max(12, size / 20);
            for (var y = 0; y * cell < size; y++)
            {
                for (var x = 0; x * cell < size; x++)
                {
                    if ((x + y) % 2 == 0) continue;
                    context.FillRectangle(tile, new Rect(viewport.X + x * cell, viewport.Y + y * cell, cell, cell));
                }
            }

            var image = Source;
            if (image is not null)
            {
                var sourceWidth = image.PixelSize.Width;
                var sourceHeight = image.PixelSize.Height;
                var zoom = Math.Clamp(Zoom, 1, 6);
                var scale = Math.Max(size / sourceWidth, size / sourceHeight) * zoom;
                var displayedWidth = sourceWidth * scale;
                var displayedHeight = sourceHeight * scale;
                var left = viewport.X + (size - displayedWidth) / 2 + OffsetX;
                var top = viewport.Y + (size - displayedHeight) / 2 + OffsetY;
                context.DrawImage(image, new Rect(0, 0, sourceWidth, sourceHeight),
                    new Rect(left, top, displayedWidth, displayedHeight));
            }
            else
            {
                var text = new FormattedText("No image", System.Globalization.CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, Typeface.Default, 13, ResourceBrush("TextMutedBrush", Color.Parse("#6D7D92")));
                context.DrawText(text, new Point(viewport.X + size / 2 - text.Width / 2,
                    viewport.Y + size / 2 - text.Height / 2));
            }

            // Rule-of-thirds guides and corner brackets.
            var guide = new Pen(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), 1);
            context.DrawLine(guide, new Point(viewport.X + size / 3, viewport.Y),
                new Point(viewport.X + size / 3, viewport.Bottom));
            context.DrawLine(guide, new Point(viewport.X + size * 2 / 3, viewport.Y),
                new Point(viewport.X + size * 2 / 3, viewport.Bottom));
            context.DrawLine(guide, new Point(viewport.X, viewport.Y + size / 3),
                new Point(viewport.Right, viewport.Y + size / 3));
            context.DrawLine(guide, new Point(viewport.X, viewport.Y + size * 2 / 3),
                new Point(viewport.Right, viewport.Y + size * 2 / 3));

            var accent = new Pen(ResourceBrush("AccentBrush", Color.Parse("#84E15A")), 2);
            var bracket = size * 0.06;
            var inset = 6.0;
            context.DrawLine(accent, new Point(viewport.X + inset, viewport.Y + inset + bracket),
                new Point(viewport.X + inset, viewport.Y + inset));
            context.DrawLine(accent, new Point(viewport.X + inset, viewport.Y + inset),
                new Point(viewport.X + inset + bracket, viewport.Y + inset));
            context.DrawLine(accent, new Point(viewport.Right - inset - bracket, viewport.Y + inset),
                new Point(viewport.Right - inset, viewport.Y + inset));
            context.DrawLine(accent, new Point(viewport.Right - inset, viewport.Y + inset),
                new Point(viewport.Right - inset, viewport.Y + inset + bracket));
            context.DrawLine(accent, new Point(viewport.X + inset, viewport.Bottom - inset - bracket),
                new Point(viewport.X + inset, viewport.Bottom - inset));
            context.DrawLine(accent, new Point(viewport.X + inset, viewport.Bottom - inset),
                new Point(viewport.X + inset + bracket, viewport.Bottom - inset));
            context.DrawLine(accent, new Point(viewport.Right - inset - bracket, viewport.Bottom - inset),
                new Point(viewport.Right - inset, viewport.Bottom - inset));
            context.DrawLine(accent, new Point(viewport.Right - inset, viewport.Bottom - inset),
                new Point(viewport.Right - inset, viewport.Bottom - inset - bracket));
        }

        context.DrawRectangle(null, new Pen(ResourceBrush("BorderStrongBrush", Color.Parse("#34445C")), 1),
            new RoundedRect(viewport, radius));
    }

    private static IBrush ResourceBrush(string key, Color fallback)
    {
        if (Application.Current is not null &&
            Application.Current.Resources.TryGetResource(key, null, out var value) && value is IBrush brush)
            return brush;
        return new SolidColorBrush(fallback);
    }
}
