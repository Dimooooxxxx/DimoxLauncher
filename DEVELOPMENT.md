# DimoxLauncher — Development Guide

DimoxLauncher is a cross-platform Minecraft launcher built with **C# / .NET 10** and
**Avalonia UI 11**. It targets a pixel-art launcher experience with genuine Microsoft
authentication, verified Mojang downloads, Fabric/Quilt/Forge/NeoForge support,
Modrinth content discovery and a 3D skin preview.

---

## 1. Requirements

| Tool | Version |
| --- | --- |
| .NET SDK | 10.0 or newer |
| OS | Windows 10/11, macOS 12+, or a Linux desktop with X11/Wayland |
| Runtime | Internet access for Mojang, Modrinth and Microsoft endpoints |

No external database or Java installation is bundled with the launcher. Java runtimes
are discovered from the system; Java 8/17/21+ can be selected per installation.

---

## 2. Build and run

```powershell
# from the repository root (the folder containing DimoxLauncher.slnx)
dotnet build DimoxLauncher.slnx -c Debug

# run
dotnet run --project DimoxLauncher\DimoxLauncher.csproj
```

A clean rebuild is useful after changing embedded resources:

```powershell
Get-Process DimoxLauncher -ErrorAction SilentlyContinue | Stop-Process -Force
dotnet clean DimoxLauncher.slnx -c Debug -v quiet
dotnet build DimoxLauncher.slnx -c Debug -v minimal
```

The executable is written to:

```
DimoxLauncher\bin\Debug\net10.0\DimoxLauncher(.exe)
```

### Data locations

| Data | Default path |
| --- | --- |
| Settings / database | `%APPDATA%\DimoxLauncher` on Windows, `~/.config/DimoxLauncher` on Linux, `~/Library/Application Support/DimoxLauncher` on macOS |
| Instances | `<data>\instances\<installation-id>` |
| Shared Minecraft files | `<data>\minecraft` |
| Skins and icons | `<data>\skins`, `<data>\icons` |
| Logs | `<data>\logs` |

Set `DIMOX_DATA_DIR` to relocate all launcher data (useful for portable builds and QA):

```powershell
$env:DIMOX_DATA_DIR = "$env:TEMP\dimox-test"
```

### Release publishing

```powershell
dotnet publish DimoxLauncher\DimoxLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
dotnet publish DimoxLauncher\DimoxLauncher.csproj -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true
dotnet publish DimoxLauncher\DimoxLauncher.csproj -c Release -r osx-arm64 --self-contained true -p:PublishSingleFile=true
```

---

## 3. Architecture

The solution intentionally uses **one project with folder modularity**. This keeps the
startup and DI wiring simple while still separating responsibilities clearly.

```
DimoxLauncher/
├─ App.axaml(.cs)              Application bootstrap, DI container, fatal-error window
├─ Program.cs                  Avalonia entry point
├─ Assets/                     Pixel fonts, launcher icons
├─ Controls/                   Custom controls (installation icon, crop editor, skin view)
├─ Converters/                 XAML value converters
├─ Database/                   SQLite bootstrap and repositories
├─ Localization/               LocalizationService, {loc:Tr} markup extension, Loc helpers
├─ Models/                     Settings, accounts, installations, downloads, Mojang DTOs
├─ Resources/Localization/     Embedded JSON dictionaries (en-US, ru-RU, zh-CN)
├─ Services/
│  ├─ Minecraft/               Manifest, install, loader, Java launch pipeline
│  ├─ MicrosoftAuthService     MSAL OAuth (system browser) + Xbox Live + Minecraft services
│  ├─ DownloadService          Resumable, SHA-1 verified download queue
│  ├─ InstallationArchive…     .dimox import/export
│  └─ …                        Settings, themes, icons, dialogs, notifications
├─ Themes/                     Colors, icons, fonts, control styles
├─ ViewModels/                 MVVM view models (CommunityToolkit.Mvvm)
└─ Views/                      Avalonia XAML views and dialogs
```

### Dependency injection

`App.OnFrameworkInitializationCompleted` builds a `Microsoft.Extensions.DependencyInjection`
container. Services, page view models and the main window view model are singletons.
Settings are loaded **before** localization and theme services so the first frame uses the
correct language and accent. `ValidateOnBuild` catches missing registrations at startup.

