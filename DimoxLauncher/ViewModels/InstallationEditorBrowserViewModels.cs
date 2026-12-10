using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO.Compression;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Services;
using DimoxLauncher.Services.Content;

namespace DimoxLauncher.ViewModels;

/// <summary>Thumbnail wrapper for a screenshot inside the installation editor.</summary>
public sealed class EditorScreenshotViewModel
{
    public EditorScreenshotViewModel(ScreenshotInfo info)
    {
        Info = info;
        try
        {
            using var stream = File.OpenRead(info.Path);
            Thumbnail = Bitmap.DecodeToWidth(stream, 360);
        }
        catch
        {
        }
    }

    public ScreenshotInfo Info { get; }
    public Bitmap? Thumbnail { get; }
    public string FileName => Info.FileName;
    public string Path => Info.Path;
    public string CreatedLabel => Info.CreatedLabel;
    public string SizeLabel => Info.SizeLabel;
}

/// <summary>World entry with its level.png icon decoded for the list.</summary>
public sealed class EditorWorldViewModel
{
    public EditorWorldViewModel(WorldInfo info)
    {
        Info = info;
        try
        {
            if (!string.IsNullOrWhiteSpace(info.IconPath) && File.Exists(info.IconPath))
                Icon = new Bitmap(info.IconPath);
        }
        catch
        {
        }
    }

    public WorldInfo Info { get; }
    public Bitmap? Icon { get; }
    public string Name => Info.Name;
    public string FolderName => Info.FolderName;
    public string FolderPath => Info.FolderPath;
    public string VersionLabel => string.IsNullOrWhiteSpace(Info.VersionLabel)
        ? Loc.T("Common.Unknown")
        : Info.VersionLabel;
    public string LastModifiedLabel => Info.LastModifiedLabel;
    public string SizeLabel => Info.SizeLabel;
}

/// <summary>Editable server row. The underlying model is preserved for unknown NBT fields.</summary>
public sealed partial class EditorServerViewModel : ObservableObject
{
    public EditorServerViewModel(ServerEntry entry) => Entry = entry;

    public ServerEntry Entry { get; }
    public string Name => string.IsNullOrWhiteSpace(Entry.Name) ? Loc.T("Servers.Unknown") : Entry.Name;
    public string Address => Entry.AddressLabel;
    public string Description => Entry.Description;
    public bool HasDescription => !string.IsNullOrWhiteSpace(Entry.Description);
    public Bitmap? Icon
    {
        get
        {
            try
            {
                if (string.IsNullOrWhiteSpace(Entry.IconBase64)) return null;
                var raw = Entry.IconBase64.Trim();
                const string prefix = "base64,";
                var idx = raw.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0) raw = raw[(idx + prefix.Length)..];
                var bytes = Convert.FromBase64String(raw);
                return new Bitmap(new MemoryStream(bytes));
            }
            catch
            {
                return null;
            }
        }
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Address));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(HasDescription));
        OnPropertyChanged(nameof(Icon));
    }
}

/// <summary>Installed content row used by the resource pack, mod and shader tabs.</summary>
public sealed partial class EditorContentItemViewModel : ObservableObject
{
    public EditorContentItemViewModel(ContentIndexEntry entry) => Entry = entry;

    public ContentIndexEntry Entry { get; }
    public string Title => string.IsNullOrWhiteSpace(Entry.Title) ? Entry.FileName : Entry.Title;
    public string Subtitle => Entry.Source switch
    {
        ContentSource.Modrinth => $"{Entry.VersionNumber ?? Loc.T("Content.Update.UnknownVersion")} · {Entry.Loader ?? Entry.GameVersion}".Trim(' ', '·'),
        ContentSource.CurseForge => $"CurseForge · {Entry.VersionNumber ?? Loc.T("Content.Update.UnknownVersion")}".Trim(' ', '·'),
        _ => Loc.T("Content.Source.Local")
    };
    public string ToggleLabel => Entry.Enabled ? Loc.T("Content.Disable") : Loc.T("Content.Enable");
    public string RemoveLabel => Loc.T("Common.Delete");
    public bool IsEnabled => Entry.Enabled;
    public bool IsModrinth => Entry.Source == ContentSource.Modrinth;
    public bool CanUpdate => IsModrinth && !string.IsNullOrWhiteSpace(Entry.ProjectId);
    public bool IsMod => Entry.Type == ContentType.Mod;
    public string PlaceholderIcon => Entry.Type switch
    {
        ContentType.Mod => "IconMod",
        ContentType.ResourcePack => "IconPalette",
        _ => "IconPackage"
    };

