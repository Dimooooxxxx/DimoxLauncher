using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Services;

namespace DimoxLauncher.ViewModels;

/// <summary>
/// Main menu: the account-aware 3D skin panel on the left and the installation workspace
/// on the right. Launching, installing and editing cards reuses the installations workspace
/// so both screens always show the same state.
/// </summary>
public partial class HomeViewModel : PageViewModelBase
{
    private readonly AppState _appState;
    private readonly SkinService _skins;
    private readonly DialogService _dialogs;
    private readonly NotificationService _notifications;
    private readonly MicrosoftAuthService _auth;
    private readonly IAppLogger _logger;
    private CancellationTokenSource? _skinToken;

    [ObservableProperty] private byte[]? _skinBytes;
    [ObservableProperty] private byte[]? _capeBytes;
    [ObservableProperty] private bool _showCape;
    [ObservableProperty] private SkinModel _previewModel = SkinModel.Classic;
    [ObservableProperty] private bool _isLoadingSkin;
    [ObservableProperty] private string _skinLabel = string.Empty;
    [ObservableProperty] private bool _isFallbackSkin;

    public HomeViewModel(AppState appState, SkinService skins, DialogService dialogs,
        NotificationService notifications, MicrosoftAuthService auth, IAppLogger logger,
        InstallationsViewModel installations)
        : base("Nav.Home", "Page.Home.Subtitle")
    {
        _appState = appState;
        _skins = skins;
        _dialogs = dialogs;
        _notifications = notifications;
        _auth = auth;
        _logger = logger;
        Installations = installations;

        _appState.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppState.ActiveAccount))
            {
                RaiseAccountProperties();
                _ = RefreshSkinSafeAsync();
            }
        };
        _appState.Accounts.CollectionChanged += (_, _) =>
        {
            RaiseAccountProperties();
            _ = RefreshSkinSafeAsync();
        };
        Installations.AllCards.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasCards));
        LocalizationService.Instance.LanguageChanged += (_, _) => RaiseAccountProperties();
        RaiseAccountProperties();
    }

    public InstallationsViewModel Installations { get; }
    public ObservableCollection<InstallationCardViewModel> Cards => Installations.AllCards;
    public bool HasCards => Cards.Count > 0;

    public Account? ActiveAccount => _appState.ActiveAccount;
    public bool HasAnyAccounts => _appState.Accounts.Count > 0;
    public bool HasActiveAccount => _appState.ActiveAccount is not null;
    public bool IsMicrosoftAccount => _appState.ActiveAccount?.HasMicrosoftSession == true;
    public bool IsOfflineAccount => _appState.ActiveAccount is { IsOffline: true };
    public bool CanUseSkin => IsMicrosoftAccount;
    public bool ShowSignInHint => !HasAnyAccounts;
    public bool ShowChooseMicrosoftHint => HasAnyAccounts && !IsMicrosoftAccount && !IsOfflineAccount;
    public bool ShowOfflineHint => IsOfflineAccount;
    public bool ShowAccountReady => IsMicrosoftAccount;
    public string AccountName => _appState.ActiveAccount?.Username ?? Loc.T("Home.Account.NoAccount");
    public string AccountTypeLabel => _appState.ActiveAccount?.TypeLabel ?? Loc.T("Home.Account.NotSignedIn");
    public string AccountHint => ShowSignInHint
        ? Loc.T("Home.Account.SignIn")
        : ShowOfflineHint
            ? Loc.T("Home.Account.Offline")
            : ShowChooseMicrosoftHint
                ? Loc.T("Home.Account.ChooseMicrosoft")
                : Loc.T("Home.Account.MicrosoftReady");
    public string SkinButtonLabel => Loc.T("Home.Skin.Choose");
    public string LibraryButtonLabel => Loc.T("Home.Library.Open");

    /// <summary>True after a Microsoft account completed the full sign-in chain.</summary>
    public bool ShowSignInSuccess => IsMicrosoftAccount;
    /// <summary>True when no account is active; the left panel then invites a sign-in.</summary>
    public bool ShowGuestPrompt => !HasActiveAccount;
    public string ProfileChipLabel => ShowSignInSuccess
        ? Loc.T("Home.Success.Chip")
        : Loc.T("Home.Guest.Chip");
    public string GuestTitle => Loc.T("Home.Guest.Title");
    public string GuestBody => Loc.T("Home.Guest.Body");
    public string GuestSignInLabel => Loc.T("Home.Guest.SignIn");
    public string SuccessTitle => Loc.T("Home.Success.Title");
    public string SuccessBody => Loc.F("Home.Success.Body", AccountName);
    public string SuccessReadyLabel => Loc.T("Home.Success.Ready");
    public string AccountUuid => HasActiveAccount ? ActiveAccount!.UuidDisplay : string.Empty;
    public bool HasAccountUuid => HasActiveAccount && !string.IsNullOrWhiteSpace(AccountUuid) && AccountUuid != "—";

    public override async Task OnNavigatedToAsync(CancellationToken cancellationToken = default)
    {
        await Installations.ReloadAsync(cancellationToken);
        OnPropertyChanged(nameof(HasCards));
        await RefreshSkinSafeAsync(cancellationToken);
    }

    [RelayCommand]
    private async Task RefreshSkinAsync()
    {
        await RefreshSkinSafeAsync();
    }

    [RelayCommand]
    private async Task OpenSkinEditorAsync()
    {
        if (!CanUseSkin)
        {
            _notifications.Warning(Loc.T("Home.Skin.LockedTitle"), AccountHint);
            return;
        }

        var viewModel = new SkinEditorViewModel(_appState, _skins, _auth, _notifications, _dialogs, _logger);
        await _dialogs.ShowSkinEditorAsync(viewModel);
        await RefreshSkinSafeAsync();
    }

    [RelayCommand]
    private async Task OpenLobbyAsync()
    {
        if (!HasActiveAccount)
        {
            _notifications.Warning(Loc.T("Home.Lobby.NeedAccountTitle"), Loc.T("Home.Lobby.NeedAccountBody"));
            return;
        }

        _notifications.Info(Loc.T("Home.Lobby.Title"), Loc.T("Home.Lobby.Body"));
    }

    [RelayCommand]
    private Task CreateInstallationAsync() => Installations.OpenEditorAsync(null);

    [RelayCommand]
    private Task ImportDimoxAsync() => Installations.ImportCommand.ExecuteAsync(null);

    [RelayCommand]
    private Task ImportModpackAsync() => Installations.ImportModpackCommand.ExecuteAsync(null);

    [RelayCommand]
    private Task EditInstallationAsync(InstallationCardViewModel? card)
        => card is null ? Task.CompletedTask : Installations.OpenEditorAsync(card.Installation);

    [RelayCommand]
    private Task ExportInstallationAsync(InstallationCardViewModel? card)
        => card is null ? Task.CompletedTask : Installations.ExportCommand.ExecuteAsync(card);

    [RelayCommand]
    private Task SelectInstallationAsync(InstallationCardViewModel? card)
        => card is null ? Task.CompletedTask : Installations.SelectCardFromHomeAsync(card);

    [RelayCommand]
    private Task PrimaryActionAsync(InstallationCardViewModel? card)
        => card is null ? Task.CompletedTask : Installations.PrimaryActionForAsync(card);

    public async Task RefreshSkinSafeAsync(CancellationToken cancellationToken = default)
    {
        _skinToken?.Cancel();
        _skinToken?.Dispose();
        _skinToken = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _skinToken.Token;
        try
        {
            IsLoadingSkin = true;
            var account = _appState.ActiveAccount;
            var (bytes, model, fallback) = await _skins.GetSkinAsync(account, token);
            if (token.IsCancellationRequested) return;
            SkinBytes = bytes;
            PreviewModel = model;
            IsFallbackSkin = fallback;
            SkinLabel = fallback
                ? (account is null ? Loc.T("Home.Skin.DefaultLabel") : Loc.T("Home.Skin.BaseFallbackLabel"))
                : Loc.F("Home.Skin.AccountLabel", account?.Username ?? string.Empty);

            await RefreshCapeSafeAsync(account, token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not load the home skin preview: {ex.Message}", "Home");
            try
            {
                var fallback = await _skins.GetDefaultSkinAsync(SkinModel.Classic, cancellationToken);
                SkinBytes = fallback;
                CapeBytes = null;
                ShowCape = false;
                PreviewModel = SkinModel.Classic;
                IsFallbackSkin = true;
                SkinLabel = _appState.ActiveAccount is null
                    ? Loc.T("Home.Skin.DefaultLabel")
                    : Loc.T("Home.Skin.BaseFallbackLabel");
            }
            catch
            {
            }
        }
        finally
        {
            IsLoadingSkin = false;
        }
    }

    private async Task RefreshCapeSafeAsync(Account? account, CancellationToken cancellationToken)
    {
        if (account is null || !account.HasMicrosoftSession)
        {
            CapeBytes = null;
            ShowCape = false;
            return;
        }

        try
        {
            var capes = await _auth.GetCapesAsync(account, cancellationToken);
            if (cancellationToken.IsCancellationRequested) return;
            var activeUrl = capes.FirstOrDefault(c => c.IsActive)?.Url ?? account.CapeUrl;
            var bytes = await _skins.GetCapeBytesAsync(activeUrl, cancellationToken);
            if (cancellationToken.IsCancellationRequested) return;
            CapeBytes = bytes;
            ShowCape = bytes is { Length: > 0 };
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not load the home cape preview: {ex.Message}", "Home");
            CapeBytes = null;
            ShowCape = false;
        }
    }

    private void RaiseAccountProperties()
    {
        OnPropertyChanged(nameof(ActiveAccount));
        OnPropertyChanged(nameof(HasAnyAccounts));
        OnPropertyChanged(nameof(HasActiveAccount));
        OnPropertyChanged(nameof(IsMicrosoftAccount));
        OnPropertyChanged(nameof(IsOfflineAccount));
        OnPropertyChanged(nameof(CanUseSkin));
        OnPropertyChanged(nameof(ShowSignInHint));
        OnPropertyChanged(nameof(ShowChooseMicrosoftHint));
        OnPropertyChanged(nameof(ShowOfflineHint));
        OnPropertyChanged(nameof(ShowAccountReady));
        OnPropertyChanged(nameof(AccountName));
        OnPropertyChanged(nameof(AccountTypeLabel));
        OnPropertyChanged(nameof(AccountHint));
        OnPropertyChanged(nameof(ShowSignInSuccess));
        OnPropertyChanged(nameof(ShowGuestPrompt));
        OnPropertyChanged(nameof(ProfileChipLabel));
        OnPropertyChanged(nameof(GuestTitle));
        OnPropertyChanged(nameof(GuestBody));
        OnPropertyChanged(nameof(GuestSignInLabel));
        OnPropertyChanged(nameof(SuccessTitle));
        OnPropertyChanged(nameof(SuccessBody));
        OnPropertyChanged(nameof(SuccessReadyLabel));
        OnPropertyChanged(nameof(AccountUuid));
        OnPropertyChanged(nameof(HasAccountUuid));
        OnPropertyChanged(nameof(HasCards));
    }
}
