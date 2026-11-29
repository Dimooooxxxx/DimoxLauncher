using CommunityToolkit.Mvvm.ComponentModel;
using DimoxLauncher.Localization;

namespace DimoxLauncher.ViewModels;

public abstract partial class ViewModelBase : ObservableObject
{
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string? _busyMessage;

    protected static string L(string key) => Loc.T(key);
    protected static string LFormat(string key, params object?[] args) => Loc.F(key, args);
}

public abstract class PageViewModelBase : ViewModelBase
{
    private readonly string _titleKey;
    private readonly string _subtitleKey;

    protected PageViewModelBase(string titleKey, string subtitleKey)
    {
        _titleKey = titleKey;
        _subtitleKey = subtitleKey;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
    }

    public string Title => Loc.T(_titleKey);
    public string Subtitle => Loc.T(_subtitleKey);

    public virtual Task OnNavigatedToAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>Re-raises localised labels. Derived pages extend this for their own computed strings.</summary>
    protected virtual void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Subtitle));
    }
}