    /// <summary>Modrinth project icon, or an icon extracted from a local archive.</summary>
    [ObservableProperty] private Bitmap? _icon;
    [ObservableProperty] private bool _isVersionPickerOpen;
    [ObservableProperty] private bool _isLoadingVersions;
    [ObservableProperty] private ModrinthVersion? _selectedVersion;

    public ObservableCollection<ModrinthVersion> AvailableVersions { get; } = new();

    public void SetVersions(IReadOnlyList<ModrinthVersion> versions)
    {
        AvailableVersions.Clear();
        foreach (var version in versions)
            AvailableVersions.Add(version);
        SelectedVersion = AvailableVersions.FirstOrDefault(v =>
                              string.Equals(v.Id, Entry.VersionId, StringComparison.OrdinalIgnoreCase))
                          ?? AvailableVersions.FirstOrDefault();
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(ToggleLabel));
        OnPropertyChanged(nameof(IsEnabled));
        OnPropertyChanged(nameof(IsModrinth));
        OnPropertyChanged(nameof(CanUpdate));
    }
}

/// <summary>Restorable or blocked file shown after a loader change.</summary>
public sealed class ContentPolicyItemViewModel
{
    public ContentPolicyItemViewModel(ContentPolicyItem item) => Item = item;

    public ContentPolicyItem Item { get; }
    public string Title => Item.Title;
    public string KindLabel => Item.KindLabel;
    public string Reason => Item.Reason;
    public bool IsCompatible => Item.IsCompatible;
    public string StateLabel => Item.StateLabel;
}

/// <summary>A Modrinth search result displayed in the content tab or the mod browser.</summary>
public sealed partial class EditorModrinthHitViewModel : ObservableObject
{
    public EditorModrinthHitViewModel(ModrinthSearchHit hit) => Hit = hit;

    public ModrinthSearchHit Hit { get; }
    public string Title => Hit.Title;
    public string Description => Hit.Description;
    public string Author => Hit.AuthorLabel;
    public string Downloads => Hit.DownloadsLabel;
    public string TypeLabel => Hit.TypeLabel;
    public string SourceBadge => Hit.SourceBadge;
    public bool IsCurseForge => Hit.Source == ContentSource.CurseForge;

    [ObservableProperty] private Bitmap? _icon;
    [ObservableProperty] private bool _isInstalling;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isInstalled;
    [ObservableProperty] private ModrinthVersion? _selectedVersion;
    [ObservableProperty] private bool _isLoadingVersions;

    public ObservableCollection<ModrinthVersion> AvailableVersions { get; } = new();
    public bool HasAvailableVersions => AvailableVersions.Count > 0;
    public bool ShowVersionPicker => IsSelected && !IsInstalled && (HasAvailableVersions || IsLoadingVersions);

    public bool CanSelect => !IsInstalled && !IsInstalling;
    public bool HasInstalledBadge => IsInstalled;
    public string InstalledLabel => Loc.T("ModBrowser.Installed");

    partial void OnIsSelectedChanged(bool value) => OnPropertyChanged(nameof(ShowVersionPicker));
    partial void OnIsLoadingVersionsChanged(bool value) => OnPropertyChanged(nameof(ShowVersionPicker));

