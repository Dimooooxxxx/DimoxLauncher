using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Services;
using DimoxLauncher.Utilities;

namespace DimoxLauncher.ViewModels;

public sealed partial class LobbyMemberSlotViewModel : ObservableObject
{
    [ObservableProperty] private string _displayName = string.Empty;
    [ObservableProperty] private string _roleLabel = string.Empty;
    [ObservableProperty] private bool _isOccupied;
    [ObservableProperty] private bool _isHost;
    [ObservableProperty] private byte[]? _skinBytes;
    [ObservableProperty] private byte[]? _capeBytes;
    [ObservableProperty] private bool _showCape;
    [ObservableProperty] private SkinModel _skinModel = SkinModel.Classic;
}

/// <summary>
/// Pure local-network Co-op dialog (Porthole style) with an interactive 3D Lobby on the Host tab
/// and strict self-port join protection on the Join tab.
/// </summary>
public sealed partial class CoopViewModel : ViewModelBase, IDisposable
{
    private const int MaxLobbySlots = 4;

    private readonly AppState _appState;
    private readonly CoopService _coop;
    private readonly SkinService _skins;
    private readonly MicrosoftAuthService _auth;
    private readonly InstallationsViewModel _installations;
    private readonly NotificationService _notifications;
    private readonly IAppLogger _logger;
    private readonly Dictionary<string, (byte[] Bytes, SkinModel Model)> _playerSkinCache = new(StringComparer.OrdinalIgnoreCase);

    private byte[]? _hostSkinBytes;
    private byte[]? _hostCapeBytes;
    private SkinModel _hostSkinModel = SkinModel.Classic;
    private bool _hostSkinLoaded;

    [ObservableProperty] private bool _isHostTab = true;
    [ObservableProperty] private string _hostPortInput = "25565";
    [ObservableProperty] private bool _autoOpenOnLan = true;
    [ObservableProperty] private bool _isHostGameRunning;
    [ObservableProperty] private int? _detectedLanPort;

    [ObservableProperty] private bool _isHostTunnelActive;
    [ObservableProperty] private string _hostMappingSummary = string.Empty;
    [ObservableProperty] private string? _hostTunnelError;
    [ObservableProperty] private string _generatedInviteCode = string.Empty;
    [ObservableProperty] private string? _hostStatusMessage;
    [ObservableProperty] private string _lobbyPlayerCountLabel = string.Empty;

    [ObservableProperty] private string _joinCodeInput = string.Empty;
    [ObservableProperty] private string _clientLocalPortInput = "25565";
    [ObservableProperty] private CoopInviteInfo? _parsedInvite;
    [ObservableProperty] private string? _joinParseError;
    [ObservableProperty] private bool _isOwnPortBlocked;
    [ObservableProperty] private string _parsedTargetBuildHint = string.Empty;
    [ObservableProperty] private string? _joinStatusMessage;

    [ObservableProperty] private bool _isClientBridgeActive;
    [ObservableProperty] private string _clientLocalAddress = string.Empty;
    [ObservableProperty] private string _clientBridgeSummary = string.Empty;
    [ObservableProperty] private string _clientBridgeStats = string.Empty;

    public CoopViewModel(
        AppState appState,
        CoopService coop,
        SkinService skins,
        MicrosoftAuthService auth,
        InstallationsViewModel installations,
        NotificationService notifications,
        IAppLogger logger)
    {
        _appState = appState;
        _coop = coop;
        _skins = skins;
        _auth = auth;
        _installations = installations;
        _notifications = notifications;
        _logger = logger;

        for (var i = 0; i < MaxLobbySlots; i++)
            LobbySlots.Add(new LobbyMemberSlotViewModel());

        _autoOpenOnLan = _coop.AutoOpenOnLan;

        _coop.LiveSessionChanged += OnLiveSessionChanged;
        SyncLiveState();
        _ = LoadHostSkinAsync();
    }

