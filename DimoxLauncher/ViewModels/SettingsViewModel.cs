using System.Collections.ObjectModel;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DimoxLauncher.Localization;
using DimoxLauncher.Services;

namespace DimoxLauncher.ViewModels;

/// <summary>
/// Launcher preferences: language (with instant switching), appearance, storage locations
/// and data tools. Every change is persisted immediately through <see cref="SettingsService"/>.
/// </summary>
public partial class SettingsViewModel : PageViewModelBase
{
    private readonly SettingsService _settings;
    private readonly ThemeService _theme;
    private readonly NotificationService _notifications;
    private readonly DialogService _dialogs;
    private readonly AppPaths _paths;
    private readonly IAppLogger _logger;

    [ObservableProperty] private bool _isDarkTheme;
    [ObservableProperty] private bool _isLightTheme;
    [ObservableProperty] private string _minecraftDirectory = string.Empty;
    [ObservableProperty] private string _downloadDirectory = string.Empty;

    public SettingsViewModel(AppState appState, SettingsService settings, ThemeService theme,
        NotificationService notifications, DialogService dialogs, AppPaths paths, IAppLogger logger)
        : base("Nav.Settings", "Page.Settings.Subtitle")
    {
        _settings = settings;
        _theme = theme;
        _notifications = notifications;
        _dialogs = dialogs;
        _paths = paths;
        _logger = logger;

        Languages.Add(new LanguageOptionViewModel(string.Empty, string.Empty, true, SelectLanguageAsync));
        foreach (var language in LocalizationService.SupportedLanguages)
            Languages.Add(new LanguageOptionViewModel(language.Code, language.NativeName, false, SelectLanguageAsync));

        foreach (var palette in ThemeService.Palettes)
            Accents.Add(new AccentOptionViewModel(palette.Key, palette.Hex, SelectAccentAsync));

        RefreshSettingsState();
    }

    public ObservableCollection<LanguageOptionViewModel> Languages { get; } = new();
    public ObservableCollection<AccentOptionViewModel> Accents { get; } = new();

    public bool IsSystemLanguageActive => string.IsNullOrWhiteSpace(_settings.Settings.Language);
    public string DisplayLanguage => Loc.T($"Language.{Loc.CurrentLanguage}.Name");
    public string DetectedLanguageName => Loc.T($"Language.{LocalizationService.DetectSystemLanguage()}.Name");
    public string SystemLanguageDetail => Loc.F("Settings.Language.SystemCurrent", DetectedLanguageName);
    public string DataLocation => Loc.F("Settings.Storage.Data", _paths.DataDirectory);

