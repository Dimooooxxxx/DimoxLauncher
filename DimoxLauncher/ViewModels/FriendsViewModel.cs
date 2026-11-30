using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Services;
using DimoxLauncher.Services.Minecraft;

namespace DimoxLauncher.ViewModels;

public sealed partial class FriendItemViewModel : ObservableObject
{
    public FriendItemViewModel(FriendProfile profile) => Profile = profile;

    public FriendProfile Profile { get; private set; }
    public string MinecraftUuid => Profile.MinecraftUuid;
    public string Username => Profile.Username;
    public string Note => Profile.Note;
    public bool HasNote => !string.IsNullOrWhiteSpace(Profile.Note);
    public string? PreferredServer => Profile.PreferredServer;
    public bool HasServer => !string.IsNullOrWhiteSpace(Profile.PreferredServer);

    [ObservableProperty] private Bitmap? _avatar;
    [ObservableProperty] private bool _isRefreshing;

    public void Update(FriendProfile updated)
    {
        Profile = updated;
        OnPropertyChanged(nameof(MinecraftUuid));
        OnPropertyChanged(nameof(Username));
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(HasNote));
        OnPropertyChanged(nameof(PreferredServer));
        OnPropertyChanged(nameof(HasServer));
    }
}

/// <summary>
/// Friends workspace backed by Minecraft UUID profiles stored locally in SQLite and
/// real Minecraft LAN/VPN world discovery. Adding and managing friends requires an active account.
/// </summary>
public partial class FriendsViewModel : PageViewModelBase
{
    private readonly AppState _appState;
    private readonly FriendsService _friendsService;
    private readonly ServerListService _servers;
    private readonly NotificationService _notifications;
    private readonly DialogService _dialogs;
    private readonly IAppLogger _logger;
    private readonly LocalizationService _localization;
    private bool _loaded;
    private bool _hasNavigated;

    [ObservableProperty] private string _friendQuery = string.Empty;
    [ObservableProperty] private string _friendNote = string.Empty;
    [ObservableProperty] private string _friendServer = string.Empty;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private bool _isScanningLan;