    public event Action? RequestClose;

    public ObservableCollection<LobbyMemberSlotViewModel> LobbySlots { get; } = new();

    public bool IsJoinTab => !IsHostTab;
    public bool HasActiveAccount => _appState.ActiveAccount is not null;

    public bool HasHostTunnelError => !string.IsNullOrWhiteSpace(HostTunnelError);
    public bool HasGeneratedCode => !string.IsNullOrWhiteSpace(GeneratedInviteCode);
    public bool CanStartHostTunnel => !IsBusy && TryParsePort(HostPortInput, out _);

    public string LobbyHeaderTitle => _appState.ActiveAccount?.Username is { Length: > 0 } name
        ? Loc.F("Coop.Lobby.RoomOf", name)
        : Loc.T("Coop.Lobby.ActiveBadge");

    public string HostLiveBanner => IsHostTunnelActive
        ? HostMappingSummary
        : DetectedLanPort is { } port
            ? Loc.F("Coop.Host.LanPortDetected", port)
            : IsHostGameRunning
                ? Loc.T("Coop.Host.WaitingForLan")
                : Loc.T("Coop.Host.IdleHint");

    public bool HasParsedInvite => ParsedInvite is not null;
    public bool HasJoinError => !string.IsNullOrWhiteSpace(JoinParseError);
    public bool CanToggleClientBridge => !IsBusy && (IsClientBridgeActive || (ParsedInvite is not null && !IsOwnPortBlocked));
    public bool CanJoinWorld => !IsBusy && ParsedInvite is not null && !IsOwnPortBlocked && HasActiveAccount && _appState.Installations.Count > 0;
    public bool ShowParsedBuildMeta => ParsedInvite is { HasBuildMetadata: true };

    public string ClientBridgeButtonText => IsClientBridgeActive
        ? Loc.T("Coop.Join.StopBridge")
        : Loc.T("Coop.Join.StartBridge");

    public string ParsedHostLabel => ParsedInvite is { IsRawAddress: false } inv
        ? Loc.F("Coop.Join.FromHost", inv.HostName)
        : Loc.T("Coop.Join.DirectAddress");

    public string ParsedBuildTitle => ParsedInvite is { HasBuildMetadata: true } inv
        ? inv.BuildName
        : ParsedInvite?.Address ?? string.Empty;

    public string ParsedVersionLabel => ParsedInvite?.VersionSummary ?? string.Empty;

    public string ParsedContentLabel => ParsedInvite is null || !ParsedInvite.HasBuildMetadata
        ? string.Empty
        : ParsedInvite.TotalContentCount == 0
            ? Loc.T("Coop.Join.NoMods")
            : Loc.F("Coop.Join.ModsCount", ParsedInvite.ModCount, ParsedInvite.PackCount);

    [RelayCommand]
    private void SelectHostTab()
    {
        IsHostTab = true;
        OnPropertyChanged(nameof(IsJoinTab));
    }

    [RelayCommand]
    private void SelectJoinTab()
    {
        IsHostTab = false;
        OnPropertyChanged(nameof(IsJoinTab));
        ValidateJoinInput();
    }

