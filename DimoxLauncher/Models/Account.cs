using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using DimoxLauncher.Localization;

namespace DimoxLauncher.Models;

public partial class Account : ObservableObject
{
    [ObservableProperty] private string _id = Guid.NewGuid().ToString("N");
    [ObservableProperty] private string _username = string.Empty;
    [ObservableProperty] private string _uuid = string.Empty;
    [ObservableProperty] private string? _skinUrl;
    [ObservableProperty] private string? _skinPath;
    [ObservableProperty] private string? _capeUrl;
    [ObservableProperty] private string? _capePath;
    [ObservableProperty] private string _accountType = "Microsoft";
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private string? _xuid;
    [ObservableProperty] private DateTime? _accessTokenExpiresUtc;
    [ObservableProperty] private DateTime? _lastLoginUtc;
    [ObservableProperty] private SkinModel _skinModel = SkinModel.Classic;

    /// <summary>
    /// MSAL home account identifier (object ID + tenant ID). Accounts signed in through
    /// MSAL store their refresh tokens in the encrypted MSAL cache instead of the database.
    /// </summary>
    [ObservableProperty] private string? _msalHomeAccountId;

    /// <summary>
    /// True only after the official Minecraft profile endpoint confirmed Java Edition
    /// ownership for this Microsoft account. Offline profiles always keep it false.
    /// </summary>
    [ObservableProperty] private bool _ownsJavaLicense;

    /// <summary>When the license was last confirmed by api.minecraftservices.com.</summary>
    [ObservableProperty] private DateTime? _licenseVerifiedUtc;

    [JsonIgnore] public string EncryptedAccessToken { get; set; } = string.Empty;
    [JsonIgnore] public string EncryptedRefreshToken { get; set; } = string.Empty;
    [JsonIgnore] public string EncryptedMicrosoftRefreshToken { get; set; } = string.Empty;

    [JsonIgnore] public string UuidDisplay => string.IsNullOrWhiteSpace(EffectiveUuid) ? "—" : EffectiveUuid;
    [JsonIgnore] public string Initial => string.IsNullOrEmpty(Username) ? "?" : Username[..1].ToUpperInvariant();
    [JsonIgnore] public string LastLoginDisplay => LastLoginUtc is null
        ? Loc.T("Accounts.Never")
        : LastLoginUtc.Value.ToLocalTime().ToString("g", Loc.Culture);
    [JsonIgnore] public bool HasSession => !string.IsNullOrEmpty(EncryptedAccessToken) && !string.IsNullOrEmpty(EncryptedRefreshToken);
    [JsonIgnore] public bool IsMicrosoft => AccountType.Equals("Microsoft", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public bool IsOffline => AccountType.Equals("Offline", StringComparison.OrdinalIgnoreCase);
    /// <summary>
    /// True when a genuine Microsoft session can be used. MSAL accounts keep their refresh
    /// token in the encrypted MSAL cache; accounts created by the old device-code flow keep
    /// an encrypted refresh token in the database and remain refreshable.
    /// </summary>
    [JsonIgnore] public bool HasMicrosoftSession => IsMicrosoft &&
        (!string.IsNullOrEmpty(EncryptedRefreshToken) || !string.IsNullOrEmpty(MsalHomeAccountId));
    [JsonIgnore] public bool HasVerifiedJavaLicense => IsMicrosoft && OwnsJavaLicense;
    [JsonIgnore] public string LicenseLabel => !IsMicrosoft
        ? Loc.T("Accounts.License.NotApplicable")
        : HasVerifiedJavaLicense
            ? Loc.T("Accounts.License.Verified")
            : Loc.T("Accounts.License.Unverified");
    [JsonIgnore] public string TypeLabel => IsMicrosoft
        ? Loc.T("Accounts.Type.Microsoft")
        : Loc.T("Accounts.Type.Offline");

    /// <summary>
    /// Deterministic offline UUID used by Minecraft servers: MD5 of "OfflinePlayer:name".
    /// This is the same value the game derives for unauthenticated players.
    /// </summary>
    public static string ComputeOfflineUuid(string username)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + username));
        var hex = Convert.ToHexString(hash).ToLowerInvariant();
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    partial void OnUsernameChanged(string value)
    {
        OnPropertyChanged(nameof(Initial));
        OnPropertyChanged(nameof(EffectiveUuid));
    }

    partial void OnUuidChanged(string value)
    {
        OnPropertyChanged(nameof(UuidDisplay));
        OnPropertyChanged(nameof(EffectiveUuid));
    }

    /// <summary>UUID used when launching; offline profiles fall back to the derived value.</summary>
    [JsonIgnore]
    public string EffectiveUuid => !string.IsNullOrWhiteSpace(Uuid)
        ? Uuid
        : IsOffline ? ComputeOfflineUuid(Username) : string.Empty;

    partial void OnLastLoginUtcChanged(DateTime? value)
    {
        OnPropertyChanged(nameof(LastLoginDisplay));
    }

    partial void OnAccountTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsMicrosoft));
        OnPropertyChanged(nameof(IsOffline));
        OnPropertyChanged(nameof(HasMicrosoftSession));
        OnPropertyChanged(nameof(HasVerifiedJavaLicense));
        OnPropertyChanged(nameof(LicenseLabel));
        OnPropertyChanged(nameof(TypeLabel));
    }

    partial void OnOwnsJavaLicenseChanged(bool value)
    {
        OnPropertyChanged(nameof(HasVerifiedJavaLicense));
        OnPropertyChanged(nameof(LicenseLabel));
    }

    partial void OnMsalHomeAccountIdChanged(string? value)
    {
        OnPropertyChanged(nameof(HasMicrosoftSession));
    }
}