### Navigation

`MainWindowViewModel` owns navigation items and one page view model per destination.
Each page derives from `PageViewModelBase`, which provides localized `Title`/`Subtitle`
and automatically re-raises them when the language changes.

### Data

SQLite (`dimox.db`) stores installations, accounts and settings. Repositories use
`Microsoft.Data.Sqlite` directly; no ORM is required. Tokens are encrypted with
AES-256-GCM by `TokenProtector`; the random key is stored outside the database and is
restricted to the current user on Unix-like systems.

### Base skin and signed-in state

`Resources/Skins/DefaultSkin.png` is compiled as an `EmbeddedResource`, so it is always
available even on a fresh install or offline. `SkinService.GetBaseSkin()` returns those
bytes, `GetDefaultSkinAsync(SkinModel.Classic)` falls back to them whenever no skin file
is cached, and `EnsureInitializedAsync()` copies the PNG to `<data>\skins\defaults\dimox.png`
and registers it as the built-in **Dimox** library entry. This is a visual placeholder
only: it is shown on Home and on the empty Accounts page before sign-in, while the launcher
still requires a real Microsoft session for anything license-related. After sign-in the
Home page replaces it with the account skin; the built-in entry stays selectable.

The Home page has two explicit states. A guest sees `Home.Guest.*` with the base skin and
a **Войти через Microsoft** button. A signed-in account sees a green `Home.Success.*`
banner, the account name, the full Minecraft UUID, `Home.Skin.AccountLabel`, and the
localized profile chip. The banner is driven by the active account type: a Microsoft row
is only created after the Xbox → XSTS → Minecraft chain returns a Java profile, so a
failed sign-in never leaves a half-created account behind.

---

## 4. Minecraft pipeline

1. **Version manifest** — `MinecraftVersionService` downloads Mojang's
   `version_manifest_v2.json` with a disk cache and validates inheritance chains.
2. **Installation** — `MinecraftInstallService` resolves libraries, natives, assets and
   the client jar, then downloads every official file through `DownloadService` with
   SHA-1 verification.
3. **Loaders** — Fabric/Quilt profiles come from their meta APIs; Forge/NeoForge use the
   official installer CLI. Loader profiles inherit from the selected vanilla version.
4. **Launch** — `LaunchService` validates the installation, discovers a compatible Java
   runtime, builds the classpath and argument list, injects the Microsoft session, and
   records launch history. Crash output is scanned for common causes with localized hints.

---

## 5. Microsoft authentication (MSAL.NET)

DimoxLauncher uses **MSAL.NET 4.92.0** with the OAuth 2.0 **Authorization Code Flow + PKCE**
in the user's default browser. It is a **public client**: no client secret is used and
Device Code Flow is no longer part of the sign-in path.

### MICROSOFT ENTRA CONFIGURATION

| Setting | Value |
| --- | --- |
| Platform | **Mobile and desktop applications** |
| Authentication flow | Authorization Code Flow with PKCE (MSAL.NET) |
| Browser type | System default browser (`WithUseEmbeddedWebView(false)`) |
| Application type | Public client / native application |
| Exact Redirect URI | **`http://localhost`** |
| Authority | `https://login.microsoftonline.com/consumers` |
| Client ID | `appsettings.Local.json` → `MicrosoftAuth.ClientId` |
| Client secret | **None** |

Where to add the redirect URI:

1. Microsoft Entra admin center → **App registrations** → your application.
2. **Authentication** → **Add a platform** → **Mobile and desktop applications**.
3. Under **Custom redirect URIs** add exactly `http://localhost` and save.

Do **not** put `https://login.microsoftonline.com/common/oauth2/nativeclient` or
`msal{ClientId}://auth` in the code. The first may stay registered (MSAL.NET on
.NET Framework used it); the second is for broker/mobile scenarios. MSAL appends an
ephemeral port when it starts the loopback listener, and Microsoft ignores the port
when matching a `localhost` redirect URI. The official reply-URL rules allow `http://`
only for localhost and treat `http://localhost`, `http://localhost:1234` and similar
URIs as equivalent.

`XboxLive.signin` is requested as the delegated scope. MSAL adds `openid`, `profile`
and `offline_access` automatically; `offline_access` is what produces the refresh
token. No Client Secret and no admin consent are required for personal accounts.
The app registration must support **personal Microsoft accounts**; the `consumers`
authority signs in personal accounts only (Microsoft IDs, Xbox, Skype, etc.).

