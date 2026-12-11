using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Services;

namespace DimoxLauncher.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly AppState _appState;
    private readonly SettingsService _settings;
    private readonly ThemeService _theme;
    private readonly NotificationService _notifications;
    private readonly AppUpdateService _updater;
    private readonly DialogService _dialogs;
    private readonly IAppLogger _logger;

    public MainWindowViewModel(
        AppState appState,
        SettingsService settings,
        ThemeService theme,
        NotificationService notifications,
        AppUpdateService updater,
        DialogService dialogs,
        IAppLogger logger,
        HomeViewModel home,
        InstallationsViewModel installations,
        VersionsViewModel versions,
        BrowseViewModel browse,
        ModsViewModel mods,
        AccountsViewModel accounts,
        DownloadsViewModel downloads,
        SettingsViewModel settingsPage)
    {
        _appState = appState;
        _settings = settings;
        _theme = theme;
        _notifications = notifications;
        _updater = updater;
        _dialogs = dialogs;
        _logger = logger;

        Home = home;
        Installations = installations;
        Versions = versions;
        Browse = browse;
        Mods = mods;
        Accounts = accounts;
        Downloads = downloads;
        SettingsPage = settingsPage;

        TopNavItems = new ObservableCollection<NavItemViewModel>
        {
            CreateNav("home", "Nav.Home", "IconHome", home),
            CreateNav("accounts", "Nav.Accounts", "IconUser", accounts),
            CreateNav("settings", "Nav.Settings", "IconSettings", settingsPage)
        };
        MoreNavItems = new ObservableCollection<NavItemViewModel>
        {
            CreateNav("installations", "Nav.Installations", "IconGrid", installations),
            CreateNav("versions", "Nav.Versions", "IconLayers", versions),
            CreateNav("mods", "Nav.Content", "IconPuzzle", mods),
            CreateNav("browse", "Nav.Browse", "IconCompass", browse),
            CreateNav("downloads", "Nav.Downloads", "IconDownload", downloads)
        };

        _appState.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppState.ActiveAccount) or nameof(AppState.SelectedInstallation) or nameof(AppState.HasInstallations))
                RaiseStateProperties();
        };
        _appState.SelectionChanged += (_, _) => RaiseStateProperties();
        _appState.Installations.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasInstallations));
            OnPropertyChanged(nameof(InstallationCountLabel));
        };
        _appState.Accounts.CollectionChanged += (_, _) => OnPropertyChanged(nameof(AccountCountLabel));
        LocalizationService.Instance.LanguageChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(InstallationCountLabel));
            OnPropertyChanged(nameof(AccountCountLabel));
            OnPropertyChanged(nameof(ActiveAccountName));
            OnPropertyChanged(nameof(ActiveAccountTypeLabel));
            OnPropertyChanged(nameof(AppUpdateButtonText));
            OnPropertyChanged(nameof(AppUpdateButtonTip));
        };
    }

    public HomeViewModel Home { get; }
    public InstallationsViewModel Installations { get; }
    public VersionsViewModel Versions { get; }
    public BrowseViewModel Browse { get; }
    public ModsViewModel Mods { get; }
    public AccountsViewModel Accounts { get; }
    public DownloadsViewModel Downloads { get; }
    public SettingsViewModel SettingsPage { get; }

    public ObservableCollection<NavItemViewModel> TopNavItems { get; }
    public ObservableCollection<NavItemViewModel> MoreNavItems { get; }
    public ObservableCollection<AppNotification> Notifications => _notifications.Notifications;

    [ObservableProperty] private PageViewModelBase? _currentPage;
    [ObservableProperty] private bool _isReady;
    [ObservableProperty] private bool _isCheckingUpdate;
    [ObservableProperty] private bool _isUpdatingApp;
    [ObservableProperty] private int _updateDownloadPercent;
    [ObservableProperty] private AppUpdateInfo? _availableUpdate;

    public bool IsHome => ReferenceEquals(CurrentPage, Home);
    public bool ShowPageHeader => !IsHome;
    public Account? ActiveAccount => _appState.ActiveAccount;
    public string ActiveAccountName => _appState.ActiveAccount?.Username ?? Loc.T("App.AddAccount");
    public string ActiveAccountTypeLabel => _appState.ActiveAccount?.TypeLabel ?? Loc.T("App.MicrosoftSignIn");
    public Installation? SelectedInstallation => _appState.SelectedInstallation;
    public bool HasActiveAccount => _appState.ActiveAccount is not null;
    public bool HasSelectedInstallation => _appState.SelectedInstallation is not null;
    public bool HasInstallations => _appState.Installations.Count > 0;
    public int InstallationCount => _appState.Installations.Count;
    public string InstallationCountLabel => Loc.P("Installations.Count", _appState.Installations.Count);
    public string AccountCountLabel => Loc.P("App.AccountCount", _appState.Accounts.Count);
    public string AppVersion => _updater.CurrentVersionDisplay;
    public bool HasAppUpdate => AvailableUpdate?.HasUpdate == true;
    public string AppUpdateButtonText => IsUpdatingApp
        ? (UpdateDownloadPercent > 0 ? $"{Loc.T("App.UpdateDownloading")} {UpdateDownloadPercent}%" : Loc.T("App.UpdateDownloading"))
        : IsCheckingUpdate
            ? Loc.T("App.UpdateChecking")
            : HasAppUpdate
                ? Loc.F("App.UpdateAvailable", AvailableUpdate!.LatestVersion)
                : _updater.CurrentVersionDisplay;
    public string AppUpdateButtonTip => HasAppUpdate
        ? Loc.F("App.UpdateAvailableTip", AvailableUpdate!.LatestVersion)
        : Loc.F("App.UpdateCheckTip", _updater.CurrentVersionDisplay);

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (IsReady) return;
        IsBusy = true;
        BusyMessage = L("App.WarmingUp");
        try
        {
            await _settings.LoadAsync(cancellationToken);
            _theme.Apply(_settings.Settings);
            await _appState.InitializeAsync(cancellationToken);
            RaiseStateProperties();
            await NavigateToAsync("home", cancellationToken);
            IsReady = true;
            _ = CheckForUpdatesAsync(silent: true);

            if (!HasActiveAccount)
                _notifications.Show(L("App.WelcomeTitle"), L("App.WelcomeMessage"), NotificationKind.Info);
            else if (!HasInstallations)
                _notifications.Show(L("App.NoInstallationTitle"), L("App.NoInstallationMessage"), NotificationKind.Info);
        }
        catch (Exception ex)
        {
            _logger.Error("Launcher initialization failed.", ex, "Startup");
            _notifications.Error(L("App.StartupProblem"), ex.Message);
        }
        finally
        {
            IsBusy = false;
            IsReady = true;
            BusyMessage = null;
        }
    }

    public async Task NavigateToAsync(string key, CancellationToken cancellationToken = default)
    {
        var item = TopNavItems.Concat(MoreNavItems)
            .FirstOrDefault(n => n.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (item is null || !item.IsEnabled) return;
        CurrentPage = item.Page;
        foreach (var nav in TopNavItems.Concat(MoreNavItems))
            nav.IsActive = ReferenceEquals(nav, item);
        try
        {
            await item.Page.OnNavigatedToAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.Error($"Navigation to '{key}' failed.", ex, "Navigation");
            _notifications.Error(L("App.PageFailedTitle"), ex.Message);
        }
    }

    partial void OnCurrentPageChanged(PageViewModelBase? value)
    {
        OnPropertyChanged(nameof(IsHome));
        OnPropertyChanged(nameof(ShowPageHeader));
    }

    [RelayCommand]
    private async Task SelectNavAsync(NavItemViewModel? item)
    {
        if (item is null) return;
        await NavigateToAsync(item.Key);
    }

    [RelayCommand]
    private void DismissNotification(AppNotification? notification)
    {
        if (notification is not null)
            _notifications.Dismiss(notification);
    }

    [RelayCommand]
    private Task OpenAccountsAsync() => NavigateToAsync("accounts");

    [RelayCommand]
    private Task OpenDownloadsAsync() => NavigateToAsync("downloads");

    [RelayCommand]
    private Task OpenInstallationsAsync() => NavigateToAsync("installations");

    [RelayCommand]
    private Task OpenSettingsAsync() => NavigateToAsync("settings");

    [RelayCommand]
    private Task OpenBrowseAsync() => NavigateToAsync("browse");

    [RelayCommand]
    private Task OpenVersionsAsync() => NavigateToAsync("versions");

    [RelayCommand]
    private Task OpenContentAsync() => NavigateToAsync("mods");

    [RelayCommand]
    private async Task HandleAppUpdateAsync()
    {
        if (IsUpdatingApp || IsCheckingUpdate) return;

        if (!HasAppUpdate)
        {
            await CheckForUpdatesAsync(silent: false);
            if (!HasAppUpdate)
                return;
        }

        var update = AvailableUpdate;
        if (update is null) return;

        var notesBlock = string.IsNullOrWhiteSpace(update.Notes) ? string.Empty : $"\n\n{update.Notes}";
        var confirmed = await _dialogs.ConfirmAsync(
            Loc.F("App.UpdateConfirmTitle", update.LatestVersion),
            Loc.F("App.UpdateConfirmBody", update.CurrentVersion, update.LatestVersion, notesBlock),
            Loc.T("App.UpdateConfirmButton"),
            Loc.T("Common.Cancel"));
        if (!confirmed) return;

        IsUpdatingApp = true;
        UpdateDownloadPercent = 0;
        try
        {
            var progress = new Progress<double>(ratio =>
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    UpdateDownloadPercent = (int)Math.Round(ratio * 100)));
            var result = await _updater.DownloadAndApplyAsync(update, progress);
            if (result.LaunchedInstaller)
            {
                if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                    desktop.Shutdown();
                return;
            }

            if (!string.IsNullOrWhiteSpace(result.FilePath))
            {
                _notifications.Success(
                    Loc.T("App.UpdateDownloadedTitle"),
                    Loc.F("App.UpdateDownloadedBody", Path.GetFileName(result.FilePath)));
            }
        }
        catch (Exception ex)
        {
            _logger.Warning($"Failed to apply launcher update: {ex.Message}", "Updater");
            _notifications.Error(Loc.T("App.UpdateFailedTitle"), ex.Message);
        }
        finally
        {
            IsUpdatingApp = false;
        }
    }

    private async Task CheckForUpdatesAsync(bool silent)
    {
        if (IsCheckingUpdate) return;
        IsCheckingUpdate = true;
        try
        {
            var info = await _updater.CheckForUpdatesAsync();
            AvailableUpdate = info;
            if (!silent)
            {
                if (info.HasUpdate)
                    _notifications.Info(Loc.T("App.UpdateFoundTitle"), Loc.F("App.UpdateFoundBody", info.LatestVersion));
                else
                    _notifications.Success(Loc.T("App.UpdateUpToDateTitle"), Loc.F("App.UpdateUpToDateBody", info.CurrentVersion));
            }
        }
        catch (Exception ex)
        {
            _logger.Debug($"Could not check for launcher updates: {ex.Message}", "Updater");
            if (!silent)
                _notifications.Warning(Loc.T("App.UpdateCheckFailedTitle"), ex.Message);
        }
        finally
        {
            IsCheckingUpdate = false;
        }
    }

    partial void OnIsCheckingUpdateChanged(bool value) => OnPropertyChanged(nameof(AppUpdateButtonText));

    partial void OnIsUpdatingAppChanged(bool value) => OnPropertyChanged(nameof(AppUpdateButtonText));

    partial void OnUpdateDownloadPercentChanged(int value) => OnPropertyChanged(nameof(AppUpdateButtonText));

    partial void OnAvailableUpdateChanged(AppUpdateInfo? value)
    {
        OnPropertyChanged(nameof(HasAppUpdate));
        OnPropertyChanged(nameof(AppUpdateButtonText));
        OnPropertyChanged(nameof(AppUpdateButtonTip));
    }

    public async Task SaveWindowStateAsync(double width, double height, bool maximized)
    {
        if (double.IsNaN(width) || double.IsNaN(height) || width < 600 || height < 400) return;
        _settings.Settings.WindowWidth = width;
        _settings.Settings.WindowHeight = height;
        _settings.Settings.WindowMaximized = maximized;
        await _settings.SaveAsync();
    }

    public (double Width, double Height, bool Maximized) GetWindowState()
        => (_settings.Settings.WindowWidth, _settings.Settings.WindowHeight, _settings.Settings.WindowMaximized);

    private NavItemViewModel CreateNav(string key, string titleKey, string iconKey, PageViewModelBase page,
        bool isEnabled = true)
    {
        NavItemViewModel? item = null;
        item = new NavItemViewModel(key, titleKey, iconKey, page, new AsyncRelayCommand(() => SelectNavAsync(item)))
        {
            IsEnabled = isEnabled
        };
        return item;
    }

    private void RaiseStateProperties()
    {
        OnPropertyChanged(nameof(ActiveAccount));
        OnPropertyChanged(nameof(ActiveAccountName));
        OnPropertyChanged(nameof(ActiveAccountTypeLabel));
        OnPropertyChanged(nameof(SelectedInstallation));
        OnPropertyChanged(nameof(HasActiveAccount));
        OnPropertyChanged(nameof(HasSelectedInstallation));
        OnPropertyChanged(nameof(HasInstallations));
        OnPropertyChanged(nameof(InstallationCount));
        OnPropertyChanged(nameof(InstallationCountLabel));
    }
}
