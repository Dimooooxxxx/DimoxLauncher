using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.RegularExpressions;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Services;

namespace DimoxLauncher.ViewModels;

/// <summary>
/// Microsoft account management: system-browser sign-in through MSAL, profile cards,
/// session refresh, active-account selection and secure removal.
/// </summary>
public partial class AccountsViewModel : PageViewModelBase
{
    private readonly AppState _appState;
    private readonly SettingsService _settings;
    private readonly MicrosoftAuthService _auth;
    private readonly NotificationService _notifications;
    private readonly DialogService _dialogs;
    private readonly AppPaths _paths;
    private readonly SkinService _skins;
    private readonly IAppLogger _logger;

    private CancellationTokenSource? _signInToken;
    private readonly HashSet<Account> _watchedAccounts = new();

    [ObservableProperty] private bool _isSigningIn;
    [ObservableProperty] private bool _showBrowserSignIn;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private byte[]? _defaultSkinBytes;
    [ObservableProperty] private string _clientIdInput = string.Empty;
    [ObservableProperty] private bool _showClientIdEditor;
    [ObservableProperty] private bool _isClientIdConfigured;
    [ObservableProperty] private string? _busyAccountId;
    [ObservableProperty] private bool _showOfflineEditor;
    [ObservableProperty] private string _offlineUsername = string.Empty;
    [ObservableProperty] private string? _offlineError;
    [ObservableProperty] private string _offlineGateTitle = string.Empty;
    [ObservableProperty] private string _offlineGateMessage = string.Empty;
    [ObservableProperty] private bool _offlineGateReady;
    [ObservableProperty] private bool _canCreateOffline;
    [ObservableProperty] private bool _canCheckLicense;
    [ObservableProperty] private bool _isCheckingLicense;

