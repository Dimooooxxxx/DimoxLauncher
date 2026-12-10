using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Services;
using DimoxLauncher.Services.Content;
using DimoxLauncher.Services.Minecraft;
using DimoxLauncher.Utilities;

namespace DimoxLauncher.ViewModels;

/// <summary>
/// The installation workspace: cards, filters, lifecycle actions, verified installs and
/// launching. Long-running work is surfaced as a cancellable banner instead of blocking.
/// </summary>
public partial class InstallationsViewModel : PageViewModelBase
{
    private readonly AppState _appState;
    private readonly SettingsService _settings;
    private readonly NotificationService _notifications;
    private readonly MinecraftVersionService _versions;
    private readonly MinecraftInstallService _installs;
    private readonly ModLoaderService _loaders;
    private readonly JavaService _java;
    private readonly LaunchService _launch;
    private readonly MicrosoftAuthService _auth;
    private readonly InstallationArchiveService _archive;
    private readonly IconService _icons;
    private readonly DialogService _dialogs;
    private readonly AppPaths _paths;
    private readonly IAppLogger _logger;
    private readonly WorldService _worlds;
    private readonly ScreenshotService _screenshots;
    private readonly ServerListService _servers;
    private readonly ContentIndexService _contentIndex;
    private readonly ContentManagerService _content;
    private readonly ModCompatibilityService _compatibility;
    private readonly ContentPolicyService _policy;
    private readonly ModrinthClient _modrinth;
    private readonly CurseForgeClient _curseForge;
    private readonly ModpackInstallService _modpacks;
    private readonly HttpClientService _http;

    public ObservableCollection<InstallationCardViewModel> AllCards { get; } = new();
    private readonly HashSet<string> _installedIds = new(StringComparer.OrdinalIgnoreCase);
    private MinecraftLaunchSession? _session;
    private string? _runningInstallationId;
    private string _activeFilter = "all";
    private CancellationTokenSource? _operationToken;
    private bool _suppressSelectionSync;

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private bool _isWorking;
    [ObservableProperty] private string _workTitle = Loc.T("Common.Working");
    [ObservableProperty] private string _workMessage = string.Empty;
    [ObservableProperty] private bool _canCancelWork;
    [ObservableProperty] private bool _isGameRunning;
    [ObservableProperty] private string? _runningInstallationName;

    public InstallationsViewModel(AppState appState, SettingsService settings, NotificationService notifications,
        MinecraftVersionService versions, MinecraftInstallService installs, ModLoaderService loaders, JavaService java,
        LaunchService launch, InstallationArchiveService archive, IconService icons, DialogService dialogs, AppPaths paths,
        IAppLogger logger, MicrosoftAuthService auth, WorldService worlds, ScreenshotService screenshots,
        ServerListService servers, ContentIndexService contentIndex, ContentManagerService content,
        ModCompatibilityService compatibility, ContentPolicyService policy, ModrinthClient modrinth,
        CurseForgeClient curseForge, ModpackInstallService modpacks, HttpClientService http)
        : base("Nav.Installations", "Page.Installations.Subtitle")
    {
        _appState = appState;
        _settings = settings;
        _notifications = notifications;
        _versions = versions;
        _installs = installs;
        _loaders = loaders;
        _java = java;
        _launch = launch;
        _auth = auth;
        _archive = archive;
        _icons = icons;
        _dialogs = dialogs;
        _paths = paths;
        _logger = logger;
        _worlds = worlds;
        _screenshots = screenshots;
        _servers = servers;
        _contentIndex = contentIndex;
        _content = content;
        _compatibility = compatibility;
        _policy = policy;
        _modrinth = modrinth;
        _curseForge = curseForge;
        _modpacks = modpacks;
        _http = http;

        _appState.SelectionChanged += (_, _) => SyncSelection();
    }

    public ObservableCollection<InstallationCardViewModel> VisibleCards { get; } = new();

