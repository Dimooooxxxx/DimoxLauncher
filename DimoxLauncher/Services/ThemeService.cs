using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using DimoxLauncher.Models;

namespace DimoxLauncher.Services;

public sealed record AccentPalette(string Key, string Hex);

public sealed class ThemeService
{
    public static readonly IReadOnlyList<AccentPalette> Palettes = new[]
    {
        new AccentPalette("Lime", "#84E15A"),
        new AccentPalette("Diamond", "#5CD7F2"),
        new AccentPalette("Gold", "#F4C95D"),
        new AccentPalette("Amethyst", "#B68CFF"),
        new AccentPalette("Redstone", "#F05D5E"),
        new AccentPalette("Emerald", "#3FDE9C")
    };

    public AccentPalette CurrentPalette { get; private set; } = Palettes[0];

    public void Apply(AppSettings settings)
    {
        if (Application.Current is null) return;
        Application.Current.RequestedThemeVariant = settings.Theme == "Light" ? ThemeVariant.Light : ThemeVariant.Dark;
        var palette = Palettes.FirstOrDefault(p => p.Key.Equals(settings.Accent, StringComparison.OrdinalIgnoreCase)) ?? Palettes[0];
        ApplyAccent(palette);
    }

    public void ApplyAccent(AccentPalette palette)
    {
        if (Application.Current is null) return;
        CurrentPalette = palette;
        var color = Color.Parse(palette.Hex);
        var hover = Lighten(color, 0.16);
        var pressed = Darken(color, 0.18);
        var soft = Color.FromArgb(46, color.R, color.G, color.B);
        var glow = Color.FromArgb(60, color.R, color.G, color.B);
        var foreground = PerceivedLuminance(color) > 0.55 ? Color.Parse("#0A1208") : Colors.White;

        var resources = Application.Current.Resources;
        resources["AccentColor"] = color;
        resources["AccentBrush"] = new SolidColorBrush(color);
        resources["AccentHoverBrush"] = new SolidColorBrush(hover);
        resources["AccentPressedBrush"] = new SolidColorBrush(pressed);
        resources["AccentSoftBrush"] = new SolidColorBrush(soft);
        resources["AccentGlowBrush"] = new SolidColorBrush(glow);
        resources["AccentForegroundBrush"] = new SolidColorBrush(foreground);
        resources["SystemAccentColor"] = color;
        resources["SystemAccentColorLight1"] = Lighten(color, 0.08);
        resources["SystemAccentColorLight2"] = Lighten(color, 0.16);
        resources["SystemAccentColorLight3"] = Lighten(color, 0.24);
        resources["SystemAccentColorDark1"] = Darken(color, 0.08);
        resources["SystemAccentColorDark2"] = Darken(color, 0.16);
        resources["SystemAccentColorDark3"] = Darken(color, 0.24);
    }

    private static Color Lighten(Color color, double amount)
    {
        byte Blend(byte c) => (byte)Math.Clamp(c + (255 - c) * amount, 0, 255);
        return Color.FromArgb(color.A, Blend(color.R), Blend(color.G), Blend(color.B));
    }

    private static Color Darken(Color color, double amount)
    {
        byte Blend(byte c) => (byte)Math.Clamp(c * (1 - amount), 0, 255);
        return Color.FromArgb(color.A, Blend(color.R), Blend(color.G), Blend(color.B));
    }

    private static double PerceivedLuminance(Color color)
        => (0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B) / 255.0;
}
