using System.Collections.ObjectModel;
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
    private readonly IAppLogger _logger;

    public MainWindowViewModel(
        AppState appState,
        SettingsService settings,
        ThemeService theme,
        NotificationService notifications,
        IAppLogger logger,
        HomeViewModel home,
        FriendsViewModel friends,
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
        _logger = logger;

        Home = home;
        Friends = friends;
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
            CreateNav("friends", "Nav.Friends", "IconUsers", friends, isEnabled: false),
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
        };
    }

    public HomeViewModel Home { get; }
    public FriendsViewModel Friends { get; }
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
    public string AppVersion => "v1.0.0";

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
    private Task OpenFriendsAsync() => NavigateToAsync("friends");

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
