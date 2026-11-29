using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DimoxLauncher.Database;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using Microsoft.Identity.Client;

namespace DimoxLauncher.Services;

/// <summary>A failure the Accounts UI can present verbatim (already localized).</summary>
public sealed class MicrosoftAuthException : Exception
{
    public MicrosoftAuthException(string message) : base(message) { }
    public MicrosoftAuthException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>Result of a live Minecraft Java Edition ownership check.</summary>
public sealed record JavaLicenseCheck(bool Verified, bool HasLicense, string? Error);

/// <summary>
/// Genuine Microsoft authentication for Minecraft: MSAL.NET interactive Authorization Code
/// Flow with PKCE in the system browser, followed by Xbox Live, XSTS and the Minecraft
/// services profile. Microsoft refresh tokens live only in the encrypted MSAL cache.
/// </summary>
public sealed class MicrosoftAuthService
{
    /// <summary>
    /// Scope requested from Microsoft. MSAL adds openid, profile and offline_access
    /// automatically, which is what makes silent refresh possible.
    /// </summary>
    private static readonly string[] XboxScopes = { "XboxLive.signin" };

    private const string LegacyScope = "XboxLive.signin offline_access";
    private const string RedirectUri = "http://localhost";
    private const string XboxLiveUrl = "https://user.auth.xboxlive.com/user/authenticate";
    private const string XstsUrl = "https://xsts.auth.xboxlive.com/xsts/authorize";
    private const string MinecraftLoginUrl = "https://api.minecraftservices.com/authentication/login_with_xbox";
    private const string MinecraftProfileUrl = "https://api.minecraftservices.com/minecraft/profile";
    private const string MinecraftSkinUrl = "https://api.minecraftservices.com/minecraft/profile/skins";
    private const string MinecraftRelyingParty = "rp://api.minecraftservices.com/";

    private readonly SettingsService _settings;
    private readonly TokenProtector _protector;
    private readonly AccountRepository _accounts;
    private readonly HttpClientService _http;
    private readonly AppPaths _paths;
    private readonly LauncherConfig _config;
    private readonly IAppLogger _logger;

    private readonly object _msalGate = new();
    private readonly object _cacheGate = new();
    private IPublicClientApplication? _msalApp;
    private string? _msalClientId;
    private string? _msalAuthority;

    public MicrosoftAuthService(SettingsService settings, TokenProtector protector, AccountRepository accounts,
        HttpClientService http, AppPaths paths, LauncherConfig config, IAppLogger logger)
    {
        _settings = settings;
        _protector = protector;
        _accounts = accounts;
        _http = http;
        _paths = paths;
        _config = config;
        _logger = logger;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId);

    public string ClientId => string.IsNullOrWhiteSpace(_config.MicrosoftAuth.ClientId)
        ? _settings.Settings.MicrosoftClientId.Trim()
        : _config.MicrosoftAuth.ClientId.Trim();

    private string Authority
    {
        get
        {
            var configured = _config.MicrosoftAuth.Authority;
            if (!string.IsNullOrWhiteSpace(configured))
                return configured.Trim().TrimEnd('/');
            var tenant = string.IsNullOrWhiteSpace(_settings.Settings.MicrosoftTenant)
                ? "consumers"
                : _settings.Settings.MicrosoftTenant.Trim();
            return $"https://login.microsoftonline.com/{tenant}";
        }
    }