    public bool HasInstallations => AllCards.Count > 0;
    public bool HasNoInstallations => AllCards.Count == 0;
    public bool HasNoMatches => AllCards.Count > 0 && VisibleCards.Count == 0;
    public bool HasVisibleCards => VisibleCards.Count > 0;
    public bool IsAllFilter => _activeFilter == "all";
    public bool IsReadyFilter => _activeFilter == "ready";
    public bool IsSetupFilter => _activeFilter == "setup";
    public bool IsModdedFilter => _activeFilter == "modded";
    public int AllCount => AllCards.Count;
    public int ReadyCount => AllCards.Count(card => card.IsInstalled && card.IsEnabled);
    public int SetupCount => AllCards.Count(card => !card.IsInstalled);
    public int ModdedCount => AllCards.Count(card => card.IsModded);
    public bool HasSetup => SetupCount > 0;
    public string ReadyLabel => Loc.F("Installations.ReadyCount", ReadyCount);
    public string SetupLabel => Loc.F("Installations.SetupCount", SetupCount);
    public string CountSummary => Loc.P("Installations.Count", AllCards.Count);
    public string VisibleSummary => VisibleCards.Count == AllCards.Count
        ? CountSummary
        : Loc.F("Installations.VisibleOf", VisibleCards.Count, AllCards.Count);
    public string RunningBanner => _runningInstallationId is null
        ? string.Empty
        : Loc.F("Installations.RunningBanner", RunningInstallationName);

    public override async Task OnNavigatedToAsync(CancellationToken cancellationToken = default)
    {
        if (IsWorking) return;
        await ReloadAsync(cancellationToken);
    }

    public Task OpenEditorAsync(Installation? installation) => ShowEditorAsync(installation);
    public Task SelectCardFromHomeAsync(InstallationCardViewModel card) => SelectCardAsync(card);
    public Task PrimaryActionForAsync(InstallationCardViewModel card) => PrimaryActionAsync(card);