New Azure applications must also be submitted to Mojang for Minecraft API access at
<https://aka.ms/mce-reviewappid>. Without that approval, `api.minecraftservices.com`
returns **HTTP 403 Forbidden** on `POST /authentication/login_with_xbox` even after a
successful Microsoft and Xbox sign-in. The response body is `Invalid app registration,
see https://aka.ms/AppRegInfo`, and the launcher logs the status code and a truncated
body so the cause is visible. The Accounts page then shows
`Auth.MinecraftForbidden` and does not create a profile. Only the Mojang review removes
the block; retrying sign-in or changing scopes does not help. Because the failure
happens *after* MSAL, Xbox Live and XSTS succeed, a 403 here is **not** an Entra
redirect-URI or client-ID problem (that would surface earlier as `AADSTS50011` or an
MSAL error).

Local configuration (`DimoxLauncher/appsettings.Local.json`, ignored by Git):

```json
{
  "MicrosoftAuth": {
    "ClientId": "YOUR_APPLICATION_CLIENT_ID",
    "Authority": "https://login.microsoftonline.com/consumers"
  }
}
```

The Accounts page can also store a client ID in `settings.json`, but the local file
takes precedence when it is present.

### Token storage and refresh

- Microsoft refresh tokens stay inside the MSAL user token cache. MSAL does not
  expose them through `AuthenticationResult`, so the launcher never reads or copies
  them by hand.
- At rest the cache is serialized with `SerializeMsalV3`, base64-encoded, encrypted
  with `TokenProtector` (AES-256-GCM) and written atomically to
  `%APPDATA%\DimoxLauncher\msal.cache` (`msal.cache.tmp` → rename). On Unix-like
  systems the file is restricted to the current user (`0600`).
- Each account stores `MsalHomeAccountId` in SQLite (`accounts.msal_home_account_id`).
  Refresh uses `GetAccountAsync(homeAccountId)` followed by `AcquireTokenSilent`.
- `MsalUiRequiredException` and interaction-required errors surface as
  «Сессия Microsoft истекла. Войдите снова.».
- Removing an account calls `RemoveAsync` on the MSAL cache entry, clears the
  encrypted local tokens and then deletes the database row.
- Accounts created by the old device-code build still have an encrypted refresh token.
  `RefreshAccountAsync` falls back to the legacy refresh-token grant, so existing
  sessions keep working. A later browser sign-in upgrades the same row (matched by
  MSAL home account ID or Minecraft UUID) to the MSAL cache.

### Authentication chain

1. MSAL opens the system browser (Authorization Code + PKCE, loopback listener).
2. Microsoft token → Xbox Live (`user.auth.xboxlive.com/user/authenticate`).
3. Xbox token → XSTS (`xsts.auth.xboxlive.com/xsts/authorize`, relying party
   `rp://api.minecraftservices.com/`).
4. XSTS token → Minecraft services (`authentication/login_with_xbox`).
5. `GET /minecraft/profile` proves Java Edition ownership and returns the profile
   name, UUID, skin URL and skin model. A 404 means the account has no Java profile.
6. The active skin is downloaded into the launcher data directory for the 3D preview.

### Manual sign-in verification

1. Add `http://localhost` under **Mobile and desktop applications** in Entra.
2. Put the application (client) ID into `appsettings.Local.json` and build.
3. Open **Accounts → Sign in with Microsoft**. The default browser must open the
   Microsoft page; the launcher shows «Продолжите вход в браузере».
4. Finish sign-in in the browser. The launcher continues with Xbox Live, XSTS and
   Minecraft, then shows the profile card with name, UUID and skin.
5. Restart the launcher and press **Refresh** on the account. It must succeed without
   opening a browser, which proves the encrypted MSAL cache is loaded.
6. Remove the account. The MSAL entry must disappear from `msal.cache` and the card
   must vanish.
7. Check `%APPDATA%\DimoxLauncher\logs` for `MSAL public client configured ... with
   redirect URI http://localhost`.