    public void SetAvailableVersions(IReadOnlyList<ModrinthVersion> versions)
    {
        AvailableVersions.Clear();
        foreach (var version in versions)
            AvailableVersions.Add(version);
        SelectedVersion ??= AvailableVersions.FirstOrDefault();
        OnPropertyChanged(nameof(HasAvailableVersions));
        OnPropertyChanged(nameof(ShowVersionPicker));
    }

    partial void OnIsInstalledChanged(bool value)
    {
        if (value) IsSelected = false;
        OnPropertyChanged(nameof(CanSelect));
        OnPropertyChanged(nameof(HasInstalledBadge));
        OnPropertyChanged(nameof(ShowVersionPicker));
    }

    partial void OnIsInstallingChanged(bool value) => OnPropertyChanged(nameof(CanSelect));
}

/// <summary>
/// Shared manager for one content kind. Resource packs, mods and shaders use the same
/// commands: Modrinth search, local import, enable/disable, update and removal.
/// </summary>
public sealed partial class EditorContentTabViewModel : ObservableObject
{
    private readonly ContentType _type;
    private readonly Func<Installation?> _installationProvider;
    private readonly ContentIndexService _index;
    private readonly ContentManagerService _manager;
    private readonly ModrinthClient _modrinth;
    private readonly ModCompatibilityService _compatibility;
    private readonly DialogService _dialogs;
    private readonly NotificationService _notifications;
    private readonly HttpClientService _http;
    private readonly IAppLogger _logger;
    private readonly Func<Task>? _openBrowser;
    private readonly Dictionary<string, Bitmap?> _installedIconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _installedIconLoading = new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusMessage = Loc.T("Content.Manager.SearchHint");
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private string _compatibilitySummary = string.Empty;
    [ObservableProperty] private string _compatibilityDetails = string.Empty;
    [ObservableProperty] private bool _hasCompatibilityIssues;
    [ObservableProperty] private bool _isLoaderBlocked;

    public EditorContentTabViewModel(ContentType type, Func<Installation?> installationProvider,
        ContentIndexService index, ContentManagerService manager, ModrinthClient modrinth,
        ModCompatibilityService compatibility, DialogService dialogs, NotificationService notifications,
        HttpClientService http, IAppLogger logger, Func<Task>? openBrowser = null)
    {
        _type = type;
        _installationProvider = installationProvider;
        _index = index;
        _manager = manager;
        _modrinth = modrinth;
        _compatibility = compatibility;
        _dialogs = dialogs;
        _notifications = notifications;
        _http = http;
        _logger = logger;
        _openBrowser = openBrowser;
    }

    public ObservableCollection<EditorContentItemViewModel> Installed { get; } = new();
    public ObservableCollection<EditorModrinthHitViewModel> Results { get; } = new();
    public bool IsInitialized { get; private set; }
    public bool HasInstalled => Installed.Count > 0;
    public bool HasNoInstalled => Installed.Count == 0;
    public bool HasResults => Results.Count > 0;
    public bool HasNoResults => Results.Count == 0 && !IsBusy;
    public string Title => _type switch
    {
        ContentType.Mod => Loc.T("Editor.Tabs.Mods"),
        ContentType.ResourcePack => Loc.T("Editor.Tabs.ResourcePacks"),
        _ => Loc.T("Editor.Tabs.Shaders")
    };
    public string Description => _type switch
    {
        ContentType.Mod => Loc.T("Editor.Content.Mods.Description"),
        ContentType.ResourcePack => Loc.T("Editor.Content.ResourcePacks.Description"),
        _ => Loc.T("Editor.Content.Shaders.Description")
    };
    public string ImportLabel => _type switch
    {
        ContentType.Mod => Loc.T("Editor.Content.ImportMod"),
        ContentType.ResourcePack => Loc.T("Editor.Content.ImportPack"),
        _ => Loc.T("Editor.Content.ImportShader")
    };
    public string SearchPlaceholder => _type switch
    {
        ContentType.Mod => Loc.T("Editor.Content.SearchMods"),
        ContentType.ResourcePack => Loc.T("Editor.Content.SearchPacks"),
        _ => Loc.T("Editor.Content.SearchShaders")
    };
    public string InstalledHeader => Loc.T("Editor.Content.Installed");
    public string FindHeader => Loc.T("Editor.Content.Find");
    public string NoInstalledLabel => Loc.T("Editor.Content.NoInstalled");
    public string NoResultsLabel => Loc.T("Editor.Content.NoResults");
    public string CheckLabel => Loc.T("Editor.Content.CheckCompatibility");
    public bool CanChangeContent => !IsLoaderBlocked && !IsBusy;
    public bool ShowVanillaWarning => IsLoaderBlocked;
    public string VanillaWarning => IsLoaderBlocked ? Loc.T("Content.Vanilla.Blocked") : string.Empty;

