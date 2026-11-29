using Avalonia.Data;
using Avalonia.Markup.Xaml;

namespace DimoxLauncher.Localization;

/// <summary>
/// XAML markup extension: <c>{loc:Tr Key=Nav.Home}</c>. Binds to the localisation
/// indexer so every label updates instantly when the language changes.
/// </summary>
public sealed class TrExtension : MarkupExtension
{
    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        return new Binding($"[{Key}]")
        {
            Source = LocalizationService.Instance,
            Mode = BindingMode.OneWay,
            FallbackValue = Key
        };
    }
}