    protected override void OnLanguageChanged(object? sender, EventArgs e)
    {
        base.OnLanguageChanged(sender, e);
        OnPropertyChanged(nameof(CountSummary));
        OnPropertyChanged(nameof(VisibleSummary));
        OnPropertyChanged(nameof(RunningBanner));
        OnPropertyChanged(nameof(ReadyLabel));
        OnPropertyChanged(nameof(SetupLabel));
    }

    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _appState.ReloadInstallationsAsync(cancellationToken);
            await RefreshInstalledIdsAsync(cancellationToken);
            RebuildCards();
        }
        catch (Exception ex)
        {
            _logger.Error("Could not refresh installations.", ex, "Installations");
            _notifications.Error(L("Installations.CouldNotRefreshTitle"), ex.Message);
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsWorking) return;
        await ReloadAsync();
        _notifications.Show(L("Installations.RefreshedTitle"),
            ReadyCount == 1 ? L("Installations.RefreshedOne") : Loc.F("Installations.RefreshedMany", ReadyCount),
            NotificationKind.Info);
    }

    [RelayCommand]
    private void SetFilter(string? filter)
    {
        var value = filter is "ready" or "setup" or "modded" ? filter : "all";
        if (_activeFilter == value) return;
        _activeFilter = value;
        RaiseFilterProperties();
        ApplyFilter();
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = string.Empty;
        SetFilter("all");
    }

    [RelayCommand]
    private async Task NewInstallationAsync()
    {
        if (IsWorking) return;
        await ShowEditorAsync(null);
    }

    [RelayCommand]
    private async Task EditAsync(InstallationCardViewModel? card)
    {
        if (card is null || IsWorking) return;
        await SelectCardAsync(card);
        await ShowEditorAsync(card.Installation);
    }

    [RelayCommand]
    private async Task SelectCardAsync(InstallationCardViewModel? card)
    {
        if (card is null) return;
        try
        {
            _suppressSelectionSync = true;
            await _appState.SelectInstallationAsync(card.Installation);
        }
        finally
        {
            _suppressSelectionSync = false;
        }
        SyncSelection();
    }

    [RelayCommand]
    private async Task PrimaryActionAsync(InstallationCardViewModel? card)
    {
        if (card is null) return;
        if (card.IsRunning)
        {
            StopGame();
            return;
        }

        if (!card.IsInstalled)
        {
            await InstallCoreAsync(card, launchAfterInstall: false);
            return;
        }

        await LaunchAsync(card);
    }

    [RelayCommand]
    private async Task InstallAsync(InstallationCardViewModel? card)
    {
        if (card is null || IsWorking) return;
        await InstallCoreAsync(card, launchAfterInstall: false);
    }

    [RelayCommand]
    private async Task RepairAsync(InstallationCardViewModel? card)
    {
        if (card is null || IsWorking) return;
        await InstallCoreAsync(card, launchAfterInstall: false, repair: true);
    }

    [RelayCommand]
    private Task LaunchAsync(InstallationCardViewModel? card)
        => LaunchCoreAsync(card, quickPlayAddress: null);

    public async Task<bool> LaunchForCoopAsync(Installation installation, string? quickPlayMultiplayerAddress = null)
    {
        await ReloadAsync();
        var card = AllCards.FirstOrDefault(c => c.Id == installation.Id);
        if (card is null) return false;
        return await LaunchCoreAsync(card, quickPlayMultiplayerAddress);
    }

    private async Task<bool> LaunchCoreAsync(InstallationCardViewModel? card, string? quickPlayAddress)
    {
        if (card is null || IsWorking) return false;
        if (card.IsRunning)
        {
            StopGame();
            return false;
        }

        if (IsGameRunning)
        {
            _notifications.Warning(L("Installations.RunningAlreadyTitle"), L("Installations.RunningAlreadyBody"));
            return false;
        }

        if (!card.IsInstalled)
        {
            await InstallCoreAsync(card, launchAfterInstall: true, repair: false, quickPlayAddress: quickPlayAddress);
            return IsGameRunning;
        }

        var account = _appState.ActiveAccount;
        if (account is null)
        {
            _notifications.Error(L("Installations.SignInRequiredTitle"), L("Installations.SignInRequiredBody"));
            return false;
        }

        await SelectCardAsync(card);
        try
        {
            if (!await VerifyLaunchContentAsync(card))
                return false;

            var sessionInfo = await PrepareSessionAsync(account);
            card.BeginOperation(L("Installations.Starting"));
            WorkTitle = Loc.F("Installations.LaunchingTitle", card.Name);
            WorkMessage = L("Installations.Validating");
            var session = await _launch.StartAsync(card.Installation, sessionInfo,
                quickPlayMultiplayerAddress: quickPlayAddress);
            _session = session;
            _runningInstallationId = card.Id;
            card.IsRunning = true;
            card.FinishOperation();
            IsGameRunning = true;
            RunningInstallationName = card.Name;
            OnPropertyChanged(nameof(RunningBanner));
            _notifications.Success(L("Installations.LaunchingTitleShort"), $"{card.Name} · {card.VersionLabel}");
            if (_settings.Settings.MinimizeLauncherOnLaunch)
                _dialogs.MinimizeMainWindow();
            MonitorSession(card.Id, card.Name, session);
            return true;
        }
        catch (AuthenticationRequiredException ex)
        {
            _notifications.Error(L("Installations.SignInAgainTitle"), ex.Message);
        }
        catch (MicrosoftAuthException ex)
        {
            _notifications.Error(L("Installations.SignInAgainTitle"), ex.Message);
        }
        catch (LaunchValidationException ex)
        {
            _notifications.Error(L("Installations.CannotLaunchTitle"), ex.Message);
            await RefreshInstalledIdsAsync();
            ApplyInstalledState(card);
        }
        catch (JavaIncompatibleException ex)
        {
            _notifications.Error(L("Installations.JavaIncompatibleTitle"), ex.Message);
        }
        catch (Exception ex)
        {
            _logger.Error($"Launch failed for {card.Name}.", ex, "Launch");
            _notifications.Error(L("Installations.LaunchFailedTitle"), ex.Message);
        }
        finally
        {
            if (!card.IsRunning)
                card.FinishOperation();
            ClearWorkStateIfIdle();
        }
        return false;
    }

    [RelayCommand]
    private void StopGame()
    {
        var session = _session;
        if (session is null) return;
        session.Stop();
        _notifications.Show(L("Installations.StoppingTitle"), L("Installations.StoppingBody"), NotificationKind.Warning);
    }

    [RelayCommand]
    private void CancelWork()
    {
        try { _operationToken?.Cancel(); } catch { }
    }

    [RelayCommand]
    private async Task DuplicateAsync(InstallationCardViewModel? card)
    {
        if (card is null || IsWorking) return;
        if (card.IsRunning)
        {
            _notifications.Warning(L("Installations.StopFirstTitle"), L("Installations.StopBeforeDuplicate"));
            return;
        }

        card.BeginOperation(L("Installations.Duplicating"));
        IsWorking = true;
        WorkTitle = L("Installations.DuplicateTitle");
        WorkMessage = L("Installations.DuplicateBody");
        try
        {
            var clone = card.Installation.Clone();
            clone.Name = UniqueName(card.Installation.Name + " " + L("Installations.CopySuffix"));
            clone.GameDirectory = _paths.GetInstanceDirectory(clone.Id);
            clone.VersionId = card.Installation.VersionId;
            clone.LastPlayedUtc = null;
            await _appState.AddInstallationAsync(clone);
            var stats = await _archive.CopyContentAsync(card.Installation.GameDirectory, clone.GameDirectory);
            await RefreshInstalledIdsAsync();
            RebuildCards();
            _notifications.Success(L("Installations.DuplicatedTitle"),
                Loc.F("Installations.DuplicatedMessage", clone.Name, stats.Files, Format.Bytes(stats.Bytes)));
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not duplicate {card.Name}.", ex, "Installations");
            _notifications.Error(L("Installations.DuplicateFailedTitle"), ex.Message);
        }
        finally
        {
            card.FinishOperation();
            IsWorking = false;
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(InstallationCardViewModel? card)
    {
        if (card is null || IsWorking) return;
        if (card.IsRunning)
        {
            _notifications.Warning(L("Installations.StopFirstTitle"), L("Installations.StopBeforeDelete"));
            return;
        }

        var result = await _dialogs.ConfirmWithOptionAsync(
            Loc.F("Installations.DeleteTitle", card.Name),
            L("Installations.DeleteBody"),
            L("Installations.DeleteConfirm"), L("Installations.DeleteCancel"), destructive: true,
            optionLabel: L("Installations.DeleteOption"), optionDefault: false);

        if (!result.Confirmed) return;

        IsWorking = true;
        WorkTitle = L("Installations.DeletingTitle");
        WorkMessage = card.Name;
        try
        {
            await _appState.DeleteInstallationAsync(card.Installation, result.OptionChecked);
            if (!string.IsNullOrWhiteSpace(card.Installation.IconPath) &&
                card.Installation.IconPath.StartsWith(_paths.IconsDirectory, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(card.Installation.IconPath); } catch { }
            }
            RebuildCards();
            _notifications.Success(L("Installations.DeletedTitle"),
                result.OptionChecked ? L("Installations.DeletedFiles") : L("Installations.LeftFiles"));
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not delete {card.Name}.", ex, "Installations");
            _notifications.Error(L("Installations.DeleteFailedTitle"), ex.Message);
        }
        finally
        {
            IsWorking = false;
        }
    }

    [RelayCommand]
    private async Task ExportAsync(InstallationCardViewModel? card)
    {
        if (card is null || IsWorking) return;
        if (card.IsRunning)
        {
            _notifications.Warning(L("Installations.StopFirstTitle"), L("Installations.StopBeforeExport"));
            return;
        }

        var destination = await _dialogs.PickExportDestinationAsync(card.Name);
        if (string.IsNullOrWhiteSpace(destination)) return;

        card.BeginOperation(L("Installations.Exporting"));
        IsWorking = true;
        WorkTitle = L("Installations.ExportTitle");
        WorkMessage = L("Installations.ExportBody");
        try
        {
            var result = await _archive.ExportAsync(card.Installation, destination);
            _notifications.Success(L("Installations.ExportedTitle"),
                Loc.F("Installations.ExportedMessage", Path.GetFileName(result.Path), result.FileCount, Format.Bytes(result.TotalBytes)));
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not export {card.Name}.", ex, "Archive");
            _notifications.Error(L("Installations.ExportFailedTitle"), ex.Message);
        }
        finally
        {
            card.FinishOperation();
            IsWorking = false;
        }
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        if (IsWorking) return;
        var path = await _dialogs.PickInstallationArchiveAsync();
        if (string.IsNullOrWhiteSpace(path)) return;

        IsWorking = true;
        WorkTitle = L("Installations.ImportTitle");
        WorkMessage = L("Installations.ImportBody");
        try
        {
            var result = await _archive.ImportAsync(path, _appState.Installations.Select(i => i.Name));
            await _appState.AddInstallationAsync(result.Installation);
            await RefreshInstalledIdsAsync();
            RebuildCards();
            _notifications.Success(L("Installations.ImportedTitle"),
                Loc.F("Installations.ImportedMessage", result.Installation.Name, result.FileCount));
        }
        catch (Exception ex)
        {
            _logger.Error($"Import failed for {path}.", ex, "Archive");
            _notifications.Error(L("Installations.ImportFailedTitle"), ex.Message);
        }
        finally
        {
            IsWorking = false;
        }
    }

    [RelayCommand]
    private async Task ImportModpackAsync()
    {
        if (IsWorking) return;
        var browser = new ModpackBrowserViewModel(_modrinth, _versions, _modpacks, _http, _notifications, _logger);
        await _dialogs.ShowModpackBrowserAsync(browser);
        await RefreshInstalledIdsAsync();
        RebuildCards();
        if (browser.LastImportedInstallation is { } imported)
        {
            var card = AllCards.FirstOrDefault(c => c.Id == imported.Id);
            if (card is not null)
                await SelectCardAsync(card);
        }
    }

    [RelayCommand]
    private void OpenFolder(InstallationCardViewModel? card)
    {
        if (card is null) return;
        _dialogs.OpenFolder(card.GameDirectory);
    }

    private async Task ShowEditorAsync(Installation? existing)
    {
        var editor = new InstallationEditorViewModel(_settings, _versions, _loaders, _java, _icons, _dialogs, _paths,
            _notifications, _screenshots, _worlds, _servers, _contentIndex, _content, _compatibility, _policy,
            _modrinth, _curseForge, _http, _logger, existing);
        var result = await _dialogs.ShowInstallationEditorAsync(editor);
        if (result is null) return;

        try
        {
            await _appState.AddInstallationAsync(result.Installation);
            await RefreshInstalledIdsAsync();
            RebuildCards();
            var card = AllCards.FirstOrDefault(c => c.Id == result.Installation.Id);
            if (card is not null)
                await SelectCardAsync(card);

            _notifications.Success(existing is null ? L("Installations.CreatedTitle") : L("Installations.SavedTitle"),
                $"{result.Installation.Name} · {result.Installation.VersionLabel}");

            if (result.InstallNow && card is not null)
                await InstallCoreAsync(card, launchAfterInstall: false);
        }
        catch (Exception ex)
        {
            _logger.Error("Could not save the installation.", ex, "Installations");
            _notifications.Error(L("Installations.CouldNotSaveTitle"), ex.Message);
        }
    }

    private async Task InstallCoreAsync(InstallationCardViewModel card, bool launchAfterInstall, bool repair = false,
        string? quickPlayAddress = null)
    {
        if (IsWorking) return;
        var installation = card.Installation;
        card.BeginOperation(repair ? L("Installations.Repairing") : L("Installations.Installing"));
        IsWorking = true;
        CanCancelWork = true;
        WorkTitle = repair
            ? Loc.F("Installations.RepairTitle", card.Name)
            : Loc.F("Installations.InstallTitle", card.Name);
        WorkMessage = L("Installations.PreparingMetadata");
        _operationToken = new CancellationTokenSource();
        var token = _operationToken.Token;
        var progress = new Progress<string>(message =>
        {
            WorkMessage = message;
            card.BusyMessage = message;
        });

        try
        {
            LoaderInstallResult? loaderResult = null;
            if (installation.Loader == ModLoaderType.Vanilla)
            {
                var result = await _installs.InstallVanillaAsync(installation.MinecraftVersion, false, progress, token);
                installation.VersionId = result.VersionId;
                WorkMessage = result.AlreadyInstalled
                    ? L("Installations.AlreadyInstalled")
                    : Loc.F("Installations.InstalledFiles", result.FileCount, Format.Bytes(result.TotalBytes));
            }
            else
            {
                loaderResult = await _installs.InstallLoaderAsync(installation, installation.LoaderVersion, progress, token);
                installation.VersionId = loaderResult.VersionId;
            }

            await _appState.UpdateInstallationAsync(installation, token);
            await RefreshInstalledIdsAsync(token);
            ApplyInstalledState(card);
            if (loaderResult?.Warning is { } warning)
                _notifications.Warning(L("Installations.InstalledWithWarningsTitle"), warning);
            else
                _notifications.Success(repair ? L("Installations.RepairedTitle") : L("Installations.ReadyTitle"),
                    $"{card.Name} · {card.VersionLabel}");

            if (launchAfterInstall)
                await LaunchAfterInstallAsync(card, quickPlayAddress);
        }
        catch (OperationCanceledException)
        {
            _notifications.Warning(L("Installations.CanceledTitle"), L("Installations.CanceledBody"));
        }
        catch (JavaIncompatibleException ex)
        {
            _notifications.Error(L("Installations.JavaIncompatibleTitle"), ex.Message);
        }
        catch (Exception ex)
        {
            _logger.Error($"Install failed for {card.Name}.", ex, "Install");
            _notifications.Error(L("Installations.InstallFailedTitle"), ex.Message);
        }
        finally
        {
            card.FinishOperation();
            IsWorking = false;
            CanCancelWork = false;
            _operationToken?.Dispose();
            _operationToken = null;
            if (!IsGameRunning)
            {
                WorkTitle = L("Common.Working");
                WorkMessage = string.Empty;
            }
        }
    }

    private async Task LaunchAfterInstallAsync(InstallationCardViewModel card, string? quickPlayAddress = null)
    {
        var account = _appState.ActiveAccount;
        if (account is null)
        {
            _notifications.Warning(L("Installations.ReadyTitle"), L("Installations.InstallReadySignIn"));
            return;
        }

        IsWorking = false;
        CanCancelWork = false;
        try
        {
            if (!await VerifyLaunchContentAsync(card))
                return;

            var sessionInfo = await PrepareSessionAsync(account);
            var session = await _launch.StartAsync(card.Installation, sessionInfo,
                quickPlayMultiplayerAddress: quickPlayAddress);
            _session = session;
            _runningInstallationId = card.Id;
            card.IsRunning = true;
            IsGameRunning = true;
            RunningInstallationName = card.Name;
            OnPropertyChanged(nameof(RunningBanner));
            if (_settings.Settings.MinimizeLauncherOnLaunch)
                _dialogs.MinimizeMainWindow();
            MonitorSession(card.Id, card.Name, session);
        }
        catch (Exception ex)
        {
            _notifications.Error(L("Installations.LaunchAfterInstallFailedTitle"), ex.Message);
        }
    }

    private async Task<AccountSession> PrepareSessionAsync(Account account)
    {
        // Refresh an expired Microsoft session before building the launch command.
        // Offline profiles have no tokens and are launched directly.
        if (account.IsMicrosoft && !string.IsNullOrWhiteSpace(account.EncryptedRefreshToken))
            await _auth.EnsureFreshAsync(account);
        return _launch.CreateSession(account);
    }

    /// <summary>
    /// Pre-launch policy: a Vanilla instance can never start with active mods or shaders,
    /// and a modded instance is checked against its Minecraft version, loader and content.
    /// Returns false only when the user cancels after a blocking compatibility report.
    /// </summary>
    private async Task<bool> VerifyLaunchContentAsync(InstallationCardViewModel card)
    {
        var installation = card.Installation;
        if (string.IsNullOrWhiteSpace(installation.MinecraftVersion))
        {
            _notifications.Error(L("Installations.CannotLaunchTitle"),
                L("Installations.LaunchNoVersion"));
            return false;
        }

        if (installation.Loader != ModLoaderType.Vanilla &&
            string.IsNullOrWhiteSpace(installation.LoaderVersion))
        {
            _notifications.Error(L("Installations.CannotLaunchTitle"),
                Loc.F("Installations.LaunchNoLoaderVersion", installation.Loader.DisplayName()));
            return false;
        }

        try
        {
            // Vanilla always starts clean: active mods and shader packs are disabled by
            // renaming their files, never deleted, and the user is told what happened.
            if (installation.Loader == ModLoaderType.Vanilla)
            {
                var policy = await _policy.ApplyLoaderAsync(installation, ModLoaderType.Vanilla);
                if (policy.DisabledAnything)
                {
                    _notifications.Warning(L("Content.Policy.AutoDisabledTitle"),
                        Loc.F("Content.Policy.AutoDisabledBody", policy.DisabledMods, policy.DisabledShaders));
                }
                return true;
            }

            var report = await _compatibility.CheckAsync(installation);
            if (report.HasErrors)
            {
                var proceed = await _dialogs.ConfirmAsync(
                    L("Installations.CompatibilityBlockedTitle"),
                    Loc.F("Installations.CompatibilityBlockedBody", report.Summary, report.Details),
                    L("Installations.LaunchAnyway"), L("Common.Cancel"), destructive: true);
                if (!proceed)
                {
                    _logger.Info($"Launch of '{installation.Name}' cancelled after compatibility errors.", "Launch");
                    return false;
                }
            }
            else if (report.HasIssues)
            {
                _notifications.Warning(L("Installations.CompatibilityWarningsTitle"),
                    Loc.F("Installations.CompatibilityWarningsBody", report.Summary));
            }

            return true;
        }
        catch (Exception ex)
        {
            // A failed metadata read is not proof of incompatibility, but the user must
            // know that the pre-launch check could not be completed.
            _logger.Warning($"Pre-launch content check failed for '{installation.Name}': {ex.Message}", "Launch");
            var proceed = await _dialogs.ConfirmAsync(
                L("Installations.CompatibilityCheckFailedTitle"),
                Loc.F("Installations.CompatibilityCheckFailedBody", ex.Message),
                L("Installations.LaunchAnyway"), L("Common.Cancel"));
            return proceed;
        }
    }

    private void MonitorSession(string installationId, string name, MinecraftLaunchSession session)
    {
        _ = session.Completion.ContinueWith(task =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (ReferenceEquals(_session, session))
                {
                    _session = null;
                    _runningInstallationId = null;
                    IsGameRunning = false;
                    RunningInstallationName = null;
                    OnPropertyChanged(nameof(RunningBanner));
                }

                var card = AllCards.FirstOrDefault(c => c.Id == installationId);
                if (card is not null)
                {
                    card.IsRunning = false;
                    card.RefreshAll();
                }

                var exitCode = task.IsCompletedSuccessfully ? task.Result : -1;
                if (exitCode == 0)
                    _notifications.Show(L("Installations.MinecraftClosedTitle"),
                        Loc.F("Installations.MinecraftExitedNormally", name), NotificationKind.Info);
                else if (session.CrashHint is { } hint)
                    _notifications.Error(L("Installations.MinecraftUnexpectedTitle"), hint);
                else
                    _notifications.Warning(L("Installations.MinecraftClosedTitle"),
                        Loc.F("Installations.MinecraftExitedCode", name, exitCode));

                _ = RefreshInstalledIdsAsync();
            });
        }, TaskScheduler.Default);
    }

    private async Task RefreshInstalledIdsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var installed = await _versions.GetInstalledVersionsAsync(cancellationToken);
            _installedIds.Clear();
            foreach (var version in installed)
                _installedIds.Add(version.Id);
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not read installed versions: {ex.Message}", "Installations");
        }
    }

    private void RebuildCards()
    {
        var busyStates = AllCards
            .Where(card => card.IsBusy || card.IsRunning)
            .ToDictionary(card => card.Id, card => (card.IsBusy, card.BusyMessage, card.IsRunning),
                StringComparer.OrdinalIgnoreCase);
        foreach (var card in AllCards)
        {
            card.PropertyChanged -= OnCardPropertyChanged;
            card.Dispose();
        }
        AllCards.Clear();

        foreach (var installation in _appState.Installations)
        {
            var card = new InstallationCardViewModel(installation);
            card.PropertyChanged += OnCardPropertyChanged;
            card.IsSelected = _appState.SelectedInstallation?.Id == installation.Id;
            if (busyStates.TryGetValue(card.Id, out var state))
            {
                card.IsBusy = state.IsBusy;
                card.BusyMessage = state.BusyMessage;
                card.IsRunning = state.IsRunning;
            }
            ApplyInstalledState(card);
            AllCards.Add(card);
        }

        UpdateRunningState();
        ApplyFilter();
        SyncSelection();
        RaiseCounts();
    }

    private void ApplyInstalledState(InstallationCardViewModel card)
    {
        var installation = card.Installation;
        var versionId = installation.Loader == ModLoaderType.Vanilla
            ? installation.MinecraftVersion
            : installation.VersionId;
        if (!string.IsNullOrWhiteSpace(versionId) && _installedIds.Contains(versionId))
        {
            card.MarkInstalled(installation.Loader == ModLoaderType.Vanilla
                ? L("Installations.Card.OfficialInstalled")
                : Loc.F("Installations.Card.LoaderInstalled", installation.Loader.DisplayName()));
        }
        else
        {
            card.MarkNotInstalled();
        }
    }

    private void ApplyFilter()
    {
        var filtered = AllCards.Where(card => MatchesFilter(card)).ToList();
        VisibleCards.Clear();
        foreach (var card in filtered)
            VisibleCards.Add(card);
        OnPropertyChanged(nameof(HasNoMatches));
        OnPropertyChanged(nameof(HasVisibleCards));
        OnPropertyChanged(nameof(VisibleSummary));
    }

    private bool MatchesFilter(InstallationCardViewModel card)
    {
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var term = SearchText.Trim();
            if (!card.Name.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                !card.MinecraftVersion.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                !card.LoaderLabel.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                !card.GameDirectory.Contains(term, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return _activeFilter switch
        {
            "ready" => card.IsInstalled && card.IsEnabled,
            "setup" => !card.IsInstalled,
            "modded" => card.IsModded,
            _ => true
        };
    }

    private void OnCardPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(InstallationCardViewModel.IsInstalled) or
            nameof(InstallationCardViewModel.IsBusy) or nameof(InstallationCardViewModel.IsRunning) or
            nameof(InstallationCardViewModel.IsEnabled))
        {
            RaiseCounts();
            if (_activeFilter is "ready" or "setup")
                ApplyFilter();
        }
    }

    private void SyncSelection()
    {
        if (_suppressSelectionSync) return;
        var selectedId = _appState.SelectedInstallation?.Id;
        foreach (var card in AllCards)
            card.IsSelected = card.Id == selectedId;
    }

    private void UpdateRunningState()
    {
        IsGameRunning = _session is not null;
        if (_runningInstallationId is null)
        {
            RunningInstallationName = null;
        }
        else
        {
            var card = AllCards.FirstOrDefault(c => c.Id == _runningInstallationId);
            RunningInstallationName = card?.Name ?? RunningInstallationName;
            foreach (var item in AllCards)
                item.IsRunning = item.Id == _runningInstallationId;
        }
        OnPropertyChanged(nameof(RunningBanner));
        OnPropertyChanged(nameof(HasRunningGame));
    }

    public bool HasRunningGame => _session is not null;

    private void RaiseFilterProperties()
    {
        OnPropertyChanged(nameof(IsAllFilter));
        OnPropertyChanged(nameof(IsReadyFilter));
        OnPropertyChanged(nameof(IsSetupFilter));
        OnPropertyChanged(nameof(IsModdedFilter));
    }

    private void RaiseCounts()
    {
        OnPropertyChanged(nameof(HasInstallations));
        OnPropertyChanged(nameof(HasNoInstallations));
        OnPropertyChanged(nameof(AllCount));
        OnPropertyChanged(nameof(ReadyCount));
        OnPropertyChanged(nameof(SetupCount));
        OnPropertyChanged(nameof(ModdedCount));
        OnPropertyChanged(nameof(HasSetup));
        OnPropertyChanged(nameof(ReadyLabel));
        OnPropertyChanged(nameof(SetupLabel));
        OnPropertyChanged(nameof(CountSummary));
        OnPropertyChanged(nameof(VisibleSummary));
        OnPropertyChanged(nameof(HasNoMatches));
        OnPropertyChanged(nameof(HasVisibleCards));
    }

    private void ClearWorkStateIfIdle()
    {
        if (IsWorking) return;
        WorkTitle = L("Common.Working");
        WorkMessage = string.Empty;
        CanCancelWork = false;
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    private string UniqueName(string baseName)
    {
        var name = baseName.Trim();
        if (name.Length > 60) name = name[..60].TrimEnd();
        if (_appState.Installations.All(i => !i.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return name;
        for (var i = 2; i < 100; i++)
        {
            var candidate = $"{name} {i}";
            if (_appState.Installations.All(inst => !inst.Name.Equals(candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
        }
        return name + " " + Guid.NewGuid().ToString("N")[..4];
    }
}