    public FriendsViewModel(AppState appState, FriendsService friendsService, ServerListService servers,
        NotificationService notifications, DialogService dialogs, IAppLogger logger)
        : base("Nav.Friends", "Page.Friends.Subtitle")
    {
        _appState = appState;
        _friendsService = friendsService;
        _servers = servers;
        _notifications = notifications;
        _dialogs = dialogs;
        _logger = logger;
        _localization = LocalizationService.Instance;

        _appState.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppState.ActiveAccount) or nameof(AppState.SelectedInstallation))
                RaiseAccountProperties();
        };
        _appState.SelectionChanged += (_, _) => RaiseAccountProperties();
        _localization.LanguageChanged += (_, _) => RaiseAccountProperties();

        Friends.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasFriends));
            OnPropertyChanged(nameof(HasNoFriends));
        };
        LanWorlds.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasLanWorlds));
            OnPropertyChanged(nameof(HasNoLanWorlds));
        };

        RaiseAccountProperties();
    }

    public ObservableCollection<FriendItemViewModel> Friends { get; } = new();
    public ObservableCollection<DiscoveredLanWorld> LanWorlds { get; } = new();

    public bool HasActiveAccount => _appState.ActiveAccount is not null;
    public bool IsSignedIn => HasActiveAccount;
    public bool ShowSignIn => !HasActiveAccount;
    public bool HasMicrosoftAccount => _appState.ActiveAccount?.HasMicrosoftSession == true;
    public bool HasOfflineAccount => _appState.ActiveAccount is { IsOffline: true };
    public string AccountName => _appState.ActiveAccount?.Username ?? Loc.T("Friends.NoAccount");
    public string AccountUuid => _appState.ActiveAccount?.EffectiveUuid ?? string.Empty;
    public bool HasAccountUuid => !string.IsNullOrWhiteSpace(AccountUuid);
    public string AccountUuidHint => HasAccountUuid
        ? Loc.F("Friends.MyUuidLabel", AccountUuid)
        : Loc.T("Friends.SignInHint");

    public bool HasFriends => Friends.Count > 0;
    public bool HasNoFriends => Friends.Count == 0 && !IsBusy;
    public bool HasLanWorlds => LanWorlds.Count > 0;
    public bool HasNoLanWorlds => LanWorlds.Count == 0 && !IsScanningLan;
    public bool CanAddFriend => IsSignedIn && !IsBusy && !string.IsNullOrWhiteSpace(FriendQuery);
    public bool CanAddServerToBuild => _appState.SelectedInstallation is not null;
    public string SelectedBuildLabel => _appState.SelectedInstallation is { } inst
        ? Loc.F("Friends.Lan.TargetBuild", inst.Name)
        : Loc.T("Friends.Lan.NoBuild");

    public override async Task OnNavigatedToAsync(CancellationToken cancellationToken = default)
    {
        _hasNavigated = true;
        RaiseAccountProperties();
        if (!IsSignedIn) return;
        if (!_loaded)
        {
            _loaded = true;
            await LoadFriendsAsync(cancellationToken);
            _ = ScanLanAsync();
        }
    }

    [RelayCommand]
    private async Task AddFriendAsync()
    {
        if (!IsSignedIn)
        {
            _notifications.Warning(Loc.T("Friends.Status.SignIn.Title"), Loc.T("Friends.SignInRequiredAction"));
            return;
        }
        if (IsBusy || string.IsNullOrWhiteSpace(FriendQuery)) return;

        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var profile = await _friendsService.AddByNameOrUuidAsync(FriendQuery, FriendNote, FriendServer);
            if (!string.IsNullOrWhiteSpace(AccountUuid) &&
                string.Equals(profile.MinecraftUuid, AccountUuid, StringComparison.OrdinalIgnoreCase))
            {
                await _friendsService.RemoveAsync(profile.MinecraftUuid);
                ErrorMessage = Loc.T("Friends.Error.CannotAddSelf");
                return;
            }

            var existing = Friends.FirstOrDefault(f =>
                string.Equals(f.MinecraftUuid, profile.MinecraftUuid, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                existing.Update(profile);
                _ = LoadAvatarAsync(existing);
            }
            else
            {
                var item = new FriendItemViewModel(profile);
                Friends.Add(item);
                _ = LoadAvatarAsync(item);
            }

            FriendQuery = string.Empty;
            FriendNote = string.Empty;
            FriendServer = string.Empty;
            _notifications.Success(Loc.T("Friends.AddedTitle"),
                Loc.F("Friends.AddedBody", profile.Username, profile.MinecraftUuid));
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _logger.Warning($"Could not add friend '{FriendQuery}': {ex.Message}", "Friends");
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasNoFriends));
            OnPropertyChanged(nameof(CanAddFriend));
        }
    }

    [RelayCommand]
    private async Task RefreshFriendAsync(FriendItemViewModel? item)
    {
        if (!IsSignedIn || item is null || item.IsRefreshing) return;
        item.IsRefreshing = true;
        try
        {
            var updated = await _friendsService.RefreshProfileAsync(item.Profile);
            item.Update(updated);
            await LoadAvatarAsync(item);
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not refresh friend {item.Username}: {ex.Message}", "Friends");
            _notifications.Warning(Loc.T("Friends.RefreshFailedTitle"), ex.Message);
        }
        finally
        {
            item.IsRefreshing = false;
        }
    }

    [RelayCommand]
    private async Task RemoveFriendAsync(FriendItemViewModel? item)
    {
        if (!IsSignedIn || item is null || IsBusy) return;
        var confirmed = await _dialogs.ConfirmAsync(
            Loc.T("Friends.RemoveTitle"),
            Loc.F("Friends.RemoveBody", item.Username),
            Loc.T("Common.Delete"),
            Loc.T("Common.Cancel"),
            destructive: true);
        if (!confirmed) return;

        await _friendsService.RemoveAsync(item.MinecraftUuid);
        Friends.Remove(item);
    }

    [RelayCommand]
    private async Task CopyMyUuidAsync()
    {
        if (!HasAccountUuid) return;
        await CopyTextAsync(AccountUuid, Loc.T("Friends.CopiedUuid"));
    }

    [RelayCommand]
    private async Task CopyFriendUuidAsync(FriendItemViewModel? item)
    {
        if (item is null) return;
        await CopyTextAsync(item.MinecraftUuid, Loc.F("Friends.CopiedPlayerUuid", item.Username));
    }

    [RelayCommand]
    private async Task AddFriendServerAsync(FriendItemViewModel? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.PreferredServer)) return;
        await AddServerToSelectedBuildAsync(item.Username, item.PreferredServer);
    }

    [RelayCommand]
    private async Task ScanLanAsync()
    {
        if (!IsSignedIn || IsScanningLan) return;
        IsScanningLan = true;
        OnPropertyChanged(nameof(HasNoLanWorlds));
        try
        {
            var worlds = await _friendsService.ScanLanWorldsAsync(TimeSpan.FromSeconds(2.5));
            LanWorlds.Clear();
            foreach (var world in worlds)
                LanWorlds.Add(world);
        }
        finally
        {
            IsScanningLan = false;
            OnPropertyChanged(nameof(HasNoLanWorlds));
        }
    }

    [RelayCommand]
    private async Task CopyLanAddressAsync(DiscoveredLanWorld? world)
    {
        if (world is null) return;
        await CopyTextAsync(world.Address, Loc.F("Friends.Lan.CopiedAddress", world.Address));
    }

    [RelayCommand]
    private async Task AddLanToServersAsync(DiscoveredLanWorld? world)
    {
        if (world is null) return;
        await AddServerToSelectedBuildAsync(world.Motd, world.Address);
    }

    private async Task AddServerToSelectedBuildAsync(string name, string address)
    {
        var installation = _appState.SelectedInstallation;
        if (installation is null)
        {
            _notifications.Warning(Loc.T("Friends.Lan.NoBuildTitle"), Loc.T("Friends.Lan.NoBuild"));
            return;
        }

        try
        {
            var existing = await _servers.LoadAsync(installation);
            if (!existing.Any(s => string.Equals(s.Address, address, StringComparison.OrdinalIgnoreCase)))
            {
                existing.Add(new ServerEntry
                {
                    Name = string.IsNullOrWhiteSpace(name) ? Loc.T("Servers.Unknown") : name,
                    Address = address,
                    Description = Loc.T("Friends.ServerSavedDesc")
                });
                await _servers.SaveAsync(installation, existing);
            }

            _notifications.Success(Loc.T("Friends.ServerAddedTitle"),
                Loc.F("Friends.ServerAddedBody", address, installation.Name));
        }
        catch (Exception ex)
        {
            _notifications.Error(Loc.T("Friends.RefreshFailedTitle"), ex.Message);
        }
    }

    private async Task LoadFriendsAsync(CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        try
        {
            var list = await _friendsService.GetAllAsync(cancellationToken);
            Friends.Clear();
            foreach (var profile in list)
            {
                var item = new FriendItemViewModel(profile);
                Friends.Add(item);
                _ = LoadAvatarAsync(item);
            }
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not load friends: {ex.Message}", "Friends");
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasNoFriends));
        }
    }

    private async Task LoadAvatarAsync(FriendItemViewModel item)
    {
        try
        {
            var bytes = await _friendsService.GetAvatarPngAsync(item.Profile);
            if (bytes is not { Length: > 0 }) return;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                try
                {
                    var prev = item.Avatar;
                    item.Avatar = new Bitmap(new MemoryStream(bytes));
                    prev?.Dispose();
                }
                catch
                {
                }
            });
        }
        catch (Exception ex)
        {
            _logger.Debug($"Could not load friend avatar for {item.Username}: {ex.Message}", "Friends");
        }
    }

    private async Task CopyTextAsync(string text, string toastBody)
    {
        try
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow.Clipboard: { } clipboard })
            {
                await clipboard.SetTextAsync(text);
                _notifications.Info(Loc.T("Friends.Title"), toastBody);
            }
        }
        catch (Exception ex)
        {
            _logger.Debug($"Clipboard copy failed: {ex.Message}", "Friends");
        }
    }

    partial void OnFriendQueryChanged(string value) => OnPropertyChanged(nameof(CanAddFriend));

    private void RaiseAccountProperties()
    {
        OnPropertyChanged(nameof(HasActiveAccount));
        OnPropertyChanged(nameof(IsSignedIn));
        OnPropertyChanged(nameof(ShowSignIn));
        OnPropertyChanged(nameof(HasMicrosoftAccount));
        OnPropertyChanged(nameof(HasOfflineAccount));
        OnPropertyChanged(nameof(AccountName));
        OnPropertyChanged(nameof(AccountUuid));
        OnPropertyChanged(nameof(HasAccountUuid));
        OnPropertyChanged(nameof(AccountUuidHint));
        OnPropertyChanged(nameof(CanAddFriend));
        OnPropertyChanged(nameof(CanAddServerToBuild));
        OnPropertyChanged(nameof(SelectedBuildLabel));

        if (!IsSignedIn)
        {
            _loaded = false;
            Friends.Clear();
            LanWorlds.Clear();
        }
        else if (!_loaded && _hasNavigated)
        {
            _loaded = true;
            _ = LoadFriendsAsync();
            _ = ScanLanAsync();
        }
    }
}