    public AccountsViewModel(AppState appState, SettingsService settings, MicrosoftAuthService auth,
        NotificationService notifications, DialogService dialogs, AppPaths paths, SkinService skins,
        IAppLogger logger)
        : base("Nav.Accounts", "Page.Accounts.Subtitle")
    {
        _appState = appState;
        _settings = settings;
        _auth = auth;
        _notifications = notifications;
        _dialogs = dialogs;
        _paths = paths;
        _skins = skins;
        _logger = logger;

        ClientIdInput = settings.Settings.MicrosoftClientId;
        IsClientIdConfigured = auth.IsConfigured;
        ShowClientIdEditor = !auth.IsConfigured;

        _appState.Accounts.CollectionChanged += (_, _) =>
        {
            RebuildCards();
            SyncAccountSubscriptions();
            RefreshOfflineGate();
        };
        _appState.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppState.ActiveAccount))
            {
                UpdateActiveState();
                RefreshOfflineGate();
            }
        };
        RebuildCards();
        SyncAccountSubscriptions();
        RefreshOfflineGate();
    }

    public ObservableCollection<AccountCardViewModel> Cards { get; } = new();

    public bool HasAccounts => Cards.Count > 0;
    public bool HasNoAccounts => Cards.Count == 0;
    public SkinModel PreviewModel => SkinModel.Classic;
    public string CountLabel => Loc.P("Accounts.Count", Cards.Count);
    public bool HasStatus => !string.IsNullOrWhiteSpace(StatusMessage);
    public string SignInButtonLabel => IsSigningIn ? Loc.T("Common.Loading") : Loc.T("Accounts.SignIn");

    public override async Task OnNavigatedToAsync(CancellationToken cancellationToken = default)
    {
        ClientIdInput = _settings.Settings.MicrosoftClientId;
        IsClientIdConfigured = _auth.IsConfigured;
        if (!IsClientIdConfigured)
            ShowClientIdEditor = true;
        UpdateActiveState();
        RebuildCards();
        RefreshOfflineGate();

        // Show the bundled base skin until the first Microsoft account signs in.
        if (DefaultSkinBytes is null)
        {
            try
            {
                var bytes = await _skins.GetDefaultSkinAsync(SkinModel.Classic, cancellationToken)
                    .ConfigureAwait(true);
                if (bytes.Length > 0) DefaultSkinBytes = bytes;
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _logger.Warning($"Could not load the base skin preview: {ex.Message}", "Accounts");
            }
        }
    }

    protected override void OnLanguageChanged(object? sender, EventArgs e)
    {
        base.OnLanguageChanged(sender, e);
        OnPropertyChanged(nameof(CountLabel));
        OnPropertyChanged(nameof(SignInButtonLabel));
        OnPropertyChanged(nameof(HasStatus));
        RefreshOfflineGate();
    }

    [RelayCommand]
    private async Task BeginSignInAsync()
    {
        if (IsSigningIn) return;
        if (!_auth.IsConfigured)
        {
            ShowClientIdEditor = true;
            _notifications.Warning(L("Accounts.ClientId.Title"), L("Accounts.ClientId.Missing"));
            return;
        }

        _signInToken?.Dispose();
        _signInToken = new CancellationTokenSource();
        var token = _signInToken.Token;
        IsSigningIn = true;
        ShowBrowserSignIn = true;
        StatusMessage = Loc.T("Auth.OpeningBrowser");

        try
        {
            var progress = new Progress<string>(message => StatusMessage = message);
            var account = await _auth.SignInInteractiveAsync(progress, token);
            await _appState.SaveAccountAsync(account, token);
            await _appState.SetActiveAccountAsync(account, token);
            _notifications.Success(L("Accounts.SignedIn.Title"), Loc.F("Accounts.SignedIn.Body", account.Username));
        }
        catch (OperationCanceledException)
        {
            _notifications.Show(L("Accounts.Canceled.Title"), L("Accounts.Canceled.Body"), NotificationKind.Info);
        }
        catch (MicrosoftAuthException ex)
        {
            StatusMessage = ex.Message;
            _notifications.Error(L("Accounts.SignInFailed.Title"), ex.Message);
        }
        catch (Exception ex)
        {
            _logger.Error("Microsoft sign-in failed.", ex, "Accounts");
            StatusMessage = ex.Message;
            _notifications.Error(L("Accounts.SignInFailed.Title"), ex.Message);
        }
        finally
        {
            IsSigningIn = false;
            ShowBrowserSignIn = false;
            _signInToken?.Dispose();
            _signInToken = null;
            OnPropertyChanged(nameof(SignInButtonLabel));
        }
    }

    [RelayCommand]
    private void CancelSignIn()
    {
        try { _signInToken?.Cancel(); } catch { }
    }

    [RelayCommand]
    private void ShowClientId()
    {
        ClientIdInput = _settings.Settings.MicrosoftClientId;
        ShowClientIdEditor = true;
    }

    [RelayCommand]
    private void ShowOfflineAccount()
    {
        ShowOfflineEditor = true;
        OfflineError = null;
        RefreshOfflineGate();
        if (string.IsNullOrWhiteSpace(OfflineUsername))
            OfflineUsername = string.Empty;
    }

    [RelayCommand]
    private void CancelOfflineAccount()
    {
        ShowOfflineEditor = false;
        OfflineError = null;
        OfflineUsername = string.Empty;
    }

    [RelayCommand]
    private async Task CheckLicenseAsync()
    {
        if (IsCheckingLicense) return;
        var account = ResolveLicenseAccount();
        if (account is null)
        {
            OfflineError = L("Accounts.Offline.RequiresMicrosoft");
            RefreshOfflineGate();
            return;
        }

        IsCheckingLicense = true;
        OfflineError = null;
        try
        {
            var result = await _auth.VerifyJavaLicenseAsync(account);
            if (!result.Verified)
            {
                OfflineError = Loc.F("Accounts.Offline.LicenseCheckFailed",
                    result.Error ?? Loc.T("Common.Unknown"));
            }
            else if (!result.HasLicense)
            {
                OfflineError = L("Accounts.Offline.LicenseRequired");
            }
            else
            {
                _notifications.Success(L("Accounts.Offline.LicenseVerifiedTitle"),
                    Loc.F("Accounts.Offline.LicenseVerifiedBody", account.Username));
            }
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not check the Minecraft license: {ex.Message}", "Accounts");
            OfflineError = Loc.F("Accounts.Offline.LicenseCheckFailed", ex.Message);
        }
        finally
        {
            IsCheckingLicense = false;
            RefreshOfflineGate();
        }
    }

    [RelayCommand]
    private async Task CreateOfflineAccountAsync()
    {
        if (IsCheckingLicense) return;

        // Rule: an offline profile may only be created after a real Microsoft sign-in
        // that proved Minecraft Java Edition ownership. Nothing is cached for trust:
        // every creation performs a fresh ownership check.
        var licenseAccount = ResolveLicenseAccount();
        if (licenseAccount is null)
        {
            OfflineError = L("Accounts.Offline.RequiresMicrosoft");
            RefreshOfflineGate();
            return;
        }

        var username = OfflineUsername.Trim();
        OfflineError = null;

        if (!Regex.IsMatch(username, "^[A-Za-z0-9_]{3,16}$"))
        {
            OfflineError = L("Accounts.Offline.Invalid");
            return;
        }

        if (_appState.Accounts.Any(account =>
                account.Username.Equals(username, StringComparison.OrdinalIgnoreCase)))
        {
            OfflineError = L("Accounts.Offline.Duplicate");
            return;
        }

        IsCheckingLicense = true;
        try
        {
            var license = await _auth.VerifyJavaLicenseAsync(licenseAccount);
            if (!license.Verified)
            {
                OfflineError = Loc.F("Accounts.Offline.LicenseCheckFailed",
                    license.Error ?? Loc.T("Common.Unknown"));
                return;
            }

            if (!license.HasLicense)
            {
                OfflineError = L("Accounts.Offline.LicenseRequired");
                return;
            }

            var account = new Account
            {
                Username = username,
                Uuid = Account.ComputeOfflineUuid(username),
                AccountType = "Offline",
                LastLoginUtc = DateTime.UtcNow
            };

            await _appState.SaveAccountAsync(account);
            await _appState.SetActiveAccountAsync(account);
            OfflineUsername = string.Empty;
            ShowOfflineEditor = false;
            _notifications.Success(L("Accounts.Offline.CreatedTitle"),
                Loc.F("Accounts.Offline.CreatedBody", account.Username));
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not create offline account {username}.", ex, "Accounts");
            OfflineError = ex.Message;
        }
        finally
        {
            IsCheckingLicense = false;
            RefreshOfflineGate();
        }
    }

    private Account? ResolveLicenseAccount()
    {
        var active = _appState.ActiveAccount;
        if (active is { IsMicrosoft: true, HasMicrosoftSession: true })
            return active;
        return _appState.Accounts.FirstOrDefault(account =>
            account.IsMicrosoft && account.HasMicrosoftSession);
    }

    private void RefreshOfflineGate()
    {
        // License checks update Account properties from a background continuation; UI
        // properties must always be raised on the dispatcher thread.
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(RefreshOfflineGate);
            return;
        }

        var account = ResolveLicenseAccount();
        if (account is null)
        {
            OfflineGateReady = false;
            OfflineGateTitle = L("Accounts.Offline.RequiresMicrosoftTitle");
            OfflineGateMessage = L("Accounts.Offline.RequiresMicrosoft");
            CanCreateOffline = false;
            CanCheckLicense = false;
            return;
        }

        CanCheckLicense = !IsCheckingLicense;
        if (account.OwnsJavaLicense)
        {
            OfflineGateReady = true;
            OfflineGateTitle = L("Accounts.Offline.LicenseVerifiedTitle");
            OfflineGateMessage = account.LicenseVerifiedUtc is { } verified
                ? Loc.F("Accounts.Offline.LicenseVerified", verified.ToLocalTime().ToString("g", Loc.Culture))
                : L("Accounts.Offline.LicenseVerifiedNow");
            CanCreateOffline = !IsCheckingLicense;
        }
        else
        {
            OfflineGateReady = false;
            OfflineGateTitle = L("Accounts.Offline.LicenseRequiredTitle");
            OfflineGateMessage = L("Accounts.Offline.LicenseRequired");
            CanCreateOffline = false;
        }
    }

    [RelayCommand]
    private async Task SaveClientIdAsync()
    {
        var value = ClientIdInput.Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            _notifications.Warning(L("Accounts.ClientId.Title"), L("Accounts.ClientId.Missing"));
            return;
        }

        _settings.Settings.MicrosoftClientId = value;
        await _settings.SaveAsync();
        IsClientIdConfigured = _auth.IsConfigured;
        ShowClientIdEditor = false;
        _notifications.Success(L("Accounts.ClientId.Title"), L("Accounts.ClientId.Saved"));
    }

    [RelayCommand]
    private async Task SetActiveAsync(AccountCardViewModel? card)
    {
        if (card is null || card.IsActive) return;
        await _appState.SetActiveAccountAsync(card.Account);
        UpdateActiveState();
    }

    [RelayCommand]
    private async Task RefreshAccountAsync(AccountCardViewModel? card)
    {
        if (card is null || IsAccountBusy) return;
        card.IsBusy = true;
        BusyAccountId = card.Id;
        try
        {
            await _auth.RefreshAccountAsync(card.Account);
            card.RefreshAll();
            _notifications.Success(L("Accounts.Refreshed.Title"),
                Loc.F("Accounts.Refreshed.Body", card.Account.Username));
        }
        catch (MicrosoftAuthException ex)
        {
            _notifications.Error(L("Accounts.RefreshFailed.Title"), ex.Message);
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not refresh {card.Account.Username}.", ex, "Accounts");
            _notifications.Error(L("Accounts.RefreshFailed.Title"), ex.Message);
        }
        finally
        {
            card.IsBusy = false;
            BusyAccountId = null;
        }
    }

    [RelayCommand]
    private async Task RemoveAccountAsync(AccountCardViewModel? card)
    {
        if (card is null || IsAccountBusy) return;
        var confirmed = await _dialogs.ConfirmAsync(
            Loc.F("Accounts.Remove.Title", card.Account.Username),
            L("Accounts.Remove.Body"),
            L("Accounts.Remove.Confirm"), L("Common.Cancel"), destructive: true);
        if (!confirmed) return;

        var username = card.Account.Username;
        try
        {
            // Sign-out clears the MSAL cache entry and every locally stored token before
            // the profile row is deleted.
            await _auth.SignOutAsync(card.Account);
            await _appState.RemoveAccountAsync(card.Account);
            if (!string.IsNullOrWhiteSpace(card.Account.SkinPath) &&
                card.Account.SkinPath.StartsWith(_paths.SkinsDirectory, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(card.Account.SkinPath); } catch { }
            }

            _notifications.Success(L("Accounts.Removed.Title"), Loc.F("Accounts.Removed.Body", username));
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not remove {username}.", ex, "Accounts");
            _notifications.Error(L("Accounts.CouldNotSave.Title"), ex.Message);
        }
    }

    private bool IsAccountBusy => BusyAccountId is not null;

    private void RebuildCards()
    {
        foreach (var card in Cards)
            card.Dispose();
        Cards.Clear();
        foreach (var account in _appState.Accounts)
        {
            var card = new AccountCardViewModel(account);
            card.IsBusy = BusyAccountId is not null && card.Id == BusyAccountId;
            Cards.Add(card);
        }

        OnPropertyChanged(nameof(HasAccounts));
        OnPropertyChanged(nameof(HasNoAccounts));
        OnPropertyChanged(nameof(CountLabel));
    }

    private void UpdateActiveState()
    {
        foreach (var card in Cards)
            card.RefreshAll();
    }

    /// <summary>
    /// Keeps the license gate in sync when a background check updates an account. Cards
    /// already listen for their own account; the gate needs the same notifications.
    /// </summary>
    private void SyncAccountSubscriptions()
    {
        foreach (var stale in _watchedAccounts.Where(account => !_appState.Accounts.Contains(account)).ToList())
        {
            stale.PropertyChanged -= OnWatchedAccountChanged;
            _watchedAccounts.Remove(stale);
        }

        foreach (var account in _appState.Accounts)
        {
            if (_watchedAccounts.Add(account))
                account.PropertyChanged += OnWatchedAccountChanged;
        }
    }

    private void OnWatchedAccountChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Account.OwnsJavaLicense) or nameof(Account.LicenseVerifiedUtc)
            or nameof(Account.AccountType) or nameof(Account.IsActive)
            or nameof(Account.Username) or nameof(Account.HasMicrosoftSession))
        {
            RefreshOfflineGate();
        }
    }

    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    partial void OnIsSigningInChanged(bool value)
    {
        OnPropertyChanged(nameof(SignInButtonLabel));
    }

    partial void OnIsCheckingLicenseChanged(bool value) => RefreshOfflineGate();

    partial void OnOfflineUsernameChanged(string value) => OfflineError = null;
}