**Status (2026-11-19):** the interactive browser sign-in was performed successfully in
this environment. MSAL returned a token through the system browser
(`AcquireTokenInteractive`, Authorization Code + PKCE), the account was written to the
encrypted cache, and XSTS authentication passed. The chain then stopped at
`authentication/login_with_xbox` with **HTTP 403**: the Azure application has not yet
been approved by Mojang for Minecraft API access. The launcher reports this as
`Auth.MinecraftForbidden` instead of a generic failure. Approval request:
<https://aka.ms/mce-reviewappid>. Until it is granted, Java Edition ownership cannot be
confirmed and the account card cannot be completed; this is an external approval, not a
code or configuration defect.

### Minecraft Java Edition license gate

Offline profiles are intentionally restricted. `AccountsViewModel` resolves a signed-in
Microsoft account, then calls `MicrosoftAuthService.VerifyJavaLicenseAsync`, which performs
a **live** request to `https://api.minecraftservices.com/minecraft/profile`:

| Response | Meaning | Offline profile |
| --- | --- | --- |
| `200` with a profile | Java Edition is owned | allowed after the check |
| `404` | No Minecraft profile / no license | blocked |
| Network error, timeout, `401`, `5xx` | License not confirmed | blocked |

The result is stored on `Account.OwnsJavaLicense` and `Account.LicenseVerifiedUtc` for
display and diagnostics, but **cached state is never trusted for creation**: every
`CreateOfflineAccountCommand` repeats the live check. An offline account is created only
when a Microsoft account with a genuine session passes that check. Existing accounts are
never deleted or invalidated by this rule.

Messages are localized in all three dictionaries:

- No Microsoft sign-in: `Accounts.Offline.RequiresMicrosoft` — «Сначала войдите в аккаунт Microsoft».
- No license: `Accounts.Offline.LicenseRequired` — «Для создания оффлайн-аккаунта необходима лицензия Minecraft Java Edition».
- Network/check failure: `Accounts.Offline.LicenseCheckFailed`; the account is treated as unlicensed.

`AccountsViewModel` also watches `OwnsJavaLicense` / `LicenseVerifiedUtc` changes so the
gate and the account-card badge update immediately after a background check.

---

## 6. Content policy: Vanilla vs. mod loaders

`ContentPolicyService` is the single authority for which content may be active:

- `ContentPolicyService.IsBlockedForLoader(loader, type)` returns true for mods and shader
  packs when the loader is `Vanilla`.
- `ApplyLoaderAsync(installation, loader)` disables every active mod and shader pack when
  switching to Vanilla. Files are **renamed to `<name>.disabled`**, never deleted; the
  `dimox-content.json` index keeps titles, versions, Modrinth project IDs, dependencies
  and source information.
- When switching from Vanilla to Fabric, Forge, NeoForge or Quilt, the service evaluates
  every disabled mod and shader pack with `ModCompatibilityService.EvaluateAsync` and
  returns two lists: **compatible** (can be re-enabled) and **incompatible** (blocked with
  a reason). Nothing is enabled automatically; `EnableCompatibleAsync` runs only after an
  explicit user action.
- Shader packs require Iris (Fabric/Quilt) or Oculus (Forge); without it they remain in
  the incompatible list.

Enforcement exists at every layer, not only in XAML:

1. `InstallationEditorViewModel` applies the policy when an instance is opened, when the
   loader changes, and before saving a Vanilla instance. Rapid loader changes are
   serialized and re-applied until the result matches the current selection.
2. `EditorContentTabViewModel` blocks Modrinth search/install, local import, updates and
   enabling; it shows the warning `Content.Vanilla.Blocked`.
3. `ContentIndexService.ToggleAsync` refuses to re-enable a mod or shader while the
   installation is Vanilla. It also preserves the rename contract (fixes the former
   `.disabled.disabled` path when re-enabling a file).
4. `ContentManagerService` blocks install, import and update through `EnsureTypeAllowed`.
5. `InstallationsViewModel.VerifyLaunchContentAsync` runs before every launch (including
   launch-after-install):
   - Vanilla: applies the policy first, so the game always starts without mods or shaders;
     if files were disabled, a toast explains what happened.
   - Modded: rejects a missing Minecraft version or loader version, then checks active
     mods, shader support and dependencies. Errors require an explicit “launch anyway”
     confirmation; warnings are reported without blocking the launch.
   - A failed metadata read asks for confirmation instead of silently claiming success.

All checks are asynchronous; the UI thread is never blocked.