    public string AppVersion => "v" +
        (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");

    public string AboutDescription => Loc.F("Settings.About.Description", AppVersion);

    protected override void OnLanguageChanged(object? sender, EventArgs e)
    {
        base.OnLanguageChanged(sender, e);
        OnPropertyChanged(nameof(DisplayLanguage));
        OnPropertyChanged(nameof(DetectedLanguageName));
        OnPropertyChanged(nameof(SystemLanguageDetail));
        OnPropertyChanged(nameof(DataLocation));
        OnPropertyChanged(nameof(AboutDescription));
        RaiseLanguageState();
    }

    private void RefreshSettingsState()
    {
        MinecraftDirectory = _settings.MinecraftDirectory;
        DownloadDirectory = _settings.DownloadDirectory;
        IsDarkTheme = _settings.Settings.Theme != "Light";
        IsLightTheme = !IsDarkTheme;
        RaiseLanguageState();
        RaiseAccentState();
    }

    private void RaiseLanguageState()
    {
        var preference = _settings.Settings.Language;
        var normalized = LocalizationService.NormalizeLanguage(preference);
        foreach (var language in Languages)
        {
            language.IsActive = language.IsSystem
                ? string.IsNullOrWhiteSpace(preference)
                : !language.IsSystem && string.Equals(normalized, language.Code, StringComparison.OrdinalIgnoreCase);
        }

        OnPropertyChanged(nameof(IsSystemLanguageActive));
    }

    private void RaiseAccentState()
    {
        foreach (var accent in Accents)
            accent.IsActive = string.Equals(accent.Key, _settings.Settings.Accent, StringComparison.OrdinalIgnoreCase);
    }

    private async Task SelectLanguageAsync(LanguageOptionViewModel option)
    {
        if (option.IsSystem)
        {
            if (IsSystemLanguageActive) return;
            _settings.Settings.Language = string.Empty;
            LocalizationService.Instance.SetLanguage(LocalizationService.DetectSystemLanguage());
        }
        else
        {
            var code = LocalizationService.NormalizeLanguage(option.Code) ?? LocalizationService.DefaultLanguage;
            if (string.Equals(_settings.Settings.Language, code, StringComparison.OrdinalIgnoreCase)) return;
            _settings.Settings.Language = code;
            LocalizationService.Instance.SetLanguage(code);
        }

        RaiseLanguageState();
        OnPropertyChanged(nameof(DetectedLanguageName));
        OnPropertyChanged(nameof(SystemLanguageDetail));
        await PersistAsync();

        if (option.IsSystem)
            _notifications.Show(L("Settings.SystemLanguageTitle"), L("Settings.SystemLanguageMessage"));
        else
            _notifications.Show(L("Settings.LanguageChangedTitle"),
                Loc.F("Settings.LanguageChangedMessage", option.DisplayName));
    }

    [RelayCommand]
    private async Task SelectThemeAsync(string? theme)
    {
        var normalized = theme == "Light" ? "Light" : "Dark";
        if (string.Equals(_settings.Settings.Theme, normalized, StringComparison.OrdinalIgnoreCase)) return;

        _settings.Settings.Theme = normalized;
        _theme.Apply(_settings.Settings);
        IsDarkTheme = normalized == "Dark";
        IsLightTheme = !IsDarkTheme;
        await PersistAsync();
        _notifications.Show(L("Settings.AppearanceChangedTitle"), L("Settings.AppearanceChangedMessage"));
    }

    private async Task SelectAccentAsync(AccentOptionViewModel option)
    {
        if (string.Equals(_settings.Settings.Accent, option.Key, StringComparison.OrdinalIgnoreCase)) return;

        _settings.Settings.Accent = option.Key;
        _theme.Apply(_settings.Settings);
        RaiseAccentState();
        await PersistAsync();
        _notifications.Show(L("Settings.AppearanceChangedTitle"), L("Settings.AppearanceChangedMessage"));
    }

    [RelayCommand]
    private async Task BrowseMinecraftDirectoryAsync()
    {
        var folder = await _dialogs.PickFolderAsync(L("Settings.Picker.MinecraftDirectory"), MinecraftDirectory);
        if (string.IsNullOrWhiteSpace(folder)) return;
        _settings.Settings.MinecraftDirectory = AppPaths.NormalizePath(folder);
        MinecraftDirectory = _settings.MinecraftDirectory;
        await PersistAsync();
    }

    [RelayCommand]
    private async Task BrowseDownloadDirectoryAsync()
    {
        var folder = await _dialogs.PickFolderAsync(L("Settings.Picker.DownloadDirectory"), DownloadDirectory);
        if (string.IsNullOrWhiteSpace(folder)) return;
        _settings.Settings.DownloadDirectory = AppPaths.NormalizePath(folder);
        DownloadDirectory = _settings.DownloadDirectory;
        await PersistAsync();
    }

    [RelayCommand]
    private void OpenMinecraftDirectory() => _dialogs.OpenFolder(_settings.MinecraftDirectory);

    [RelayCommand]
    private void OpenDownloadDirectory() => _dialogs.OpenFolder(_settings.DownloadDirectory);

    [RelayCommand]
    private void OpenLogsFolder() => _dialogs.OpenFolder(_paths.LogsDirectory);

    [RelayCommand]
    private void OpenDataFolder() => _dialogs.OpenFolder(_paths.DataDirectory);

    private async Task PersistAsync()
    {
        try
        {
            await _settings.SaveAsync();
        }
        catch (Exception ex)
        {
            _logger.Error("Could not save settings.", ex, "Settings");
            _notifications.Error(L("Settings.SaveFailedTitle"), ex.Message);
        }
    }
}