    [RelayCommand]
    private async Task OpenHostPortAsync()
    {
        if (IsBusy) return;
        if (!TryParsePort(HostPortInput, out var port))
        {
            HostTunnelError = Loc.T("Coop.Error.InvalidPort");
            OnPropertyChanged(nameof(HasHostTunnelError));
            return;
        }

        IsBusy = true;
        HostTunnelError = null;
        HostStatusMessage = Loc.F("Coop.Host.OpeningPort", port);
        OnPropertyChanged(nameof(HasHostTunnelError));
        OnPropertyChanged(nameof(CanStartHostTunnel));
        try
        {
            var snap = await _coop.OpenHostPortAsync(port);
            HostStatusMessage = null;
            if (snap.IsActive && !string.IsNullOrWhiteSpace(snap.PublicEndpoint))
            {
                _notifications.Success(Loc.T("Coop.TunnelOpened.Title"),
                    Loc.F("Coop.TunnelOpened.Body", port, snap.PublicEndpoint));
            }
            SyncLiveState();
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not open host port {port}: {ex.Message}", "Coop");
            HostTunnelError = ex.Message;
            HostStatusMessage = null;
            OnPropertyChanged(nameof(HasHostTunnelError));
            _notifications.Error(Loc.T("Coop.TunnelFailed.Title"), ex.Message);
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(CanStartHostTunnel));
        }
    }

    [RelayCommand]
    private async Task StopHostPortAsync()
    {
        await _coop.StopHostPortAsync();
        HostStatusMessage = null;
        SyncLiveState();
    }

    [RelayCommand]
    private async Task CopyInviteCodeAsync()
    {
        if (string.IsNullOrWhiteSpace(GeneratedInviteCode)) return;
        await CopyToClipboardAsync(GeneratedInviteCode, L("Coop.Copied.Title"), L("Coop.Copied.Body"));
    }

    [RelayCommand]
    private async Task CopyClientLocalAddressAsync()
    {
        if (string.IsNullOrWhiteSpace(ClientLocalAddress)) return;
        await CopyToClipboardAsync(ClientLocalAddress, L("Coop.Join.LocalAddressCopiedTitle"),
            Loc.F("Coop.Join.LocalAddressCopiedBody", ClientLocalAddress));
    }

    [RelayCommand]
    private async Task PasteCodeAsync()
    {
        try
        {
            var topLevel = GetMainWindow();
            if (topLevel?.Clipboard is null) return;
#pragma warning disable CS0618
            var text = await topLevel.Clipboard.GetTextAsync();
#pragma warning restore CS0618
            if (!string.IsNullOrWhiteSpace(text))
                JoinCodeInput = text.Trim();
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not read clipboard: {ex.Message}", "Coop");
        }
    }

    [RelayCommand]
    private async Task ToggleClientBridgeAsync()
    {
        if (IsBusy) return;
        if (IsClientBridgeActive)
        {
            await _coop.StopClientBridgeAsync();
            SyncLiveState();
            return;
        }

        if (ParsedInvite is null) return;
        var preferredPort = TryParsePort(ClientLocalPortInput, out var parsed) ? parsed : 25565;
        if (_coop.IsOwnPort(ParsedInvite.Address, preferredPort))
        {
            IsOwnPortBlocked = true;
            JoinParseError = Loc.T("Coop.Error.CannotJoinOwnPort");
            RaiseJoinProperties();
            _notifications.Warning(L("Coop.JoinFailed.Title"), JoinParseError);
            return;
        }

        IsBusy = true;
        try
        {
            var snap = await _coop.StartClientBridgeAsync(ParsedInvite, preferredPort);
            SyncLiveState();
            _notifications.Success(L("Coop.BridgeStarted.Title"),
                Loc.F("Coop.BridgeStarted.Body", $"127.0.0.1:{snap.LocalPort}"));
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not start local Porthole bridge: {ex.Message}", "Coop");
            _notifications.Error(L("Coop.JoinFailed.Title"), ex.Message);
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(CanToggleClientBridge));
            OnPropertyChanged(nameof(CanJoinWorld));
        }
    }

    [RelayCommand]
    private async Task JoinWorldAsync()
    {
        if (IsBusy || ParsedInvite is null) return;
        if (!HasActiveAccount)
        {
            _notifications.Warning(L("Installations.SignInRequiredTitle"), L("Installations.SignInRequiredBody"));
            return;
        }

        var invite = ParsedInvite;
        var preferredPort = TryParsePort(ClientLocalPortInput, out var parsed) ? parsed : 25565;
        if (_coop.IsOwnPort(invite.Address, preferredPort))
        {
            IsOwnPortBlocked = true;
            JoinParseError = Loc.T("Coop.Error.CannotJoinOwnPort");
            RaiseJoinProperties();
            _notifications.Warning(L("Coop.JoinFailed.Title"), JoinParseError);
            return;
        }

        IsBusy = true;
        JoinStatusMessage = L("Coop.Join.StartingBridge");
        OnPropertyChanged(nameof(CanJoinWorld));
        OnPropertyChanged(nameof(CanToggleClientBridge));
        try
        {
            var bridge = await _coop.StartClientBridgeAsync(invite, preferredPort);
            var localTarget = $"127.0.0.1:{bridge.LocalPort}";
            SyncLiveState();

            JoinStatusMessage = L("Coop.Join.Preparing");
            var progress = new Progress<string>(msg => Dispatcher.UIThread.Post(() => JoinStatusMessage = msg));
            var sync = await _coop.PrepareAndSyncForInviteAsync(invite, progress);

            if (sync.Warnings.Count > 0)
            {
                _notifications.Warning(L("Coop.SyncWarnings.Title"),
                    Loc.F("Coop.SyncWarnings.Body", sync.Warnings.Count));
            }
            else if (sync.InstalledCount > 0)
            {
                _notifications.Success(L("Coop.Synced.Title"),
                    Loc.F("Coop.Synced.Body", sync.InstalledCount));
            }

            JoinStatusMessage = Loc.F("Coop.Join.LaunchingInto", localTarget);
            var launched = await _installations.LaunchForCoopAsync(sync.Installation, localTarget);
            if (launched)
                RequestClose?.Invoke();
        }
        catch (Exception ex)
        {
            _logger.Error("Co-op join failed.", ex, "Coop");
            JoinStatusMessage = ex.Message;
            _notifications.Error(L("Coop.JoinFailed.Title"), ex.Message);
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(CanJoinWorld));
            OnPropertyChanged(nameof(CanToggleClientBridge));
        }
    }

    partial void OnHostPortInputChanged(string value) => OnPropertyChanged(nameof(CanStartHostTunnel));

    partial void OnAutoOpenOnLanChanged(bool value) => _coop.AutoOpenOnLan = value;

    partial void OnJoinCodeInputChanged(string value) => ValidateJoinInput();

    partial void OnClientLocalPortInputChanged(string value) => ValidateJoinInput();

    private void ValidateJoinInput()
    {
        if (string.IsNullOrWhiteSpace(JoinCodeInput))
        {
            ParsedInvite = null;
            JoinParseError = null;
            IsOwnPortBlocked = false;
            ParsedTargetBuildHint = string.Empty;
            RaiseJoinProperties();
            return;
        }

        if (_coop.TryParseInvite(JoinCodeInput, out var invite, out var error) && invite is not null)
        {
            ParsedInvite = invite;
            var preferredPort = TryParsePort(ClientLocalPortInput, out var parsed) ? parsed : 25565;
            if (_coop.IsOwnPort(invite.Address, preferredPort))
            {
                IsOwnPortBlocked = true;
                JoinParseError = Loc.T("Coop.Error.CannotJoinOwnPort");
            }
            else
            {
                IsOwnPortBlocked = false;
                JoinParseError = null;
            }

            var existing = _coop.FindMatchingInstallation(invite);
            ParsedTargetBuildHint = existing is not null
                ? Loc.F("Coop.Join.WillReuseBuild", existing.Name)
                : !invite.HasBuildMetadata
                    ? Loc.T("Coop.Error.NoLocalBuild")
                    : Loc.F("Coop.Join.WillCreateBuild", invite.BuildName);
        }
        else
        {
            ParsedInvite = null;
            IsOwnPortBlocked = false;
            JoinParseError = error;
            ParsedTargetBuildHint = string.Empty;
        }

        RaiseJoinProperties();
    }

    private void OnLiveSessionChanged() => Dispatcher.UIThread.Post(SyncLiveState);

    private void SyncLiveState()
    {
        var running = _coop.RunningInstallation;
        IsHostGameRunning = running is not null;
        DetectedLanPort = _coop.DetectedLanPort;
        if (DetectedLanPort is { } lanPort && !IsHostTunnelActive)
            HostPortInput = lanPort.ToString();

        var host = _coop.HostTunnel;
        IsHostTunnelActive = host.IsActive;
        HostTunnelError = host.Error;
        HostMappingSummary = host.IsActive && !string.IsNullOrWhiteSpace(host.PublicEndpoint)
            ? $"127.0.0.1:{host.LocalPort}  →  {host.PublicEndpoint}"
            : string.Empty;

        var client = _coop.ClientBridge;
        IsClientBridgeActive = client.IsActive;
        ClientLocalAddress = client.IsActive ? $"127.0.0.1:{client.LocalPort}" : string.Empty;
        ClientBridgeSummary = client.IsActive && !string.IsNullOrWhiteSpace(client.RemoteEndpoint)
            ? $"127.0.0.1:{client.LocalPort}  →  {client.RemoteEndpoint}"
            : string.Empty;
        ClientBridgeStats = client.IsActive
            ? Loc.F("Coop.Stats.Format", client.ActiveConnections, client.TotalConnections, Format.Bytes(client.BytesTransferred))
            : string.Empty;

        SyncLobbySlots();
        ValidateJoinInput();

        OnPropertyChanged(nameof(HostLiveBanner));
        OnPropertyChanged(nameof(LobbyHeaderTitle));
        OnPropertyChanged(nameof(HasHostTunnelError));
        OnPropertyChanged(nameof(CanStartHostTunnel));
        OnPropertyChanged(nameof(CanToggleClientBridge));
        OnPropertyChanged(nameof(ClientBridgeButtonText));
        _ = RebuildInviteCodeAsync();
    }

    private void SyncLobbySlots()
    {
        var hostName = _appState.ActiveAccount?.Username ?? Loc.T("Coop.Lobby.HostRole");
        var connected = _coop.ConnectedPlayers;

        var hostSlot = LobbySlots[0];
        hostSlot.DisplayName = hostName;
        hostSlot.RoleLabel = Loc.T("Coop.Lobby.HostRole");
        hostSlot.IsOccupied = true;
        hostSlot.IsHost = true;
        if (_hostSkinLoaded)
        {
            hostSlot.SkinBytes = _hostSkinBytes;
            hostSlot.CapeBytes = _hostCapeBytes;
            hostSlot.ShowCape = _hostCapeBytes is { Length: > 0 };
            hostSlot.SkinModel = _hostSkinModel;
        }

        var totalPlayers = 1;
        for (var i = 1; i < MaxLobbySlots; i++)
        {
            var slot = LobbySlots[i];
            var friendIndex = i - 1;
            if (friendIndex < connected.Count)
            {
                var friendName = connected[friendIndex];
                totalPlayers++;
                slot.DisplayName = friendName;
                slot.RoleLabel = Loc.T("Coop.Lobby.PlayerRole");
                slot.IsOccupied = true;
                slot.IsHost = false;
                slot.CapeBytes = null;
                slot.ShowCape = false;

                if (_playerSkinCache.TryGetValue(friendName, out var cached))
                {
                    slot.SkinBytes = cached.Bytes;
                    slot.SkinModel = cached.Model;
                }
                else
                {
                    _ = LoadFriendSlotSkinAsync(slot, friendName);
                }
            }
            else
            {
                slot.DisplayName = Loc.T("Coop.Lobby.WaitingSlot");
                slot.RoleLabel = Loc.T("Coop.Lobby.OpenSlot");
                slot.IsOccupied = false;
                slot.IsHost = false;
                slot.SkinBytes = null;
                slot.CapeBytes = null;
                slot.ShowCape = false;
            }
        }

        LobbyPlayerCountLabel = Loc.F("Coop.Lobby.PlayerCount", totalPlayers, MaxLobbySlots);
    }

    private async Task LoadHostSkinAsync()
    {
        try
        {
            var account = _appState.ActiveAccount;
            var (bytes, model, _) = await _skins.GetSkinAsync(account).ConfigureAwait(false);
            byte[]? capeBytes = null;
            if (account is { IsMicrosoft: true, HasMicrosoftSession: true })
            {
                try
                {
                    var capes = await _auth.GetCapesAsync(account).ConfigureAwait(false);
                    var activeUrl = capes.FirstOrDefault(c => c.IsActive)?.Url ?? account.CapeUrl;
                    capeBytes = await _skins.GetCapeBytesAsync(activeUrl).ConfigureAwait(false);
                }
                catch
                {
                }
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _hostSkinBytes = bytes;
                _hostCapeBytes = capeBytes;
                _hostSkinModel = model;
                _hostSkinLoaded = true;
                SyncLobbySlots();
            });
        }
        catch
        {
        }
    }

    private async Task LoadFriendSlotSkinAsync(LobbyMemberSlotViewModel slot, string username)
    {
        try
        {
            var (bytes, model) = await _coop.FetchPlayerSkinAsync(username).ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _playerSkinCache[username] = (bytes, model);
                if (slot.IsOccupied && string.Equals(slot.DisplayName, username, StringComparison.OrdinalIgnoreCase))
                {
                    slot.SkinBytes = bytes;
                    slot.SkinModel = model;
                }
            });
        }
        catch
        {
        }
    }

    private async Task RebuildInviteCodeAsync()
    {
        var host = _coop.HostTunnel;
        if (!host.IsActive || string.IsNullOrWhiteSpace(host.PublicEndpoint))
        {
            GeneratedInviteCode = string.Empty;
            OnPropertyChanged(nameof(HasGeneratedCode));
            return;
        }

        try
        {
            var code = await _coop.CreateInviteCodeAsync(
                host.PublicEndpoint,
                _appState.ActiveAccount?.Username,
                _coop.RunningInstallation);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                GeneratedInviteCode = code;
                OnPropertyChanged(nameof(HasGeneratedCode));
            });
        }
        catch
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                GeneratedInviteCode = string.Empty;
                OnPropertyChanged(nameof(HasGeneratedCode));
            });
        }
    }

    private void RaiseJoinProperties()
    {
        OnPropertyChanged(nameof(HasParsedInvite));
        OnPropertyChanged(nameof(HasJoinError));
        OnPropertyChanged(nameof(CanJoinWorld));
        OnPropertyChanged(nameof(CanToggleClientBridge));
        OnPropertyChanged(nameof(ShowParsedBuildMeta));
        OnPropertyChanged(nameof(ParsedHostLabel));
        OnPropertyChanged(nameof(ParsedBuildTitle));
        OnPropertyChanged(nameof(ParsedVersionLabel));
        OnPropertyChanged(nameof(ParsedContentLabel));
    }

    private async Task CopyToClipboardAsync(string text, string title, string body)
    {
        try
        {
            var topLevel = GetMainWindow();
            if (topLevel?.Clipboard is not null)
            {
                await topLevel.Clipboard.SetTextAsync(text);
                _notifications.Success(title, body);
            }
        }
        catch (Exception ex)
        {
            _logger.Warning($"Clipboard copy failed: {ex.Message}", "Coop");
        }
    }

    private static bool TryParsePort(string? raw, out int port)
        => int.TryParse(raw?.Trim(), out port) && port is >= 1 and <= 65535;

    private static Avalonia.Controls.Window? GetMainWindow()
        => Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow
            : null;

    public void Dispose()
    {
        _coop.LiveSessionChanged -= OnLiveSessionChanged;
    }
}