---

## 7. Localization workflow

Languages: **English (en-US)**, **Russian (ru-RU)** and **Simplified Chinese (zh-CN)**.

Dictionaries live in `Resources/Localization/Strings.<culture>.json` and are embedded in
the main assembly. The `<WithCulture="false">` metadata in `DimoxLauncher.csproj` is
**required**; otherwise MSBuild moves the JSON into satellite assemblies and runtime
lookup fails (the UI then shows raw keys).

Adding a string:

1. Add the key to **all three** dictionaries (English is the fallback).
2. Use `{loc:Tr Key=Your.Key}` in XAML or `Loc.T("Your.Key")` / `Loc.F(...)` in C#.
3. For pluralized text use `.One`, `.Few`, `.Many`, `.Other` suffixes and `Loc.P(key, count)`.
4. Rebuild and verify with the parity check:

```powershell
$files = @('en-US','ru-RU','zh-CN')
$maps = @{}
foreach ($f in $files) {
  $maps[$f] = Get-Content "DimoxLauncher\Resources\Localization\Strings.$f.json" -Raw | ConvertFrom-Json
}
$en = $maps['en-US'].PSObject.Properties
foreach ($f in $files | Where-Object { $_ -ne 'en-US' }) {
  $other = $maps[$f].PSObject.Properties
  $missing = @($en.Name | Where-Object { $other.Name -notcontains $_ })
  $extra   = @($other.Name | Where-Object { $en.Name -notcontains $_ })
  "$f missing=$($missing.Count) extra=$($extra.Count)"
}
```

Language selection follows this order:

1. A saved manual choice in `AppSettings.Language`.
2. Otherwise the OS UI culture (Russian → `ru-RU`, Chinese → `zh-CN`, everything else → `en-US`).
3. Switching in **Settings → Language** applies instantly, without restart, and persists.

Font chains in `Themes/Fonts.axaml` combine the bundled pixel/Inter fonts with system
CJK and Latin fallbacks so Cyrillic and Simplified Chinese render correctly on all
platforms. Avoid fixed-width layouts around translated labels; prefer `TextWrapping`,
`TextTrimming`, `MinWidth` and grid star sizing.

---

## 8. Features and status

### Working

- Custom window chrome, sidebar navigation, toasts and pixel-art theme.
- Settings: theme, accent palette, language, paths, Java, memory defaults, download
  concurrency, Microsoft client ID, launcher behavior.
- Installations: cards, filters/search, create/edit/duplicate/delete, `.dimox`
  import/export, custom icons and crops, verified install/repair, launch monitoring,
  crash hints.
- Minecraft core: manifest, inheritance, libraries/natives/assets, Java discovery,
  install/repair, Fabric/Quilt/Forge/NeoForge, launch argument resolution.
- Localization: English, Russian, Simplified Chinese with live switching and OS detection.
- Download queue with pause/resume/cancel/retry, SHA-1 checks and progress reporting.
- Accounts: Microsoft sign-in through MSAL.NET in the system browser (Authorization
  Code + PKCE), encrypted MSAL token cache, multiple profiles, silent refresh, sign-out
  and active-account selection. Offline profiles require a live confirmed Minecraft
  Java Edition license and show the verification state on each account card.
- Vanilla content policy: mods and shader packs are disabled by renaming to `.disabled`
  when Vanilla is selected, blocked in every service and UI command, evaluated when
  switching to Fabric/Quilt/Forge/NeoForge, and reported as compatible/incompatible
  without automatic re-enabling.
- Launch preflight validates the Minecraft version, loader version, active mods, shader
  support and dependencies; Vanilla always starts without mods or shaders.
- Home: active profile, quick launch, live skin preview and recent activity. Before
  sign-in it shows the embedded base skin, a guest panel with a Microsoft call-to-action,
  and a dedicated success banner with the profile UUID after sign-in.
- Versions: Mojang manifest browser with release/snapshot filters and one-click
  installation creation.
- Downloads: live queue view with controls and failure details.
- Content (Mods) and Browse: Modrinth search, project details, versions, dependency
  resolution and installation into a target instance.
- 3D skin preview with the embedded base skin, built-in library entries and custom skin
  import.

### Roadmap / known gaps

