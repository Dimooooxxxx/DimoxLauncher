using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using DimoxLauncher.Localization;

namespace DimoxLauncher.ViewModels;

public partial class NavItemViewModel : ObservableObject
{
    private readonly string _titleKey;

    public NavItemViewModel(string key, string titleKey, string iconKey, PageViewModelBase page, ICommand selectCommand)
    {
        Key = key;
        _titleKey = titleKey;
        IconKey = iconKey;
        Page = page;
        SelectCommand = selectCommand;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
    }

    public string Key { get; }
    public string Title => Loc.T(_titleKey);
    public string IconKey { get; }
    public PageViewModelBase Page { get; }
    public ICommand SelectCommand { get; }

    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isEnabled = true;
    [ObservableProperty] private string? _badge;

    public string? DisabledTip => IsEnabled ? null : Loc.T("Nav.ComingSoon");

    partial void OnIsEnabledChanged(bool value) => OnPropertyChanged(nameof(DisabledTip));

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(DisabledTip));
    }
}