    /// <summary>Mods, resource packs and shaders all use the dedicated Modrinth browser window.</summary>
    public bool IsModTab => _openBrowser is not null;
    public bool ShowInlineBrowser => _openBrowser is null;
    public int InstalledColumnSpan => _openBrowser is not null ? 3 : 1;
    public string OpenBrowserLabel => _type switch
    {
        ContentType.ResourcePack => Loc.T("ResourcePackBrowser.Open"),
        ContentType.ShaderPack => Loc.T("ShaderBrowser.Open"),
        _ => Loc.T("ModBrowser.Open")
    };
    public string ModBrowserHint => _type switch
    {
        ContentType.ResourcePack => Loc.T("ResourcePackBrowser.OpenHint"),
        ContentType.ShaderPack => Loc.T("ShaderBrowser.OpenHint"),
        _ => Loc.T("ModBrowser.OpenHint")
    };
    public string DropHint => _type == ContentType.Mod
        ? Loc.T("Content.DropHint.Mod")
        : Loc.T("Content.DropHint.Pack");
    public bool CanOpenBrowser => _openBrowser is not null && !IsLoaderBlocked && !IsBusy;
    public string GameVersionLabel => Loc.T("Editor.Version.Label");
    public string LoaderCaption => Loc.T("Editor.Loader.Label");
    public string CurrentGameVersion => _installationProvider()?.MinecraftVersion ?? "—";
    public string CurrentLoader => _installationProvider()?.Loader.DisplayName() ?? "—";

    /// <summary>Re-reads the loader from the editor snapshot; called whenever it changes.</summary>
    public void RefreshLoaderState()
    {
        var installation = _installationProvider();
        IsLoaderBlocked = installation is not null &&
                          ContentPolicyService.IsBlockedForLoader(installation.Loader, _type);
        OnPropertyChanged(nameof(CurrentGameVersion));
        OnPropertyChanged(nameof(CurrentLoader));
    }

    public async Task LoadAsync()
    {
        var installation = _installationProvider();
        RefreshLoaderState();
        if (installation is null)
        {
            StatusMessage = Loc.T("Content.Manager.NoInstallation");
            IsInitialized = true;
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        try
        {
            await ReloadInstalledCoreAsync(installation);
            await RefreshCompatibilityCoreAsync(installation);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _logger.Warning($"Could not load {_type} content: {ex.Message}", "Content");
        }
        finally
        {
            IsBusy = false;
            IsInitialized = true;
        }
    }

    [RelayCommand]
    public async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private async Task OpenBrowserAsync()
    {
        if (!CanOpenBrowser || _openBrowser is null) return;
        await _openBrowser();
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        if (IsBusy) return;
        var installation = _installationProvider();
        if (installation is null)
        {
            ErrorMessage = Loc.T("Content.Manager.NoInstallation");
            return;
        }

        RefreshLoaderState();
        if (IsLoaderBlocked)
        {
            ErrorMessage = Loc.T("Content.Vanilla.Blocked");
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        StatusMessage = Loc.T("Content.Manager.Searching");
        try
        {
            var hits = await _modrinth.SearchAsync(_type, SearchText.Trim(), installation.MinecraftVersion,
                installation.Loader);
            Results.Clear();
            foreach (var hit in hits)
            {
                var item = new EditorModrinthHitViewModel(hit);
                Results.Add(item);
                if (!string.IsNullOrWhiteSpace(hit.IconUrl))
                    _ = LoadIconAsync(item, hit.IconUrl!);
            }

            StatusMessage = Results.Count == 0
                ? Loc.T("Content.Manager.SearchEmpty")
                : Loc.F("Content.Manager.SearchResults", Results.Count);
            OnPropertyChanged(nameof(HasResults));
            OnPropertyChanged(nameof(HasNoResults));
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            StatusMessage = Loc.T("Content.Manager.SearchFailed");
            _logger.Warning($"Modrinth search failed for {_type}: {ex.Message}", "Content");
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasNoResults));
        }
    }

