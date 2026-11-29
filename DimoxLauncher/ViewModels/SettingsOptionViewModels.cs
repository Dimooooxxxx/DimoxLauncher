using System.Windows.Input;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DimoxLauncher.Localization;

namespace DimoxLauncher.ViewModels;

/// <summary>One selectable language (or the "follow the system" entry).</summary>
public sealed partial class LanguageOptionViewModel : ObservableObject
{
    private readonly Func<LanguageOptionViewModel, Task> _selectAsync;

    public LanguageOptionViewModel(string code, string nativeName, bool isSystem,
        Func<LanguageOptionViewModel, Task> selectAsync)
    {
        Code = code;
        NativeName = nativeName;
        IsSystem = isSystem;
        _selectAsync = selectAsync;
        SelectCommand = new AsyncRelayCommand(() => _selectAsync(this));
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
    }

    public string Code { get; }
    public string NativeName { get; }
    public bool IsSystem { get; }
    public ICommand SelectCommand { get; }

    [ObservableProperty] private bool _isActive;

    public string DisplayName => IsSystem ? Loc.T("Settings.Language.System") : NativeName;

    public string Detail => IsSystem
        ? Loc.F("Settings.Language.SystemCurrent",
            Loc.T($"Language.{LocalizationService.DetectSystemLanguage()}.Name"))
        : $"{Loc.T($"Language.{Code}.Name")} · {Code}";

    public string ActiveLabel => Loc.T("Settings.Language.Active");

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(ActiveLabel));
    }
}

/// <summary>One accent swatch from the theme palette.</summary>
public sealed partial class AccentOptionViewModel : ObservableObject
{
    private readonly Func<AccentOptionViewModel, Task> _selectAsync;

    public AccentOptionViewModel(string key, string hex, Func<AccentOptionViewModel, Task> selectAsync)
    {
        Key = key;
        Hex = hex;
        _selectAsync = selectAsync;
        Swatch = new SolidColorBrush(Color.Parse(hex));
        SelectCommand = new AsyncRelayCommand(() => _selectAsync(this));
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
    }

    public string Key { get; }
    public string Hex { get; }
    public IBrush Swatch { get; }
    public ICommand SelectCommand { get; }

    [ObservableProperty] private bool _isActive;

    public string DisplayName => Loc.T($"Accent.{Key}.Name");
    public string Description => Loc.T($"Accent.{Key}.Description");
    public string ActiveLabel => Loc.T("Settings.Language.Active");

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(ActiveLabel));
    }
}
