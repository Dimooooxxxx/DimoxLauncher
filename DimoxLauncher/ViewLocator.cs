using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using DimoxLauncher.Localization;
using DimoxLauncher.ViewModels;

namespace DimoxLauncher;

public sealed class ViewLocator : IDataTemplate
{
    public Control? Build(object? param)
    {
        if (param is null) return null;
        var viewModelName = param.GetType().FullName!;
        var viewName = viewModelName.Replace("ViewModels", "Views", StringComparison.Ordinal)
            .Replace("ViewModel", "View", StringComparison.Ordinal);
        var type = Type.GetType(viewName);
        if (type is not null && typeof(Control).IsAssignableFrom(type))
        {
            try { return (Control)Activator.CreateInstance(type)!; }
            catch (Exception ex)
            {
                return new TextBlock { Text = Loc.F("App.View.CreateFailed", viewName, ex.Message), Margin = new Thickness(20) };
            }
        }

        return new TextBlock
        {
            Text = Loc.F("App.View.NotFound", viewName),
            Margin = new Thickness(20),
            TextWrapping = Avalonia.Media.TextWrapping.Wrap
        };
    }

    public bool Match(object? data) => data is ViewModelBase;
}