    [RelayCommand]
    private async Task InstallAsync(EditorModrinthHitViewModel? hit)
    {
        if (hit is null || hit.IsInstalling || IsBusy) return;
        var installation = _installationProvider();
        if (installation is null) return;

        RefreshLoaderState();
        if (IsLoaderBlocked)
        {
            ErrorMessage = Loc.T("Content.Vanilla.Blocked");
            return;
        }

        hit.IsInstalling = true;
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var project = await _modrinth.GetProjectAsync(hit.Hit.ProjectId);
            var versions = await _modrinth.GetVersionsAsync(project.Id, _type, installation.MinecraftVersion,
                installation.Loader);
            var version = versions.FirstOrDefault()
                          ?? throw new InvalidOperationException(Loc.T("Content.Error.NoCompatibleVersion"));

            var progress = new Progress<string>(message => StatusMessage = message);
            var result = await _manager.InstallFromModrinthAsync(installation, _type, project, version,
                hit.Hit.Author, true, progress);

            await ReloadInstalledCoreAsync(installation);
            await RefreshCompatibilityCoreAsync(installation);

            var message = Loc.F("Content.Manager.InstalledBody", project.Title, result.InstallCount);
            if (result.HasWarnings)
                message += " " + string.Join(" ", result.Warnings);
            _notifications.Success(Loc.T("Content.Manager.InstalledTitle"), message);
            StatusMessage = message;
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _logger.Error($"Could not install {hit.Title} from Modrinth.", ex, "Content");
            _notifications.Error(Loc.T("Content.Manager.InstallFailedTitle"), ex.Message);
        }
        finally
        {
            hit.IsInstalling = false;
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ImportLocalAsync()
    {
        if (IsBusy) return;
        var path = await _dialogs.PickContentFileAsync(_type);
        if (string.IsNullOrWhiteSpace(path)) return;
        await ImportPathsCoreAsync(new[] { path });
    }

    public async Task ImportDroppedPathsAsync(IReadOnlyList<string> paths)
    {
        if (IsBusy || paths.Count == 0) return;

        var valid = paths.Where(IsCompatibleDropPath).ToList();
        if (valid.Count == 0)
        {
            var expected = _type == ContentType.Mod ? ".jar" : ".zip";
            var msg = Loc.F("Content.Drop.InvalidFiles", expected);
            ErrorMessage = msg;
            _notifications.Warning(Loc.T("Content.Manager.ImportFailedTitle"), msg);
            return;
        }

        await ImportPathsCoreAsync(valid);
    }

    private bool IsCompatibleDropPath(string path)
    {
        if (_type == ContentType.Mod)
            return File.Exists(path) && path.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);

        return Directory.Exists(path) ||
               (File.Exists(path) && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
    }

    private async Task ImportPathsCoreAsync(IReadOnlyList<string> paths)
    {
        var installation = _installationProvider();
        if (installation is null) return;

        RefreshLoaderState();
        if (IsLoaderBlocked)
        {
            ErrorMessage = Loc.T("Content.Vanilla.Blocked");
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        var imported = new List<ContentIndexEntry>();
        try
        {
            foreach (var path in paths)
            {
                var entry = await _manager.ImportLocalAsync(installation, _type, path);
                imported.Add(entry);
            }

            await ReloadInstalledCoreAsync(installation);
            await RefreshCompatibilityCoreAsync(installation);
            var message = imported.Count == 1
                ? Loc.F("Content.Manager.ImportedBody", imported[0].Title)
                : Loc.F("Content.Drop.MultiSuccess", imported.Count);
            _notifications.Success(Loc.T("Content.Manager.ImportedTitle"), message);
            StatusMessage = message;
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _logger.Error($"Could not import local {_type}.", ex, "Content");
            _notifications.Error(Loc.T("Content.Manager.ImportFailedTitle"), ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ToggleAsync(EditorContentItemViewModel? item)
    {
        if (item is null || IsBusy) return;
        var installation = _installationProvider();
        if (installation is null) return;

        RefreshLoaderState();
        if (!item.Entry.Enabled && IsLoaderBlocked)
        {
            ErrorMessage = Loc.T("Content.Vanilla.Blocked");
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        try
        {
            await _manager.ToggleAsync(installation, item.Entry);
            item.Refresh();
            await RefreshCompatibilityCoreAsync(installation);
            StatusMessage = item.IsEnabled
                ? Loc.F("Content.Manager.EnabledBody", item.Title)
                : Loc.F("Content.Manager.DisabledBody", item.Title);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _notifications.Error(Loc.T("Content.Manager.ToggleFailedTitle"), ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UpdateAsync(EditorContentItemViewModel? item)
    {
        if (item is null || IsBusy || !item.CanUpdate) return;
        var installation = _installationProvider();
        if (installation is null) return;

        RefreshLoaderState();
        if (IsLoaderBlocked)
        {
            ErrorMessage = Loc.T("Content.Vanilla.Blocked");
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        StatusMessage = Loc.F("Content.Manager.Updating", item.Title);
        try
        {
            var result = await _manager.UpdateAsync(installation, item.Entry);
            await ReloadInstalledCoreAsync(installation);
            await RefreshCompatibilityCoreAsync(installation);
            _notifications.Success(Loc.T("Content.Manager.UpdatedTitle"),
                Loc.F("Content.Manager.UpdatedBody", item.Title, result.InstallCount));
            StatusMessage = Loc.F("Content.Manager.UpdatedBody", item.Title, result.InstallCount);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _logger.Error($"Could not update {item.Title}.", ex, "Content");
            _notifications.Error(Loc.T("Content.Manager.UpdateFailedTitle"), ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ToggleVersionPickerAsync(EditorContentItemViewModel? item)
    {
        if (item is null || !item.CanUpdate) return;
        item.IsVersionPickerOpen = !item.IsVersionPickerOpen;
        if (!item.IsVersionPickerOpen || item.AvailableVersions.Count > 0 || item.IsLoadingVersions)
            return;

        var installation = _installationProvider();
        if (installation is null) return;

        item.IsLoadingVersions = true;
        try
        {
            var versions = await _modrinth.GetVersionsAsync(item.Entry.ProjectId!, _type,
                installation.MinecraftVersion, installation.Loader);
            await Dispatcher.UIThread.InvokeAsync(() => item.SetVersions(versions));
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not load versions for {item.Title}: {ex.Message}", "Content");
            ErrorMessage = ex.Message;
        }
        finally
        {
            item.IsLoadingVersions = false;
        }
    }

    [RelayCommand]
    private async Task ApplyVersionAsync(EditorContentItemViewModel? item)
    {
        if (item is null || item.SelectedVersion is null || IsBusy || !item.CanUpdate) return;
        var installation = _installationProvider();
        if (installation is null) return;

        RefreshLoaderState();
        if (IsLoaderBlocked)
        {
            ErrorMessage = Loc.T("Content.Vanilla.Blocked");
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        StatusMessage = Loc.F("Content.Manager.Updating", item.Title);
        try
        {
            var result = await _manager.InstallSpecificVersionAsync(installation, item.Entry, item.SelectedVersion);
            item.IsVersionPickerOpen = false;
            await ReloadInstalledCoreAsync(installation);
            await RefreshCompatibilityCoreAsync(installation);
            _notifications.Success(Loc.T("Content.Manager.UpdatedTitle"),
                Loc.F("Content.Manager.UpdatedBody", item.Title, result.InstallCount));
            StatusMessage = Loc.F("Content.Manager.UpdatedBody", item.Title, result.InstallCount);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _logger.Error($"Could not switch version for {item.Title}.", ex, "Content");
            _notifications.Error(Loc.T("Content.Manager.UpdateFailedTitle"), ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RemoveAsync(EditorContentItemViewModel? item)
    {
        if (item is null || IsBusy) return;
        var installation = _installationProvider();
        if (installation is null) return;

        var confirmed = await _dialogs.ConfirmAsync(
            Loc.T("Content.Manager.ConfirmRemoveTitle"),
            Loc.F("Content.Manager.ConfirmRemoveBody", item.Title),
            Loc.T("Common.Delete"), Loc.T("Common.Cancel"), destructive: true);
        if (!confirmed) return;

        IsBusy = true;
        ErrorMessage = null;
        try
        {
            await _manager.RemoveAsync(installation, item.Entry);
            await ReloadInstalledCoreAsync(installation);
            await RefreshCompatibilityCoreAsync(installation);
            _notifications.Success(Loc.T("Content.Manager.RemovedTitle"),
                Loc.F("Content.Manager.RemovedBody", item.Title));
            StatusMessage = Loc.F("Content.Manager.RemovedBody", item.Title);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _notifications.Error(Loc.T("Content.Manager.RemoveFailedTitle"), ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task CheckCompatibilityAsync()
    {
        var installation = _installationProvider();
        if (installation is null) return;
        IsBusy = true;
        try
        {
            await RefreshCompatibilityCoreAsync(installation);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenContentFolder()
    {
        var installation = _installationProvider();
        if (installation is null) return;
        _dialogs.OpenFolder(_index.GetContentDirectory(installation, _type));
    }

    private async Task ReloadInstalledCoreAsync(Installation installation)
    {
        var entries = await _index.LoadAsync(installation);
        Installed.Clear();
        foreach (var entry in entries.Where(entry => entry.Type == _type)
                     .OrderByDescending(entry => entry.Enabled)
                     .ThenBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            var item = new EditorContentItemViewModel(entry);
            Installed.Add(item);
            // Icons are optional decoration: load them in the background so a slow
            // Modrinth response or a big jar never delays the tab itself.
            _ = LoadInstalledIconAsync(item, installation);
        }

        OnPropertyChanged(nameof(HasInstalled));
        OnPropertyChanged(nameof(HasNoInstalled));
    }

    private async Task RefreshCompatibilityCoreAsync(Installation installation)
    {
        var report = await _compatibility.CheckAsync(installation);
        CompatibilitySummary = report.Summary;
        CompatibilityDetails = report.Details;
        HasCompatibilityIssues = report.HasIssues;
    }

    private async Task LoadInstalledIconAsync(EditorContentItemViewModel item, Installation installation)
    {
        var entry = item.Entry;
        var cacheKey = !string.IsNullOrWhiteSpace(entry.IconUrl)
            ? "url:" + entry.IconUrl
            : "file:" + entry.FileName;
        if (_installedIconCache.TryGetValue(cacheKey, out var cached))
        {
            item.Icon = cached;
            return;
        }

        if (!_installedIconLoading.Add(cacheKey)) return;
        try
        {
            var bytes = await ReadInstalledIconAsync(entry, installation);
            if (bytes is null || bytes.Length == 0) return;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                try
                {
                    var bitmap = new Bitmap(new MemoryStream(bytes));
                    _installedIconCache[cacheKey] = bitmap;
                    item.Icon = bitmap;
                }
                catch
                {
                    // A corrupt image must not break the installed list.
                }
            });
        }
        catch (Exception ex)
        {
            _logger.Debug($"Could not load the icon for {entry.Title}: {ex.Message}", "Content");
        }
        finally
        {
            _installedIconLoading.Remove(cacheKey);
        }
    }

    private async Task<byte[]?> ReadInstalledIconAsync(ContentIndexEntry entry, Installation installation)
    {
        if (!string.IsNullOrWhiteSpace(entry.IconUrl))
            return await _http.DownloadClient.GetByteArrayAsync(entry.IconUrl);

        if (entry.Source == ContentSource.Modrinth && !string.IsNullOrWhiteSpace(entry.ProjectId))
        {
            try
            {
                var project = await _modrinth.GetProjectAsync(entry.ProjectId);
                if (!string.IsNullOrWhiteSpace(project.IconUrl))
                    return await _http.DownloadClient.GetByteArrayAsync(project.IconUrl);
            }
            catch (Exception ex)
            {
                _logger.Debug($"Could not resolve the Modrinth icon for {entry.Title}: {ex.Message}", "Content");
            }
        }

        var path = _index.GetFilePath(installation, entry, entry.Enabled);
        return await Task.Run(() => TryReadArchiveIcon(path));
    }

    /// <summary>
    /// Reads a mod icon from a jar or a pack icon from a zip. Modrinth mods usually ship
    /// <c>assets/&lt;modid&gt;/icon.png</c>; resource packs use <c>pack.png</c> at the root.
    /// </summary>
    private static byte[]? TryReadArchiveIcon(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var archive = ZipFile.OpenRead(path);
            var candidates = archive.Entries
                .Where(entry => entry.Length is > 0 and <= 4 * 1024 * 1024)
                .Select(entry => new { Entry = entry, Name = entry.FullName.Replace('\\', '/') })
                .Where(entry => IsIconPath(entry.Name))
                .OrderBy(entry => entry.Name.Count(c => c == '/'))
                .ThenBy(entry => entry.Name.Length)
                .ToList();
            var match = candidates.FirstOrDefault();
            if (match is null) return null;

            using var stream = match.Entry.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private static bool IsIconPath(string name)
    {
        if (name.Equals("icon.png", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("logo.png", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("pack.png", StringComparison.OrdinalIgnoreCase))
            return true;

        var parts = name.Split('/');
        return parts.Length == 3 &&
               parts[0].Equals("assets", StringComparison.OrdinalIgnoreCase) &&
               (parts[2].Equals("icon.png", StringComparison.OrdinalIgnoreCase) ||
                parts[2].Equals("logo.png", StringComparison.OrdinalIgnoreCase));
    }

    private async Task LoadIconAsync(EditorModrinthHitViewModel item, string url)
    {
        try
        {
            var bytes = await _http.DownloadClient.GetByteArrayAsync(url);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                try { item.Icon = new Bitmap(new MemoryStream(bytes)); } catch { }
            });
        }
        catch (Exception ex)
        {
            _logger.Debug($"Could not load Modrinth icon {url}: {ex.Message}", "Content");
        }
    }

    partial void OnIsBusyChanged(bool value) => NotifyState();

    partial void OnIsLoaderBlockedChanged(bool value) => NotifyState();

    private void NotifyState()
    {
        OnPropertyChanged(nameof(CanChangeContent));
        OnPropertyChanged(nameof(CanOpenBrowser));
        OnPropertyChanged(nameof(ShowVanillaWarning));
        OnPropertyChanged(nameof(VanillaWarning));
        OnPropertyChanged(nameof(HasNoResults));
    }
}
