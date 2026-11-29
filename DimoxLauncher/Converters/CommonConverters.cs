using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;

namespace DimoxLauncher.Converters;

/// <summary>
/// Resolves a resource key (for example "IconHome") to the resource in the application dictionary.
/// Keeps navigation icon data in XAML while still allowing fully data-driven navigation items.
/// </summary>
public sealed class GeometryResourceConverter : IValueConverter
{
    public static readonly GeometryResourceConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string key || Application.Current is null)
            return null;
        return Application.Current.Resources.TryGetResource(key, null, out var resource) ? resource : null;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class BoolInverterConverter : IValueConverter
{
    public static readonly BoolInverterConverter Instance = new();
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is bool b && !b;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is bool b && !b;
}

public sealed class NullToBoolConverter : IValueConverter
{
    public static readonly NullToBoolConverter Instance = new();
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not null;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class StringNotEmptyConverter : IValueConverter
{
    public static readonly StringNotEmptyConverter Instance = new();
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => !string.IsNullOrWhiteSpace(value as string);
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class NotVanillaLoaderConverter : IValueConverter
{
    public static readonly NotVanillaLoaderConverter Instance = new();
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is ModLoaderType loader && loader != ModLoaderType.Vanilla;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class InstallStateConverter : IValueConverter
{
    public static readonly InstallStateConverter Instance = new();
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? Loc.T("Editor.Preview.NeedsInstall") : Loc.T("Editor.Preview.Ready");
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class BrushResourceConverter : IValueConverter
{
    public static readonly BrushResourceConverter Instance = new();
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value as string;
        if (string.IsNullOrWhiteSpace(key)) key = "TextMutedBrush";
        if (Application.Current is not null && Application.Current.Resources.TryGetResource(key, null, out var resource) &&
            resource is IBrush brush)
            return brush;
        return Brushes.Gray;
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class LoaderToBrushConverter : IValueConverter
{
    public static readonly LoaderToBrushConverter Instance = new();
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value is ModLoaderType loader
            ? loader switch
            {
                ModLoaderType.Fabric => "GoldBrush",
                ModLoaderType.Quilt => "AmethystBrush",
                ModLoaderType.Forge => "RedstoneBrush",
                ModLoaderType.NeoForge => "InfoBrush",
                _ => "SuccessBrush"
            }
            : "SuccessBrush";
        if (Application.Current is not null && Application.Current.Resources.TryGetResource(key, null, out var resource) &&
            resource is IBrush brush)
            return brush;
        return Brushes.LimeGreen;
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class InstalledStatusBrushConverter : IValueConverter
{
    public static readonly InstalledStatusBrushConverter Instance = new();
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value is true ? "SuccessBrush" : "WarningBrush";
        if (Application.Current is not null && Application.Current.Resources.TryGetResource(key, null, out var resource) &&
            resource is IBrush brush)
            return brush;
        return Brushes.Goldenrod;
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class NotificationKindToBrushConverter : IValueConverter
{
    public static readonly NotificationKindToBrushConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value is NotificationKind kind
            ? kind switch
            {
                NotificationKind.Success => "SuccessBrush",
                NotificationKind.Warning => "WarningBrush",
                NotificationKind.Error => "DangerBrush",
                _ => "InfoBrush"
            }
            : "InfoBrush";
        if (Application.Current is not null && Application.Current.Resources.TryGetResource(key, null, out var resource) && resource is IBrush brush)
            return brush;
        return Brushes.DodgerBlue;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
