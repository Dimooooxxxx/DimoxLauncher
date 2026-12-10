using System.ComponentModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Utilities;

namespace DimoxLauncher.ViewModels;

/// <summary>Presentation wrapper for one Microsoft account card.</summary>
public partial class AccountCardViewModel : ObservableObject, IDisposable
{
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private Bitmap? _avatar;

    public bool HasAvatar => Avatar is not null;
    public bool CanCopyUuid => !string.IsNullOrWhiteSpace(Account.EffectiveUuid);

    partial void OnAvatarChanged(Bitmap? oldValue, Bitmap? newValue)
    {
        oldValue?.Dispose();
        OnPropertyChanged(nameof(HasAvatar));
    }

    public AccountCardViewModel(Account account)
    {
        Account = account;
        Account.PropertyChanged += OnAccountChanged;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
    }

    public Account Account { get; }
    public string Id => Account.Id;
    public string Name => Account.Username;
    public string Initial => Account.Initial;
    public string Uuid => Account.UuidDisplay;
    public string SkinModelLabel => Account.SkinModel == SkinModel.Slim
        ? Loc.T("Accounts.Skin.Slim")
        : Loc.T("Accounts.Skin.Classic");
    public string LastLoginLabel => Loc.F("Accounts.LastLogin", Format.RelativeDate(Account.LastLoginUtc));
    public bool IsActive => Account.IsActive;
    public bool IsMicrosoft => Account.IsMicrosoft;
    public bool IsOffline => Account.IsOffline;
    public string TypeLabel => Account.TypeLabel;
    public bool HasMicrosoftSession => Account.HasMicrosoftSession;
    public bool CanRefresh => Account.IsMicrosoft && Account.HasMicrosoftSession;
    public bool HasVerifiedLicense => Account.HasVerifiedJavaLicense;
    public bool ShowUnverifiedLicense => Account.IsMicrosoft && !Account.HasVerifiedJavaLicense;
    public string LicenseLabel => Account.LicenseLabel;
    public string LicenseVerifiedLabel => Account.LicenseVerifiedUtc is { } verified
        ? Loc.F("Accounts.License.VerifiedOn", verified.ToLocalTime().ToString("g", Loc.Culture))
        : Loc.T("Accounts.License.NeverChecked");
    public bool HasSession => Account.HasSession;
    public bool IsSessionExpired => Account.IsMicrosoft && Account.AccessTokenExpiresUtc is { } expires && expires <= DateTime.UtcNow;
    public bool ShowValidSession => Account.IsMicrosoft && !IsSessionExpired;
    public bool ShowExpiredSession => Account.IsMicrosoft && IsSessionExpired;
    public string SessionLabel => Account.IsOffline
        ? Loc.T("Accounts.Offline.Profile")
        : IsSessionExpired
            ? Loc.T("Accounts.Session.Expired")
            : Account.AccessTokenExpiresUtc is { } expires
                ? Loc.F("Accounts.Session.Valid", expires.ToLocalTime().ToString("g", Loc.Culture))
                : Loc.T("Common.Unknown");
    public string? SkinPath => !string.IsNullOrWhiteSpace(Account.SkinPath) && File.Exists(Account.SkinPath)
        ? Account.SkinPath
        : null;
    public bool HasSkin => SkinPath is not null;

    public void RefreshAll()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Initial));
        OnPropertyChanged(nameof(Uuid));
        OnPropertyChanged(nameof(SkinModelLabel));
        OnPropertyChanged(nameof(LastLoginLabel));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(IsMicrosoft));
        OnPropertyChanged(nameof(IsOffline));
        OnPropertyChanged(nameof(TypeLabel));
        OnPropertyChanged(nameof(HasMicrosoftSession));
        OnPropertyChanged(nameof(CanRefresh));
        OnPropertyChanged(nameof(HasVerifiedLicense));
        OnPropertyChanged(nameof(ShowUnverifiedLicense));
        OnPropertyChanged(nameof(LicenseLabel));
        OnPropertyChanged(nameof(LicenseVerifiedLabel));
        OnPropertyChanged(nameof(HasSession));
        OnPropertyChanged(nameof(IsSessionExpired));
        OnPropertyChanged(nameof(ShowValidSession));
        OnPropertyChanged(nameof(ShowExpiredSession));
        OnPropertyChanged(nameof(SessionLabel));
        OnPropertyChanged(nameof(SkinPath));
        OnPropertyChanged(nameof(HasSkin));
        OnPropertyChanged(nameof(CanCopyUuid));
    }

    private void OnAccountChanged(object? sender, PropertyChangedEventArgs e) => RefreshAll();

    private void OnLanguageChanged(object? sender, EventArgs e) => RefreshAll();

    public void Dispose()
    {
        Account.PropertyChanged -= OnAccountChanged;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        Avatar = null;
    }
}