- [ ] **Mojang app review for Minecraft API access** — requested at
  <https://aka.ms/mce-reviewappid>. Until approved, `login_with_xbox` returns HTTP 403
  (`Invalid app registration`) and no Microsoft account can finish sign-in.
- [ ] Shared “Dimox” Azure client ID (requires a registered public client).
- [ ] Modrinth pack (`.mrpack`) import/export.
- [ ] Automatic Java runtime download (Adoptium).
- [ ] Launcher self-update via `UpdateFeedUrl`.
- [ ] Crash report viewer and log upload.
- [ ] Automated UI smoke tests across all three languages.
- [ ] Code signing and packaged installers (MSI/DMG/AppImage).

Anything not listed under **Working** is a stub or partially implemented; treat the
`DEVELOPMENT.md` and the view models as the source of truth for current state.

---

## 9. QA checklist

After a feature change:

1. `dotnet build DimoxLauncher.slnx -c Debug -v minimal` → **0 warnings, 0 errors**.
2. Offline gate: without Microsoft sign-in the Create button stays disabled and
   «Сначала войдите в аккаунт Microsoft» is shown.
3. Offline gate: a Microsoft account without Java Edition shows
   «Для создания оффлайн-аккаунта необходима лицензия Minecraft Java Edition».
   Disconnect the network and confirm the check fails closed (no creation).
4. Offline gate: after a successful license check, create a profile and confirm the
   creation repeats the live check instead of trusting the cached badge.
5. Switch an installation with active content to **Vanilla**: the warning appears, mods
   and shaders become disabled, and `mods/*.jar.disabled` / `shaderpacks/*.zip.disabled`
   still exist. Search, import, update and enable must be blocked.
6. Restart the launcher and reopen the instance: files remain disabled and the index
   keeps Modrinth IDs, titles and sources.
7. Switch to Fabric, Forge, NeoForge and Quilt: no file is enabled automatically; the
   report lists compatible and incompatible entries with reasons; enabling a compatible
   file renames it back.
8. Launch a Vanilla instance with disabled content and verify the game folder contains no
   active mods or shader packs.
9. Launch a modded instance with a known incompatible mod: the preflight asks for
   confirmation before starting; warnings alone do not block the launch.
10. Launch the app and visit every page in **English, Russian and Chinese**; confirm no raw
    localization keys and no clipped labels.
11. Test language switch and restart persistence.
12. Check `%APPDATA%\DimoxLauncher\logs` for unexpected warnings.
13. Update this document if behavior, commands or status changed.
14. MSAL sign-in: the default browser opens, the password stays in the browser, and the
    account card appears after the Xbox/Minecraft chain.
15. MSAL cache: restart the launcher, press **Refresh**, and confirm no browser is needed.
16. MSAL sign-out: remove a Microsoft account and confirm `msal.cache` no longer contains
    its home account ID and the account row is gone.
17. Guest state: on a clean `DIMOX_DATA_DIR` the Home page shows the base skin, the guest
    panel and the Microsoft button; the Accounts empty state shows the same 3D base skin.
18. 403 diagnosis: if sign-in stops at Minecraft, confirm the log contains
    `Minecraft login failed: Forbidden` with the status code and body, the UI shows the
    `Auth.MinecraftForbidden` message, and no account row was created. Do not “fix” this
    by changing scopes or redirect URIs.

---

## 10. Verification log

### 2026-11-19 — base skin, signed-in state and Minecraft 403 diagnosis

- Embedded `Resources/Skins/DefaultSkin.png` (real 64×64 PNG, 2471 bytes) as an
  `EmbeddedResource`; `SkinService.GetBaseSkin()` serves it, and the Classic default
  fallback returns exactly the same bytes.
- `EnsureInitializedAsync()` registers the PNG as the built-in **Dimox** entry in
  `skins/defaults/dimox.png`; the library lists it with `BuiltIn=true` and
  `SkinModel.Classic`.
- Home and Accounts now render the base skin before sign-in. Home has a guest panel and a
  separate success banner (name, UUID, localized chip, profile shortcut). The profile
  UUID moved to its own full-width row so it no longer clips.
- `dotnet build DimoxLauncher.slnx -c Debug -v minimal`: **0 warnings, 0 errors**.
- Integration harness: **33/33 checks passed**, including the 64×64 PNG header check,
  byte-identical Classic fallback and built-in library registration.