    /// <summary>
    /// Opens the user's default browser, waits for the Authorization Code + PKCE redirect
    /// on the loopback address, then completes the Xbox Live → XSTS → Minecraft chain.
    /// </summary>
    public async Task<Account> SignInInteractiveAsync(IProgress<string>? status = null,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        var app = GetMsalApplication();
        status?.Report(Loc.T("Auth.OpeningBrowser"));

        AuthenticationResult result;
        try
        {
            result = await app
                .AcquireTokenInteractive(XboxScopes)
                .WithUseEmbeddedWebView(false)
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (MsalException ex)
        {
            throw TranslateInteractiveException(ex);
        }

        status?.Report(Loc.T("Auth.BrowserWaiting"));
        var homeAccountId = result.Account.HomeAccountId.Identifier;
        var existing = await FindAccountAsync(homeAccountId, null, cancellationToken).ConfigureAwait(false);
        return await SignInAsync(result.AccessToken, existing, homeAccountId, status, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Refreshes an expired Minecraft session. MSAL accounts use AcquireTokenSilent against
    /// the encrypted token cache; accounts created by the old device-code flow fall back to
    /// the stored refresh token so existing installations keep working.
    /// </summary>
    public async Task<bool> RefreshAccountAsync(Account account, CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        if (!string.IsNullOrWhiteSpace(account.MsalHomeAccountId))
            await RefreshWithMsalAsync(account, cancellationToken).ConfigureAwait(false);
        else
            await RefreshLegacyAsync(account, cancellationToken).ConfigureAwait(false);

        await _accounts.SaveAsync(account, cancellationToken).ConfigureAwait(false);
        _logger.Info($"Microsoft session refreshed for {account.Username}.", "Auth");
        return true;
    }

    /// <summary>
    /// Removes the account from the MSAL cache and clears every locally stored token.
    /// The operation is best-effort: a cache failure must not prevent account removal.
    /// </summary>
    public async Task SignOutAsync(Account account, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(account.MsalHomeAccountId))
        {
            try
            {
                var app = GetMsalApplication();
                var msalAccount = await app.GetAccountAsync(account.MsalHomeAccountId).ConfigureAwait(false);
                if (msalAccount is not null)
                    await app.RemoveAsync(msalAccount).ConfigureAwait(false);
                _logger.Info($"Removed the MSAL session for {account.Username}.", "Auth");
            }
            catch (Exception ex)
            {
                _logger.Warning($"Could not remove the MSAL session: {ex.Message}", "Auth");
            }
        }

        account.EncryptedAccessToken = string.Empty;
        account.EncryptedRefreshToken = string.Empty;
        account.EncryptedMicrosoftRefreshToken = string.Empty;
        account.AccessTokenExpiresUtc = null;
        account.MsalHomeAccountId = null;

        try
        {
            await _accounts.SaveAsync(account, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not persist the signed-out account: {ex.Message}", "Auth");
        }
    }

    /// <summary>Refreshes only when the Minecraft access token is missing or about to expire.</summary>
    public async Task EnsureFreshAsync(Account account, CancellationToken cancellationToken = default)
    {
        var token = _protector.Unprotect(account.EncryptedAccessToken);
        if (!string.IsNullOrWhiteSpace(token) &&
            account.AccessTokenExpiresUtc is { } expiry && expiry > DateTime.UtcNow.AddMinutes(2))
            return;

        await RefreshAccountAsync(account, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Performs the official ownership check: calls the Minecraft profile endpoint with a
    /// fresh session. A profile exists only for accounts that own Java Edition. Network
    /// failures return <see cref="JavaLicenseCheck.Verified"/> = false so callers never
    /// treat an unverified account as licensed.
    /// </summary>
    public async Task<JavaLicenseCheck> VerifyJavaLicenseAsync(Account account,
        CancellationToken cancellationToken = default)
    {
        if (!account.IsMicrosoft)
            return new JavaLicenseCheck(false, false, Loc.T("Auth.License.MicrosoftOnly"));
        if (!account.HasMicrosoftSession)
            return new JavaLicenseCheck(false, false, Loc.T("Auth.License.NoSession"));

        try
        {
            await EnsureFreshAsync(account, cancellationToken).ConfigureAwait(false);
            var token = _protector.Unprotect(account.EncryptedAccessToken);
            if (string.IsNullOrWhiteSpace(token))
                return new JavaLicenseCheck(false, false, Loc.T("Auth.License.NoSession"));

            using var request = new HttpRequestMessage(HttpMethod.Get, MinecraftProfileUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await _http.DownloadClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                account.OwnsJavaLicense = false;
                account.LicenseVerifiedUtc = DateTime.UtcNow;
                await _accounts.SaveAsync(account, cancellationToken).ConfigureAwait(false);
                _logger.Info($"Minecraft Java license is missing for {account.Username}.", "Auth");
                return new JavaLicenseCheck(true, false, null);
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.Warning($"License verification failed for {account.Username}: {response.StatusCode}", "Auth");
                return new JavaLicenseCheck(false, false, Loc.T("Auth.License.CheckFailed"));
            }

            account.OwnsJavaLicense = true;
            account.LicenseVerifiedUtc = DateTime.UtcNow;
            await _accounts.SaveAsync(account, cancellationToken).ConfigureAwait(false);
            _logger.Info($"Minecraft Java license confirmed for {account.Username}.", "Auth");
            return new JavaLicenseCheck(true, true, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (MicrosoftAuthException ex)
        {
            _logger.Warning($"License verification failed for {account.Username}: {ex.Message}", "Auth");
            return new JavaLicenseCheck(false, false, ex.Message);
        }
        catch (Exception ex)
        {
            _logger.Warning($"License verification failed for {account.Username}: {ex.Message}", "Auth");
            return new JavaLicenseCheck(false, false, ex.Message);
        }
    }

    /// <summary>
    /// Uploads a validated PNG skin to the official Minecraft profile, then refreshes the
    /// account so the 3D preview and the account card show the new skin immediately.
    /// </summary>
    public async Task UploadSkinAsync(Account account, byte[] png, SkinModel model,
        CancellationToken cancellationToken = default)
    {
        if (!account.HasMicrosoftSession)
            throw new MicrosoftAuthException(Loc.T("Auth.Skin.RequiresMicrosoft"));
        if (png.Length is 0 or > 2 * 1024 * 1024)
            throw new MicrosoftAuthException(Loc.T("Auth.Skin.InvalidSize"));

        await EnsureFreshAsync(account, cancellationToken).ConfigureAwait(false);
        var token = _protector.Unprotect(account.EncryptedAccessToken);
        if (string.IsNullOrWhiteSpace(token))
            throw new MicrosoftAuthException(Loc.T("Auth.Skin.RequiresMicrosoft"));

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(model == SkinModel.Slim ? "slim" : "classic"), "variant");
        var image = new ByteArrayContent(png);
        image.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(image, "file", "skin.png");

        using var request = new HttpRequestMessage(HttpMethod.Post, MinecraftSkinUrl) { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _http.DownloadClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            _logger.Warning($"Skin upload failed: {response.StatusCode} {body}", "Auth");
            throw new MicrosoftAuthException(response.StatusCode == HttpStatusCode.Unauthorized
                ? Loc.T("Auth.RefreshExpired")
                : Loc.T("Auth.Skin.UploadFailed"));
        }

        var profile = await GetProfileAsync(token, cancellationToken).ConfigureAwait(false);
        account.SkinUrl = profile.SkinUrl;
        account.SkinModel = model;
        account.CapeUrl = profile.Capes.FirstOrDefault(c => c.IsActive)?.Url;
        if (!string.IsNullOrWhiteSpace(profile.SkinUrl))
        {
            var path = await DownloadSkinAsync(profile.SkinUrl, account.Id, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(path)) account.SkinPath = path;
        }

        account.LastLoginUtc = DateTime.UtcNow;
        await _accounts.SaveAsync(account, cancellationToken).ConfigureAwait(false);
        _logger.Info($"Uploaded a {model} skin for {account.Username}.", "Auth");
    }

    /// <summary>Returns the capes Mojang reports for the account via the profile endpoint.</summary>
    public async Task<List<MinecraftCape>> GetCapesAsync(Account account, CancellationToken cancellationToken = default)
    {
        if (!account.HasMicrosoftSession) return new List<MinecraftCape>();
        await EnsureFreshAsync(account, cancellationToken).ConfigureAwait(false);
        var token = _protector.Unprotect(account.EncryptedAccessToken);
        if (string.IsNullOrWhiteSpace(token)) return new List<MinecraftCape>();

        using var request = new HttpRequestMessage(HttpMethod.Get, MinecraftProfileUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _http.DownloadClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            _logger.Warning($"Cape request failed: {response.StatusCode}", "Auth");
            return new List<MinecraftCape>();
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var document = JsonDocument.Parse(body);
            var capes = ParseCapes(document.RootElement);
            var activeUrl = capes.FirstOrDefault(c => c.IsActive)?.Url;
            if (!string.Equals(account.CapeUrl, activeUrl, StringComparison.Ordinal))
            {
                account.CapeUrl = activeUrl;
                await _accounts.SaveAsync(account, cancellationToken).ConfigureAwait(false);
            }

            return capes;
        }
        catch (JsonException ex)
        {
            _logger.Warning($"Could not parse capes: {ex.Message}", "Auth");
            return new List<MinecraftCape>();
        }
    }

    private async Task RefreshWithMsalAsync(Account account, CancellationToken cancellationToken)
    {
        var app = GetMsalApplication();
        IAccount? msalAccount;
        try
        {
            msalAccount = await app.GetAccountAsync(account.MsalHomeAccountId!).ConfigureAwait(false);
        }
        catch (MsalException ex)
        {
            _logger.Warning($"Could not read the MSAL account: {ex.ErrorCode} {ex.Message}", "Auth");
            throw new MicrosoftAuthException(Loc.T("Auth.RefreshExpired"), ex);
        }

        if (msalAccount is null)
            throw new MicrosoftAuthException(Loc.T("Auth.RefreshExpired"));

        AuthenticationResult result;
        try
        {
            result = await app.AcquireTokenSilent(XboxScopes, msalAccount)
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (MsalUiRequiredException ex)
        {
            _logger.Warning($"Microsoft requires interactive sign-in again: {ex.ErrorCode}", "Auth");
            throw new MicrosoftAuthException(Loc.T("Auth.RefreshExpired"), ex);
        }
        catch (MsalServiceException ex)
        {
            _logger.Warning($"Microsoft silent refresh failed: {ex.ErrorCode} {ex.Message}", "Auth");
            throw new MicrosoftAuthException(IsInteractionRequired(ex.ErrorCode)
                ? Loc.T("Auth.RefreshExpired")
                : Loc.T("Auth.RefreshFailed"), ex);
        }
        catch (MsalClientException ex)
        {
            _logger.Warning($"Microsoft silent refresh failed: {ex.ErrorCode} {ex.Message}", "Auth");
            throw new MicrosoftAuthException(ex.ErrorCode is "no_network" or "network_error"
                ? Loc.T("Auth.NetworkFailed")
                : Loc.T("Auth.RefreshFailed"), ex);
        }

        await SignInAsync(result.AccessToken, account, account.MsalHomeAccountId, null, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task RefreshLegacyAsync(Account account, CancellationToken cancellationToken)
    {
        var refreshToken = _protector.Unprotect(account.EncryptedMicrosoftRefreshToken);
        if (string.IsNullOrWhiteSpace(refreshToken))
            refreshToken = _protector.Unprotect(account.EncryptedRefreshToken);
        if (string.IsNullOrWhiteSpace(refreshToken))
            throw new MicrosoftAuthException(Loc.T("Auth.RefreshUnavailable"));

        var payload = new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = ClientId,
            ["refresh_token"] = refreshToken,
            ["scope"] = LegacyScope
        };

        using var response = await _http.DownloadClient
            .PostAsync($"{Authority}/oauth2/v2.0/token", new FormUrlEncodedContent(payload), cancellationToken)
            .ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using var document = Parse(body);
        var root = document.RootElement;

        if (!response.IsSuccessStatusCode)
        {
            var error = ReadString(root, "error");
            var description = ReadString(root, "error_description");
            _logger.Warning($"Microsoft token refresh failed: {error} {description}", "Auth");
            throw new MicrosoftAuthException(error is "invalid_grant" or "interaction_required"
                ? Loc.T("Auth.RefreshExpired")
                : description ?? Loc.T("Auth.RefreshFailed"));
        }

        var accessToken = ReadString(root, "access_token")
                          ?? throw new MicrosoftAuthException(Loc.T("Auth.TokenFailed"));
        var newRefresh = ReadString(root, "refresh_token") ?? refreshToken;
        await SignInAsync(accessToken, account, null, null, cancellationToken).ConfigureAwait(false);
        account.EncryptedRefreshToken = _protector.Protect(newRefresh);
        account.EncryptedMicrosoftRefreshToken = _protector.Protect(newRefresh);
    }

    private async Task<Account> SignInAsync(string microsoftAccessToken, Account? existing,
        string? msalHomeAccountId, IProgress<string>? status, CancellationToken cancellationToken)
    {
        status?.Report(Loc.T("Auth.ContactingXbox"));
        var xbox = await AuthenticateXboxAsync(microsoftAccessToken, cancellationToken).ConfigureAwait(false);

        status?.Report(Loc.T("Auth.AuthorizingXbox"));
        var xsts = await AuthorizeXstsAsync(xbox, cancellationToken).ConfigureAwait(false);

        status?.Report(Loc.T("Auth.SigningIntoMinecraft"));
        var minecraft = await LoginMinecraftAsync(xsts.UserHash, xsts.Token, cancellationToken).ConfigureAwait(false);

        status?.Report(Loc.T("Auth.LoadingProfile"));
        var profile = await GetProfileAsync(minecraft.AccessToken, cancellationToken).ConfigureAwait(false);

        var account = existing
                      ?? await FindAccountAsync(msalHomeAccountId, profile.Id, cancellationToken).ConfigureAwait(false)
                      ?? new Account();

        account.Username = profile.Name;
        account.Uuid = FormatUuid(profile.Id);
        account.Xuid = xsts.Xuid;
        account.AccountType = "Microsoft";
        account.SkinUrl = profile.SkinUrl;
        account.SkinModel = profile.SkinModel;
        account.CapeUrl = profile.Capes.FirstOrDefault(c => c.IsActive)?.Url;
        account.EncryptedAccessToken = _protector.Protect(minecraft.AccessToken);
        account.AccessTokenExpiresUtc = DateTime.UtcNow.AddSeconds(minecraft.ExpiresInSeconds);
        account.LastLoginUtc = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(msalHomeAccountId))
            account.MsalHomeAccountId = msalHomeAccountId;
        // Reaching the profile endpoint proves Java Edition ownership: it returns 404
        // for Microsoft accounts without a Minecraft profile.
        account.OwnsJavaLicense = true;
        account.LicenseVerifiedUtc = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(profile.SkinUrl))
        {
            var skinPath = await DownloadSkinAsync(profile.SkinUrl, account.Id, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(skinPath))
                account.SkinPath = skinPath;
        }

        _logger.Info($"Signed in as {account.Username} ({account.Uuid}).", "Auth");
        return account;
    }

    private async Task<Account?> FindAccountAsync(string? msalHomeAccountId, string? minecraftUuid,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(msalHomeAccountId) && string.IsNullOrWhiteSpace(minecraftUuid))
            return null;

        var accounts = await _accounts.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var formattedUuid = string.IsNullOrWhiteSpace(minecraftUuid) ? null : FormatUuid(minecraftUuid);
        return accounts.FirstOrDefault(account =>
            account.IsMicrosoft &&
            ((!string.IsNullOrWhiteSpace(msalHomeAccountId) &&
              string.Equals(account.MsalHomeAccountId, msalHomeAccountId, StringComparison.Ordinal)) ||
             (!string.IsNullOrWhiteSpace(formattedUuid) &&
              string.Equals(account.Uuid, formattedUuid, StringComparison.OrdinalIgnoreCase))));
    }

    private IPublicClientApplication GetMsalApplication()
    {
        EnsureConfigured();
        var clientId = ClientId;
        var authority = Authority;

        lock (_msalGate)
        {
            if (_msalApp is not null && _msalClientId == clientId && _msalAuthority == authority)
                return _msalApp;

            var app = PublicClientApplicationBuilder.Create(clientId)
                .WithAuthority(authority)
                .WithRedirectUri(RedirectUri)
                .WithClientName("DimoxLauncher")
                .WithClientVersion(typeof(MicrosoftAuthService).Assembly.GetName().Version?.ToString() ?? "1.0.0")
                .WithLogging((level, message, containsPii) =>
                {
                    // MSAL emits cache-partition diagnostics at warning level; only real
                    // failures belong in the user's log file.
                    if (level == LogLevel.Error)
                        _logger.Warning($"MSAL {level}: {message}", "Auth");
                }, LogLevel.Warning)
                .Build();

            app.UserTokenCache.SetBeforeAccess(LoadMsalCache);
            app.UserTokenCache.SetAfterAccess(SaveMsalCache);

            _msalApp = app;
            _msalClientId = clientId;
            _msalAuthority = authority;
            _logger.Info($"MSAL public client configured for {authority} with redirect URI {RedirectUri}.", "Auth");
            return app;
        }
    }

    private void LoadMsalCache(TokenCacheNotificationArgs args)
    {
        lock (_cacheGate)
        {
            try
            {
                if (!File.Exists(_paths.MsalCachePath)) return;
                var protectedText = File.ReadAllText(_paths.MsalCachePath);
                var payload = _protector.Unprotect(protectedText);
                if (string.IsNullOrWhiteSpace(payload))
                {
                    _logger.Warning("The MSAL token cache could not be decrypted and was ignored.", "Auth");
                    try { File.Move(_paths.MsalCachePath, _paths.MsalCachePath + ".unreadable", true); }
                    catch { }
                    return;
                }

                args.TokenCache.DeserializeMsalV3(Convert.FromBase64String(payload));
            }
            catch (Exception ex)
            {
                _logger.Warning($"Could not read the MSAL token cache: {ex.Message}", "Auth");
            }
        }
    }

    private void SaveMsalCache(TokenCacheNotificationArgs args)
    {
        if (!args.HasStateChanged) return;
        lock (_cacheGate)
        {
            try
            {
                var state = Convert.ToBase64String(args.TokenCache.SerializeMsalV3());
                var protectedText = _protector.Protect(state);
                Directory.CreateDirectory(_paths.DataDirectory);
                var temp = _paths.MsalCachePath + ".tmp";
                File.WriteAllText(temp, protectedText);
                if (!OperatingSystem.IsWindows())
                {
                    try { File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
                    catch { }
                }

                File.Move(temp, _paths.MsalCachePath, true);
            }
            catch (Exception ex)
            {
                _logger.Warning($"Could not write the MSAL token cache: {ex.Message}", "Auth");
            }
        }
    }

    private MicrosoftAuthException TranslateInteractiveException(MsalException ex)
    {
        _logger.Warning($"Microsoft interactive sign-in failed: {ex.ErrorCode} {ex.Message}", "Auth");

        if (ex is MsalServiceException service &&
            (service.Message.Contains("AADSTS50011", StringComparison.OrdinalIgnoreCase) ||
             service.Message.Contains("redirect_uri", StringComparison.OrdinalIgnoreCase)))
        {
            return new MicrosoftAuthException(Loc.T("Auth.RedirectUriMismatch"), ex);
        }

        return ex.ErrorCode switch
        {
            "authentication_canceled" or "user_canceled" or "access_denied" =>
                new MicrosoftAuthException(Loc.T("Auth.Declined"), ex),
            "no_network" or "network_error" =>
                new MicrosoftAuthException(Loc.T("Auth.NetworkFailed"), ex),
            _ => new MicrosoftAuthException(Loc.T("Auth.SignInFailed"), ex)
        };
    }

    private static bool IsInteractionRequired(string? errorCode)
        => errorCode is "invalid_grant" or "interaction_required" or "consent_required"
            or "login_required" or "user_null" or "no_account_in_silent_request";

    private async Task<string> AuthenticateXboxAsync(string microsoftAccessToken, CancellationToken cancellationToken)
    {
        var payload = new
        {
            Properties = new
            {
                AuthMethod = "RPS",
                SiteName = "user.auth.xboxlive.com",
                RpsTicket = $"d={microsoftAccessToken}"
            },
            RelyingParty = "http://auth.xboxlive.com",
            TokenType = "JWT"
        };

        using var response = await PostJsonAsync(XboxLiveUrl, payload, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using var document = Parse(body);

        if (!response.IsSuccessStatusCode)
        {
            _logger.Warning($"Xbox Live authentication failed: {response.StatusCode}", "Auth");
            throw new MicrosoftAuthException(Loc.T("Auth.XboxFailed"));
        }

        return ReadString(document.RootElement, "Token")
               ?? throw new MicrosoftAuthException(Loc.T("Auth.XboxFailed"));
    }

    private async Task<XstsAuthorization> AuthorizeXstsAsync(string xboxToken, CancellationToken cancellationToken)
    {
        var payload = new
        {
            Properties = new
            {
                SandboxId = "RETAIL",
                UserTokens = new[] { xboxToken }
            },
            RelyingParty = MinecraftRelyingParty,
            TokenType = "JWT"
        };

        using var response = await PostJsonAsync(XstsUrl, payload, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using var document = Parse(body);
        var root = document.RootElement;

        if (!response.IsSuccessStatusCode)
        {
            var xerr = ReadLong(root, "XErr");
            _logger.Warning($"XSTS authorization failed: {response.StatusCode} XErr={xerr}", "Auth");
            throw new MicrosoftAuthException(GetXstsError(xerr));
        }

        var token = ReadString(root, "Token") ?? throw new MicrosoftAuthException(Loc.T("Auth.XboxFailed"));
        string? userHash = null;
        string? xuid = null;
        if (root.TryGetProperty("DisplayClaims", out var claims) &&
            claims.TryGetProperty("xui", out var xui) && xui.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in xui.EnumerateArray())
            {
                userHash = ReadString(entry, "uhs");
                xuid = ReadString(entry, "xid");
                if (!string.IsNullOrWhiteSpace(userHash)) break;
            }
        }

        if (string.IsNullOrWhiteSpace(userHash))
            throw new MicrosoftAuthException(Loc.T("Auth.XboxFailed"));
        return new XstsAuthorization(token, userHash, xuid);
    }

    private async Task<MinecraftToken> LoginMinecraftAsync(string userHash, string xstsToken,
        CancellationToken cancellationToken)
    {
        var payload = new { identityToken = $"XBL3.0 x={userHash};{xstsToken}" };
        using var response = await PostJsonAsync(MinecraftLoginUrl, payload, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using var document = Parse(body);

        if (!response.IsSuccessStatusCode)
        {
            var detail = Truncate(body, 500);
            _logger.Warning($"Minecraft login failed: {(int)response.StatusCode} {response.StatusCode} {detail}", "Auth");

            // api.minecraftservices.com returns 403 "Invalid app registration" until the
            // Azure application is approved by Mojang for Minecraft API access.
            if (response.StatusCode == HttpStatusCode.Forbidden)
                throw new MicrosoftAuthException(Loc.T("Auth.MinecraftForbidden"));

            throw new MicrosoftAuthException(Loc.T("Auth.MinecraftLoginFailed"));
        }

        var accessToken = ReadString(document.RootElement, "access_token")
                          ?? throw new MicrosoftAuthException(Loc.T("Auth.MinecraftLoginFailed"));
        var expires = ReadInt(document.RootElement, "expires_in", 86_400);
        return new MinecraftToken(accessToken, Math.Max(60, expires));
    }

    private async Task<MinecraftProfile> GetProfileAsync(string minecraftAccessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, MinecraftProfileUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", minecraftAccessToken);
        using var response = await _http.DownloadClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new MicrosoftAuthException(Loc.T("Auth.NoMinecraftProfile"));
        if (!response.IsSuccessStatusCode)
        {
            _logger.Warning($"Minecraft profile request failed: {response.StatusCode}", "Auth");
            throw new MicrosoftAuthException(Loc.T("Auth.ProfileFailed"));
        }

        using var document = Parse(body);
        var root = document.RootElement;
        var id = ReadString(root, "id");
        var name = ReadString(root, "name");
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name))
            throw new MicrosoftAuthException(Loc.T("Auth.ProfileFailed"));

        string? skinUrl = null;
        var skinModel = SkinModel.Classic;
        if (root.TryGetProperty("skins", out var skins) && skins.ValueKind == JsonValueKind.Array)
        {
            JsonElement? selected = null;
            foreach (var skin in skins.EnumerateArray())
            {
                selected ??= skin;
                if (string.Equals(ReadString(skin, "state"), "ACTIVE", StringComparison.OrdinalIgnoreCase))
                {
                    selected = skin;
                    break;
                }
            }

            if (selected is { } active)
            {
                skinUrl = ReadString(active, "url");
                var variant = ReadString(active, "variant");
                if (string.Equals(variant, "SLIM", StringComparison.OrdinalIgnoreCase))
                    skinModel = SkinModel.Slim;
            }
        }

        var capes = ParseCapes(root);
        return new MinecraftProfile(name, id, skinUrl, skinModel, capes);
    }

    private static List<MinecraftCape> ParseCapes(JsonElement root)
    {
        var capes = new List<MinecraftCape>();
        JsonElement array;
        if (root.ValueKind == JsonValueKind.Array)
            array = root;
        else if (root.ValueKind == JsonValueKind.Object &&
                 root.TryGetProperty("capes", out var prop) &&
                 prop.ValueKind == JsonValueKind.Array)
            array = prop;
        else
            return capes;

        foreach (var element in array.EnumerateArray())
        {
            capes.Add(new MinecraftCape
            {
                Id = ReadString(element, "id") ?? Guid.NewGuid().ToString("N"),
                Alias = ReadString(element, "alias"),
                Url = ReadString(element, "url"),
                IsActive = string.Equals(ReadString(element, "state"), "ACTIVE", StringComparison.OrdinalIgnoreCase)
            });
        }

        return capes;
    }

    private async Task<string?> DownloadSkinAsync(string url, string accountId, CancellationToken cancellationToken)
    {
        try
        {
            var bytes = await _http.DownloadClient.GetByteArrayAsync(url, cancellationToken).ConfigureAwait(false);
            if (bytes.Length == 0 || bytes.Length > 4 * 1024 * 1024) return null;
            Directory.CreateDirectory(_paths.SkinsDirectory);
            var path = Path.Combine(_paths.SkinsDirectory, $"account-{accountId}.png");
            await File.WriteAllBytesAsync(path, bytes, cancellationToken).ConfigureAwait(false);
            return path;
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not download the account skin: {ex.Message}", "Auth");
            return null;
        }
    }

    private async Task<HttpResponseMessage> PostJsonAsync(string url, object payload, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(payload);
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        return await _http.DownloadClient.PostAsync(url, content, cancellationToken).ConfigureAwait(false);
    }

    private static JsonDocument Parse(string body)
    {
        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw new MicrosoftAuthException(Loc.T("Auth.RequestFailed"));
        }
    }

    private static string? ReadString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int ReadInt(JsonElement element, string property, int fallback)
        => element.TryGetProperty(property, out var value) && value.TryGetInt32(out var result) ? result : fallback;

    private static long ReadLong(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.TryGetInt64(out var result) ? result : 0;

    private static string FormatUuid(string id)
    {
        var raw = id.Replace("-", string.Empty);
        return raw.Length == 32
            ? $"{raw[..8]}-{raw[8..12]}-{raw[12..16]}-{raw[16..20]}-{raw[20..]}"
            : id;
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var singleLine = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return singleLine.Length <= maxLength ? singleLine : singleLine[..maxLength] + "…";
    }

    private static string GetXstsError(long code) => code switch
    {
        2_148_916_233 => Loc.T("Auth.XboxNoAccount"),
        2_148_916_235 => Loc.T("Auth.XboxRegion"),
        2_148_916_236 or 2_148_916_237 => Loc.T("Auth.XboxAdult"),
        2_148_916_238 => Loc.T("Auth.XboxChild"),
        _ => Loc.F("Auth.XboxError", code)
    };

    private void EnsureConfigured()
    {
        if (!IsConfigured)
            throw new MicrosoftAuthException(Loc.T("Auth.ClientIdRequired"));
    }

    private sealed record XstsAuthorization(string Token, string UserHash, string? Xuid);
    private sealed record MinecraftToken(string AccessToken, int ExpiresInSeconds);
    private sealed record MinecraftProfile(string Name, string Id, string? SkinUrl, SkinModel SkinModel,
        IReadOnlyList<MinecraftCape> Capes);
}