- Localization parity: en-US / ru-RU / zh-CN each contain **990 keys**, 0 missing,
  0 extra. New keys: `Home.Guest.*`, `Home.Success.*`, `Accounts.Empty.BaseSkin`,
  `Auth.MinecraftForbidden`, `Home.Skin.BaseFallbackLabel`.
- Real interactive Microsoft sign-in: **performed**. The log shows MSAL acquired a token
  through the system browser (`DurationTotalInMs: 32506`) and the account entered the
  encrypted cache. The chain then failed at `authentication/login_with_xbox` with
  `Forbidden` (403). The response body (`Invalid app registration, see
  https://aka.ms/AppRegInfo`) was logged through the new diagnostic path.
- Visual smoke test with isolated `DIMOX_DATA_DIR`: the process stayed alive, the guest
  state rendered the base skin, and a seeded preview profile rendered the success banner,
  UUID and account label. The seeded profile wrote only placeholder tokens to a throwaway
  directory; it is not evidence of a completed Minecraft login.
- Conclusion: the 403 is external. The Azure app must pass Mojang review
  (<https://aka.ms/mce-reviewappid>); no code change can bypass it.

### 2026-11-18 — MSAL.NET browser sign-in

- Added `Microsoft.Identity.Client` 4.92.0; the device-code implementation was replaced
  by Authorization Code Flow + PKCE in the system browser.
- `dotnet build DimoxLauncher.slnx -c Debug -v minimal`: **0 warnings, 0 errors**.
- Integration harness: **30/30 checks passed**, including:
  - the real MSAL application built by `MicrosoftAuthService` reports the exact
    redirect URI `http://localhost`, the `consumers` authority and no client secret;
  - MSAL logging forwards only errors to the launcher log;
  - the MSAL cache payload is encrypted with AES-256-GCM and round-trips;
  - `MsalHomeAccountId` alone marks a refreshable Microsoft session, while legacy
    encrypted refresh tokens still work;
  - a database created with the previous schema gains `msal_home_account_id` in place
    and persists the value through `AccountRepository`.
- Application smoke test with an isolated `DIMOX_DATA_DIR`: the process stayed alive,
  settings and app state loaded, no startup errors.
- Localization parity: en-US / ru-RU / zh-CN each contain 978 keys, 0 missing, 0 extra.
- Real browser sign-in against Microsoft was **not** performed in this environment at the
  time. The manual checklist in section 5 remains the acceptance test; the 2026-11-19
  entry records the first successful interactive MSAL token acquisition.

### 2026-11-18 — license gate and Vanilla content policy

- `dotnet build DimoxLauncher.slnx -c Debug -v minimal`: **0 warnings, 0 errors**.
- Application smoke test with an isolated `DIMOX_DATA_DIR`: process stayed alive, settings
  and state loaded, no startup errors.
- Integration harness against the real `ContentIndexService`, `ContentManagerService`,
  `ModCompatibilityService`, `ContentPolicyService` and `MicrosoftAuthService`:
  - Vanilla disabled 1 mod and 1 shader pack and preserved both as `.disabled`.
  - Re-enabling through `ContentIndexService` was rejected while Vanilla.
  - Local import was rejected while Vanilla.
  - Switching to Fabric reported the compatible mod and kept the shader blocked without
    Iris; nothing was enabled automatically.
  - Enabling the compatible mod renamed it back; the shader stayed disabled.
  - A fresh `ContentIndexService` reload preserved the enabled/disabled state.
  - An offline profile and a Microsoft account without a session could not obtain a
    verified license.
  - The real `InstallationEditorViewModel` (the object the editor window binds to)
    disabled both files for Vanilla, showed the warning and policy message, hid the
    restore report, then reported one compatible and one incompatible file after
    switching to Fabric without re-enabling anything.
- Runtime window smoke test: the application started with a seeded Fabric installation,
  `InstallationsViewModel.OpenEditorAsync` opened the real `InstallationEditorWindow`,
  the window bound to the view model (`Loader=Fabric`, localized title) and closed
  cleanly.
- Fixed during testing: `ContentIndexService.ToggleAsync` resolved the base path with
  `target.Enabled`, producing a `.disabled.disabled` lookup when re-enabling content.
- Localization parity check: en-US / ru-RU / zh-CN each contain 981 keys, 0 missing,
  0 extra.

