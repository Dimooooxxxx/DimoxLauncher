using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Services;
using DimoxLauncher.Services.Content;
using DimoxLauncher.Services.Minecraft;
using DimoxLauncher.Utilities;

namespace DimoxLauncher.ViewModels;

public sealed record InstallationEditorResult(Installation Installation, bool InstallNow);

public sealed record MinecraftVersionChoice(string Id, string Type, DateTime? ReleasedUtc, bool IsInstalled)
{
    public string TypeLabel => Type switch
    {
        "snapshot" => Loc.T("Editor.Type.Snapshot"),
        "old_beta" => Loc.T("Editor.Type.Beta"),
        "old_alpha" => Loc.T("Editor.Type.Alpha"),
        _ => Loc.T("Editor.Type.Release")
    };

    public string ReleasedLabel => Loc.MonthYear(ReleasedUtc);

    public string Display => $"{Id}  ·  {TypeLabel}" + (string.IsNullOrWhiteSpace(ReleasedLabel) ? string.Empty : $"  ·  {ReleasedLabel}");

    public override string ToString() => Display;
}

public sealed partial class LoaderChoice : ObservableObject
{
    public LoaderChoice(ModLoaderType value, string labelKey, string taglineKey)
    {
        Value = value;
        LabelKey = labelKey;
        TaglineKey = taglineKey;
    }

    public ModLoaderType Value { get; }
    public string LabelKey { get; }
    public string TaglineKey { get; }
    public string Label => Loc.T(LabelKey);
    public string Tagline => Loc.T(TaglineKey);
    [ObservableProperty] private bool _isSelected;
}

public sealed partial class IconChoice : ObservableObject
{
    public IconChoice(BuiltInIcon icon)
    {
        Key = icon.Key;
    }

    public string Key { get; }
    public string Name => Loc.T($"Icon.{Key}.Name");
    public string Tagline => Loc.T($"Icon.{Key}.Tagline");
    [ObservableProperty] private bool _isSelected;
}

public sealed record JavaChoice(string Label, string Detail, string? Path, JavaRuntime? Runtime)
{
    public override string ToString() => Label;
}

public partial class InstallationEditorViewModel : ViewModelBase
{
    private readonly SettingsService _settings;
    private readonly MinecraftVersionService _versions;
    private readonly ModLoaderService _loaders;
    private readonly JavaService _java;
    private readonly IconService _icons;
    private readonly DialogService _dialogs;
    private readonly AppPaths _paths;
    private readonly NotificationService _notifications;
    private readonly Installation? _existing;

    private readonly ScreenshotService _screenshots;
    private readonly WorldService _worlds;
    private readonly ServerListService _servers;
    private readonly ContentIndexService _contentIndex;
    private readonly ContentManagerService _content;
    private readonly ModrinthClient _modrinth;
    private readonly CurseForgeClient _curseForge;
    private readonly HttpClientService _http;
    private readonly ContentPolicyService _policy;
    private readonly IAppLogger _logger;

    private readonly string _installationId;
    private readonly HashSet<string> _installedIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<MinecraftVersionChoice> _allVersions = new();
    private readonly string _originalVersion;
    private readonly ModLoaderType _originalLoader;
    private readonly string _originalLoaderVersion;
    private CancellationTokenSource? _loaderToken;
    private bool _initialized;
    private bool _initializing;
    private bool _nameTouched;
    private bool _settingName;
    private bool _finished;
    private string _temporaryIconPath = string.Empty;
    private string? _lastSuggestedName;

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _iconKey = "grass";
    [ObservableProperty] private string? _customIconPath;
    [ObservableProperty] private string _minecraftVersion = string.Empty;
    [ObservableProperty] private ModLoaderType _loader = ModLoaderType.Vanilla;
    [ObservableProperty] private MinecraftVersionChoice? _selectedVersion;
    [ObservableProperty] private LoaderVersionOption? _selectedLoaderVersion;
    [ObservableProperty] private string _loaderVersion = string.Empty;
    [ObservableProperty] private string _versionId = string.Empty;
    [ObservableProperty] private string _gameDirectory = string.Empty;
    [ObservableProperty] private JavaChoice? _selectedJava;
    [ObservableProperty] private int _minMemoryMb = 1024;
    [ObservableProperty] private int _maxMemoryMb = 4096;
    [ObservableProperty] private string _jvmArguments = string.Empty;
    [ObservableProperty] private string _gameArguments = string.Empty;
    [ObservableProperty] private string _notes = string.Empty;
    [ObservableProperty] private bool _isEnabled = true;
    [ObservableProperty] private bool _showSnapshots;
    [ObservableProperty] private string _versionFilter = string.Empty;
    [ObservableProperty] private bool _isLoadingVersions;
    [ObservableProperty] private bool _isLoadingLoaders;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string? _validationError;
    [ObservableProperty] private string _versionStatus = Loc.T("Editor.Version.Choose");
    [ObservableProperty] private string _loaderStatus = Loc.T("Editor.Loader.NoLoader");
    [ObservableProperty] private string _requiredJavaLabel = Loc.F("Java.Requirement", 21);
    [ObservableProperty] private string? _javaWarning;
    [ObservableProperty] private string _memoryHint = string.Empty;
    [ObservableProperty] private string _gameDirectoryHint = Loc.T("Editor.Paths.GameDirectoryHint");
    [ObservableProperty] private int _selectedTabIndex;
    [ObservableProperty] private EditorScreenshotViewModel? _selectedScreenshot;
    [ObservableProperty] private EditorWorldViewModel? _selectedWorld;
    [ObservableProperty] private EditorServerViewModel? _selectedServer;
    [ObservableProperty] private string _serverName = string.Empty;
    [ObservableProperty] private string _serverAddress = string.Empty;
    [ObservableProperty] private string _serverDescription = string.Empty;
    [ObservableProperty] private string? _serverError;
    [ObservableProperty] private bool _isTabBusy;
    [ObservableProperty] private string _tabStatus = string.Empty;
    [ObservableProperty] private bool _isLoaderPolicyBusy;
    [ObservableProperty] private string _loaderPolicyMessage = string.Empty;
    [ObservableProperty] private bool _hasLoaderPolicyMessage;
    [ObservableProperty] private string _vanillaWarning = string.Empty;
    [ObservableProperty] private bool _showVanillaWarning;

    public InstallationEditorViewModel(SettingsService settings, MinecraftVersionService versions, ModLoaderService loaders,
        JavaService java, IconService icons, DialogService dialogs, AppPaths paths, NotificationService notifications,
        ScreenshotService screenshots, WorldService worlds, ServerListService servers, ContentIndexService contentIndex,
        ContentManagerService content, ModCompatibilityService compatibility, ContentPolicyService policy,
        ModrinthClient modrinth, CurseForgeClient curseForge, HttpClientService http, IAppLogger logger, Installation? existing = null)
    {
        _settings = settings;
        _versions = versions;
        _loaders = loaders;
        _java = java;
        _icons = icons;
        _dialogs = dialogs;
        _paths = paths;
        _notifications = notifications;
        _existing = existing;
        _screenshots = screenshots;
        _worlds = worlds;
        _servers = servers;
        _contentIndex = contentIndex;
        _content = content;
        _modrinth = modrinth;
        _curseForge = curseForge;
        _http = http;
        _policy = policy;
        _logger = logger;

        ResourcePacksTab = new EditorContentTabViewModel(ContentType.ResourcePack, CreateSnapshot,
            contentIndex, content, modrinth, compatibility, dialogs, notifications, http, logger,
            () => OpenContentBrowserAsync(ContentType.ResourcePack));
        ModsTab = new EditorContentTabViewModel(ContentType.Mod, CreateSnapshot,
            contentIndex, content, modrinth, compatibility, dialogs, notifications, http, logger,
            () => OpenContentBrowserAsync(ContentType.Mod));
        ShadersTab = new EditorContentTabViewModel(ContentType.ShaderPack, CreateSnapshot,
            contentIndex, content, modrinth, compatibility, dialogs, notifications, http, logger,
            () => OpenContentBrowserAsync(ContentType.ShaderPack));

        _installationId = existing?.Id ?? Guid.NewGuid().ToString("N");
        _originalVersion = existing?.MinecraftVersion ?? string.Empty;
        _originalLoader = existing?.Loader ?? ModLoaderType.Vanilla;
        _originalLoaderVersion = existing?.LoaderVersion ?? string.Empty;

        if (existing is not null)
        {
            Name = existing.Name;
            IconKey = IconService.NormalizeKey(existing.IconKey);
            CustomIconPath = File.Exists(existing.IconPath) ? existing.IconPath : null;
            MinecraftVersion = existing.MinecraftVersion;
            Loader = existing.Loader;
            LoaderVersion = existing.LoaderVersion;
            VersionId = existing.VersionId;
            GameDirectory = existing.GameDirectory;
            MinMemoryMb = existing.MinMemoryMb;
            MaxMemoryMb = existing.MaxMemoryMb;
            JvmArguments = existing.JvmArguments;
            GameArguments = existing.GameArguments;
            Notes = existing.Notes;
            IsEnabled = existing.IsEnabled;
            _nameTouched = true;
        }
        else
        {
            MinMemoryMb = settings.Settings.DefaultMinRamMb;
            MaxMemoryMb = settings.Settings.DefaultMaxRamMb;
            JvmArguments = settings.Settings.DefaultJvmArguments;
            GameArguments = settings.Settings.DefaultGameArguments;
            GameDirectory = paths.GetInstanceDirectory(_installationId);
        }

        ShowSnapshots = settings.Settings.ShowSnapshots || (existing is not null && SelectedVersionLooksLikeSnapshot(existing.MinecraftVersion, existing.VersionId));
        LoaderChoices = new ObservableCollection<LoaderChoice>
        {
            new(ModLoaderType.Vanilla, "Common.Vanilla", "Editor.Loader.VanillaTagline"),
            new(ModLoaderType.Fabric, "Fabric", "Editor.Loader.FabricTagline"),
            new(ModLoaderType.Quilt, "Quilt", "Editor.Loader.QuiltTagline"),
            new(ModLoaderType.Forge, "Forge", "Editor.Loader.ForgeTagline"),
            new(ModLoaderType.NeoForge, "NeoForge", "Editor.Loader.NeoForgeTagline")
        };
        foreach (var choice in LoaderChoices)
            choice.IsSelected = choice.Value == Loader;

        IconChoices = new ObservableCollection<IconChoice>(IconService.BuiltIns.Select(icon => new IconChoice(icon)));
        RefreshIconSelection();
        RefreshMemoryHint();
        UpdateSummary();
    }

    public event Action<InstallationEditorResult?>? Completed;

    public bool IsNew => _existing is null;
    public string WindowTitle => IsNew ? Loc.T("Editor.NewTitle") : Loc.F("Editor.EditTitle", _existing!.Name);
    public string Eyebrow => IsNew ? Loc.T("Editor.EyebrowCreate") : Loc.T("Editor.EyebrowSettings");
    public string PrimaryActionLabel => NeedsInstall ? Loc.T("Editor.Footer.SaveInstall") : Loc.T("Editor.Footer.SaveChanges");
    public string PreviewState => NeedsInstall ? Loc.T("Editor.Preview.NeedsInstall") : Loc.T("Editor.Preview.Ready");
    public bool NeedsInstall
    {
        get
        {
            if (string.IsNullOrWhiteSpace(MinecraftVersion)) return false;
            if (Loader == ModLoaderType.Vanilla) return !_installedIds.Contains(MinecraftVersion);
            return string.IsNullOrWhiteSpace(VersionId) || !_installedIds.Contains(VersionId);
        }
    }

    public string InstallHint => !NeedsInstall
        ? Loc.T("Editor.Preview.InstallReady")
        : Loader == ModLoaderType.Vanilla
            ? Loc.F("Editor.Preview.InstallVanilla", MinecraftVersion)
            : Loc.F("Editor.Preview.InstallLoader", Loader.DisplayName(), LoaderVersion, MinecraftVersion);

    public string MemoryBudgetLabel
        => Loc.F("Editor.Runtime.MemoryBudget", Format.Bytes(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes));

    public string VersionSummary => string.IsNullOrWhiteSpace(MinecraftVersion) ? Loc.T("Common.NotSelected") : MinecraftVersion;
    public string LoaderSummary => Loader == ModLoaderType.Vanilla
        ? Loc.T("Common.Vanilla")
        : string.IsNullOrWhiteSpace(LoaderVersion) ? Loader.DisplayName() : $"{Loader.DisplayName()} {LoaderVersion}";
    public string MemorySummary => $"{MinMemoryMb:N0} – {MaxMemoryMb:N0} MB";
    public string JavaSummary => SelectedJava?.Label ?? Loc.T("Common.Automatic");
    public string GameDirectoryShort => ShortenPath(GameDirectory);
    public string PreviewName => string.IsNullOrWhiteSpace(Name) ? Loc.T("Editor.NewTitle") : Name;

    public ObservableCollection<LoaderChoice> LoaderChoices { get; }
    public ObservableCollection<IconChoice> IconChoices { get; }
    public ObservableCollection<MinecraftVersionChoice> Versions { get; } = new();
    public ObservableCollection<LoaderVersionOption> LoaderVersions { get; } = new();
    public ObservableCollection<JavaChoice> JavaChoices { get; } = new();
    public EditorContentTabViewModel ResourcePacksTab { get; }
    public EditorContentTabViewModel ModsTab { get; }
    public EditorContentTabViewModel ShadersTab { get; }
    public ObservableCollection<EditorScreenshotViewModel> Screenshots { get; } = new();
    public ObservableCollection<EditorWorldViewModel> Worlds { get; } = new();
    public ObservableCollection<EditorServerViewModel> Servers { get; } = new();
    public ObservableCollection<ContentPolicyItemViewModel> RestorableContent { get; } = new();
    public ObservableCollection<ContentPolicyItemViewModel> BlockedContent { get; } = new();
    public bool HasRestorableContent => RestorableContent.Count > 0;
    public bool HasBlockedContent => BlockedContent.Count > 0;
    public bool HasLoaderPolicyReport => HasRestorableContent || HasBlockedContent;
    public string RestorableHeader => Loc.T("Content.Policy.RestorableHeader");
    public string BlockedHeader => Loc.T("Content.Policy.BlockedHeader");
    public string EnableCompatibleLabel => Loc.T("Content.Policy.EnableCompatible");

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized) return;
        _initializing = true;
        IsBusy = true;
        BusyMessage = Loc.T("Editor.Busy.LoadingMetadata");
        try
        {
            // RefreshVisibleVersions selects the newest release when nothing is selected yet,
            // which would overwrite the saved version. Keep the instance version so opening
            // the editor never silently retargets an existing build.
            var preferredId = MinecraftVersion;
            await LoadVersionsAsync(cancellationToken);
            await LoadJavaAsync(false, cancellationToken);

            var preferred = _allVersions.FirstOrDefault(v => v.Id.Equals(preferredId, StringComparison.OrdinalIgnoreCase))
                            ?? _allVersions.FirstOrDefault(v => v.Type == "release")
                            ?? _allVersions.FirstOrDefault();
            if (ShowSnapshots || preferred is not null)
                ApplySelection(preferred);

            if (_existing?.Loader is { } loader && loader != ModLoaderType.Vanilla)
            {
                await LoadLoaderVersionsAsync(LoaderVersion, cancellationToken);
            }

            if (IsNew)
            {
                UpdateSuggestedName();
                if (string.IsNullOrWhiteSpace(GameDirectory))
                    GameDirectory = _paths.GetInstanceDirectory(_installationId);
            }
            else
            {
                // Enforce the loader policy on open so a Vanilla instance never keeps
                // active mods or shaders from an earlier state.
                await ApplyLoaderPolicyAsync(announce: false);
            }

            ValidationError = null;
            _initialized = true;
        }
        catch (Exception ex)
        {
            ValidationError = Loc.F("Editor.Validation.Metadata", ex.Message);
        }
        finally
        {
            _initializing = false;
            IsBusy = false;
            BusyMessage = null;
        }
    }

    [RelayCommand]
    private async Task SelectLoaderAsync(LoaderChoice? choice)
    {
        if (choice is null || IsBusy) return;
        var changed = Loader != choice.Value;
        Loader = choice.Value;
        foreach (var item in LoaderChoices)
            item.IsSelected = ReferenceEquals(item, choice);

        if (!changed) return;
        LoaderVersion = string.Empty;
        VersionId = string.Empty;
        UpdateSummary();
        UpdateSuggestedName();

        if (Loader == ModLoaderType.Vanilla)
        {
            SelectedLoaderVersion = null;
            LoaderVersions.Clear();
            LoaderStatus = Loc.T("Editor.Loader.Pure");
            await ApplyLoaderPolicyAsync(announce: true);
            return;
        }

        await ApplyLoaderPolicyAsync(announce: true);
        await LoadLoaderVersionsAsync(null);
    }

    [RelayCommand]
    private async Task UploadIconAsync()
    {
        if (IsBusy) return;
        var path = await _dialogs.PickImageAsync();
        if (string.IsNullOrWhiteSpace(path)) return;
        var info = await _icons.InspectImageAsync(path);
        if (info is null)
        {
            ValidationError = Loc.T("Editor.Validation.Image");
            return;
        }

        var crop = await _dialogs.ShowIconCropAsync(path);
        if (crop is null) return;

        DiscardTemporaryIcon();
        _temporaryIconPath = crop.TemporaryPath;
        CustomIconPath = crop.TemporaryPath;
        ValidationError = null;
        RefreshIconSelection();
        OnPropertyChanged(nameof(GameDirectoryShort));
    }

    [RelayCommand]
    private void ResetIcon()
    {
        DiscardTemporaryIcon();
        CustomIconPath = null;
        IconKey = IconService.DefaultIcon.Key;
        RefreshIconSelection();
    }

    [RelayCommand]
    private void SelectIcon(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        DiscardTemporaryIcon();
        CustomIconPath = null;
        IconKey = IconService.NormalizeKey(key);
        RefreshIconSelection();
    }

    [RelayCommand]
    private async Task BrowseGameDirectoryAsync()
    {
        var folder = await _dialogs.PickFolderAsync(Loc.T("Editor.Picker.GameDirectory"), GameDirectory);
        if (string.IsNullOrWhiteSpace(folder)) return;
        GameDirectory = folder;
        OnPropertyChanged(nameof(GameDirectoryShort));
    }

    [RelayCommand]
    private void OpenGameDirectory()
    {
        if (string.IsNullOrWhiteSpace(GameDirectory)) return;
        _dialogs.OpenFolder(GameDirectory);
    }

    [RelayCommand]
    private async Task BrowseJavaAsync()
    {
        var picker = await _dialogs.PickFolderAsync(Loc.T("Editor.Picker.JavaHome"),
            SelectedJava?.Path is { } path && Directory.Exists(path) ? path : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        if (string.IsNullOrWhiteSpace(picker)) return;
        var runtime = await _java.InspectAsync(picker);
        if (runtime is null)
        {
            ValidationError = Loc.T("Editor.Validation.JavaFolder");
            return;
        }

        var existing = JavaChoices.FirstOrDefault(choice => string.Equals(choice.Path, runtime.ExecutablePath,
            StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            existing = new JavaChoice(runtime.DisplayName, runtime.ExecutablePath, runtime.ExecutablePath, runtime);
            JavaChoices.Add(existing);
        }
        SelectedJava = existing;
        ValidationError = null;
        UpdateJavaWarning();
    }

    [RelayCommand]
    private async Task RefreshLoaderVersionsAsync()
    {
        if (Loader == ModLoaderType.Vanilla) return;
        await LoadLoaderVersionsAsync(LoaderVersion);
    }

    [RelayCommand]
    private async Task RefreshJavaAsync()
    {
        IsBusy = true;
        BusyMessage = Loc.T("Editor.Runtime.Detecting");
        try
        {
            await LoadJavaAsync(true, CancellationToken.None);
        }
        finally
        {
            IsBusy = false;
            BusyMessage = null;
        }
    }

    [RelayCommand]
    private async Task SaveAsync() => await SaveCoreAsync(false);

    [RelayCommand]
    private async Task SaveAndInstallAsync() => await SaveCoreAsync(true);

    [RelayCommand]
    private void Cancel()
    {
        if (_finished) return;
        _finished = true;
        DiscardTemporaryIcon();
        Completed?.Invoke(null);
    }

    public void DiscardTemporaryIcon()
    {
        if (string.IsNullOrWhiteSpace(_temporaryIconPath)) return;
        _icons.DiscardTemporary(_temporaryIconPath);
        _temporaryIconPath = string.Empty;
    }

    partial void OnNameChanged(string value)
    {
        if (!_settingName) _nameTouched = true;
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(PreviewName));
    }

    partial void OnSelectedVersionChanged(MinecraftVersionChoice? value)
    {
        if (value is null) return;
        var changed = !string.Equals(MinecraftVersion, value.Id, StringComparison.OrdinalIgnoreCase);
        MinecraftVersion = value.Id;
        if (_initializing || !changed) return;
        VersionId = string.Empty;
        LoaderVersion = Loader == ModLoaderType.Vanilla ? string.Empty : LoaderVersion;
        UpdateSuggestedName();
        UpdateVersionState();
        if (Loader != ModLoaderType.Vanilla)
            _ = LoadLoaderVersionsAsync(null);
    }

    partial void OnSelectedLoaderVersionChanged(LoaderVersionOption? value)
    {
        if (value is null) return;
        LoaderVersion = value.Version;
        if (!_initializing)
            VersionId = string.Empty;
        UpdateSummary();
        UpdateSuggestedName();
        UpdateVersionState();
    }

    partial void OnShowSnapshotsChanged(bool value)
    {
        if (!_initialized && !_initializing) return;
        RefreshVisibleVersions();
    }

    partial void OnVersionFilterChanged(string value) => RefreshVisibleVersions();

    partial void OnMinMemoryMbChanged(int value)
    {
        if (value > MaxMemoryMb) MaxMemoryMb = value;
        UpdateSummary();
        RefreshMemoryHint();
    }

    partial void OnMaxMemoryMbChanged(int value)
    {
        if (value < MinMemoryMb) MinMemoryMb = value;
        UpdateSummary();
        RefreshMemoryHint();
    }

    partial void OnSelectedJavaChanged(JavaChoice? value)
    {
        UpdateSummary();
        UpdateJavaWarning();
    }

    partial void OnLoaderChanged(ModLoaderType value)
    {
        ShowVanillaWarning = value == ModLoaderType.Vanilla;
        VanillaWarning = ShowVanillaWarning ? Loc.T("Content.Vanilla.Blocked") : string.Empty;
        UpdateSummary();
        OnPropertyChanged(nameof(NeedsInstall));
        OnPropertyChanged(nameof(InstallHint));
        OnPropertyChanged(nameof(PrimaryActionLabel));
        UpdateVersionState();
    }

    partial void OnLoaderVersionChanged(string value)
    {
        UpdateSummary();
        OnPropertyChanged(nameof(NeedsInstall));
        OnPropertyChanged(nameof(InstallHint));
        OnPropertyChanged(nameof(PrimaryActionLabel));
    }

    partial void OnMinecraftVersionChanged(string value)
    {
        UpdateSummary();
        OnPropertyChanged(nameof(NeedsInstall));
        OnPropertyChanged(nameof(InstallHint));
        OnPropertyChanged(nameof(PrimaryActionLabel));
    }

    partial void OnVersionIdChanged(string value)
    {
        OnPropertyChanged(nameof(NeedsInstall));
        OnPropertyChanged(nameof(InstallHint));
        OnPropertyChanged(nameof(PrimaryActionLabel));
    }

    partial void OnGameDirectoryChanged(string value) => OnPropertyChanged(nameof(GameDirectoryShort));

    private async Task LoadVersionsAsync(CancellationToken cancellationToken)
    {
        IsLoadingVersions = true;
        VersionStatus = Loc.T("Editor.Version.Reading");
        try
        {
            var manifest = await _versions.GetManifestAsync(cancellationToken: cancellationToken);
            var installed = await _versions.GetInstalledVersionsAsync(cancellationToken);
            _installedIds.Clear();
            foreach (var item in installed)
                _installedIds.Add(item.Id);

            _allVersions.Clear();
            foreach (var version in manifest.Versions)
            {
                var type = version.Type ?? "release";
                if (type is "old_beta" or "old_alpha" && !ShowSnapshots) continue;
                _allVersions.Add(new MinecraftVersionChoice(version.Id, type, version.ReleaseTime, _installedIds.Contains(version.Id)));
            }

            VersionStatus = Loc.P("Editor.Version.Available", _allVersions.Count);
            RefreshVisibleVersions();
        }
        catch (Exception ex)
        {
            VersionStatus = Loc.T("Editor.Version.LoadFailed");
            throw new InvalidOperationException(Loc.F("Editor.Version.LoadFailedDetail", ex.Message), ex);
        }
        finally
        {
            IsLoadingVersions = false;
        }
    }

    private void RefreshVisibleVersions()
    {
        var selectedId = SelectedVersion?.Id;
        var filtered = _allVersions.Where(version =>
        {
            if (!ShowSnapshots && version.Type != "release") return false;
            if (!string.IsNullOrWhiteSpace(VersionFilter) &&
                !version.Id.Contains(VersionFilter.Trim(), StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }).ToList();

        // Keep the current choice visible even while the filter hides it, otherwise the
        // ComboBox silently clears a valid selection when a search is typed.
        if (selectedId is not null && filtered.All(v => !v.Id.Equals(selectedId, StringComparison.OrdinalIgnoreCase)))
        {
            var current = _allVersions.FirstOrDefault(v => v.Id.Equals(selectedId, StringComparison.OrdinalIgnoreCase));
            if (current is not null)
                filtered.Insert(0, current);
        }

        Versions.Clear();
        foreach (var item in filtered)
            Versions.Add(item);

        if (SelectedVersion is null && Versions.Count > 0)
            SelectedVersion = Versions[0];
    }

    private void ApplySelection(MinecraftVersionChoice? choice)
    {
        if (choice is null) return;
        if (!Versions.Contains(choice))
        {
            Versions.Insert(0, choice);
            _allVersions.Insert(0, choice);
        }
        SelectedVersion = choice;
        MinecraftVersion = choice.Id;
        UpdateVersionState();
    }

    private async Task LoadLoaderVersionsAsync(string? preferredVersion, CancellationToken externalToken = default)
    {
        _loaderToken?.Cancel();
        _loaderToken?.Dispose();
        _loaderToken = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        var token = _loaderToken.Token;

        LoaderVersions.Clear();
        SelectedLoaderVersion = null;
        LoaderVersion = string.Empty;
        if (Loader == ModLoaderType.Vanilla)
        {
            LoaderStatus = Loc.T("Editor.Loader.Pure");
            return;
        }

        if (string.IsNullOrWhiteSpace(MinecraftVersion))
        {
            LoaderStatus = Loc.T("Editor.Loader.ChooseVersion");
            return;
        }

        IsLoadingLoaders = true;
        LoaderStatus = Loc.F("Editor.Loader.Loading", Loader.DisplayName(), MinecraftVersion);
        try
        {
            var versions = await _loaders.GetVersionsAsync(Loader, MinecraftVersion, token);
            if (token.IsCancellationRequested) return;
            if (versions.Count == 0)
            {
                LoaderStatus = Loc.F("Editor.Loader.None", Loader.DisplayName(), MinecraftVersion);
                return;
            }

            foreach (var option in versions)
                LoaderVersions.Add(option);

            var preferred = versions.FirstOrDefault(v =>
                                 !string.IsNullOrWhiteSpace(preferredVersion) &&
                                 v.Version.Equals(preferredVersion, StringComparison.OrdinalIgnoreCase))
                             ?? versions.FirstOrDefault(v => v.IsRecommended)
                             ?? versions[0];
            SelectedLoaderVersion = preferred;
            LoaderStatus = Loc.F("Editor.Loader.Available", versions.Count, preferred.Version);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LoaderStatus = Loc.F("Editor.Loader.LoadFailed", Loader.DisplayName(), ex.Message);
        }
        finally
        {
            if (!token.IsCancellationRequested)
                IsLoadingLoaders = false;
        }
    }

    private async Task LoadJavaAsync(bool force, CancellationToken cancellationToken)
    {
        var detected = await _java.DetectAsync(force, cancellationToken);
        var currentPath = SelectedJava?.Path ?? _existing?.JavaPath;
        JavaChoices.Clear();
        JavaChoices.Add(new JavaChoice(Loc.T("Editor.Runtime.Auto"), Loc.T("Editor.Runtime.AutoDetail"), null, null));
        foreach (var runtime in detected)
        {
            JavaChoices.Add(new JavaChoice(runtime.FullLabel, runtime.ExecutablePath, runtime.ExecutablePath, runtime));
        }

        var selected = JavaChoices.FirstOrDefault(choice =>
            !string.IsNullOrWhiteSpace(currentPath) &&
            string.Equals(choice.Path, currentPath, StringComparison.OrdinalIgnoreCase));
        if (selected is null && !string.IsNullOrWhiteSpace(currentPath))
        {
            var runtime = await _java.InspectAsync(currentPath, cancellationToken);
            if (runtime is not null)
            {
                selected = new JavaChoice(runtime.FullLabel + " · " + Loc.T("Editor.Runtime.Custom"), runtime.ExecutablePath,
                    runtime.ExecutablePath, runtime);
                JavaChoices.Add(selected);
            }
        }

        SelectedJava = selected ?? JavaChoices[0];
        UpdateJavaWarning();
    }

    private void UpdateJavaWarning()
    {
        var requirement = _java.GetExpectedRequirement(MinecraftVersion);
        RequiredJavaLabel = requirement.ShortLabel;
        JavaWarning = null;
        if (SelectedJava?.Runtime is { } runtime)
        {
            var compatibility = _java.Validate(runtime, requirement);
            if (!compatibility.IsCompatible)
                JavaWarning = compatibility.Error;
            else if (compatibility.Warning is not null)
                JavaWarning = compatibility.Warning;
            return;
        }

        var best = JavaChoices.Where(c => c.Runtime is not null).Select(c => c.Runtime!).MaxBy(r => r.MajorVersion);
        if (best is not null && best.MajorVersion < requirement.MajorVersion)
            JavaWarning = Loc.F("Java.NoCompatible", JavaGuidance.ForMajor(requirement.MajorVersion));
        else if (best is null)
            JavaWarning = Loc.T("Java.NoRuntime");
    }

    private void UpdateVersionState()
    {
        if (string.IsNullOrWhiteSpace(MinecraftVersion))
        {
            VersionStatus = Loc.T("Editor.Version.Choose");
            return;
        }

        var choice = _allVersions.FirstOrDefault(v => v.Id == MinecraftVersion);
        var installed = _installedIds.Contains(MinecraftVersion);
        VersionStatus = installed
            ? Loc.F("Editor.Version.Installed", MinecraftVersion, choice?.TypeLabel ?? Loc.T("Editor.Type.Release"))
            : Loc.F("Editor.Version.NotInstalled", MinecraftVersion, choice?.TypeLabel ?? Loc.T("Editor.Type.Release"));
        OnPropertyChanged(nameof(NeedsInstall));
        OnPropertyChanged(nameof(InstallHint));
        OnPropertyChanged(nameof(PrimaryActionLabel));
        UpdateJavaWarning();
    }

    private void UpdateSummary()
    {
        OnPropertyChanged(nameof(VersionSummary));
        OnPropertyChanged(nameof(LoaderSummary));
        OnPropertyChanged(nameof(MemorySummary));
        OnPropertyChanged(nameof(JavaSummary));
        OnPropertyChanged(nameof(GameDirectoryShort));
        OnPropertyChanged(nameof(MemoryBudgetLabel));
        OnPropertyChanged(nameof(PreviewState));
    }

    private void UpdateSuggestedName()
    {
        if (string.IsNullOrWhiteSpace(MinecraftVersion)) return;
        var suggestion = Loader == ModLoaderType.Vanilla
            ? $"Minecraft {MinecraftVersion}"
            : $"{MinecraftVersion} · {Loader.DisplayName()}";
        if (!_nameTouched || string.IsNullOrWhiteSpace(Name) ||
            (!string.IsNullOrWhiteSpace(_lastSuggestedName) && Name == _lastSuggestedName))
        {
            _settingName = true;
            Name = suggestion;
            _settingName = false;
            _nameTouched = false;
        }
        _lastSuggestedName = suggestion;
    }

    private void RefreshIconSelection()
    {
        var custom = !string.IsNullOrWhiteSpace(CustomIconPath);
        foreach (var choice in IconChoices)
            choice.IsSelected = !custom && choice.Key.Equals(IconKey, StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshMemoryHint()
    {
        MemoryHint = MaxMemoryMb >= 16384
            ? Loc.T("Editor.Runtime.MemoryHigh")
            : MaxMemoryMb <= 2048
                ? Loc.T("Editor.Runtime.MemoryLow")
                : Loc.T("Editor.Runtime.MemoryNormal");
    }

    private async Task SaveCoreAsync(bool installNow)
    {
        if (IsSaving || IsBusy) return;
        ValidationError = null;
        if (!Validate()) return;

        IsSaving = true;
        try
        {
            var installation = new Installation
            {
                Id = _installationId,
                Name = Name.Trim(),
                IconKey = IconService.NormalizeKey(IconKey),
                IconPath = File.Exists(CustomIconPath) ? CustomIconPath : null,
                MinecraftVersion = MinecraftVersion.Trim(),
                Loader = Loader,
                LoaderVersion = Loader == ModLoaderType.Vanilla ? string.Empty : LoaderVersion.Trim(),
                GameDirectory = AppPaths.NormalizePath(GameDirectory),
                JavaPath = SelectedJava?.Path,
                MinMemoryMb = Math.Clamp(MinMemoryMb, 256, 65536),
                MaxMemoryMb = Math.Clamp(Math.Max(MinMemoryMb, MaxMemoryMb), Math.Clamp(MinMemoryMb, 256, 65536), 65536),
                JvmArguments = JvmArguments.Trim(),
                GameArguments = GameArguments.Trim(),
                Notes = Notes.Trim(),
                IsEnabled = IsEnabled,
                CreatedUtc = _existing?.CreatedUtc ?? DateTime.UtcNow,
                LastPlayedUtc = _existing?.LastPlayedUtc
            };

            installation.VersionId = ResolveVersionId(installation);

            if (!string.IsNullOrWhiteSpace(_temporaryIconPath))
            {
                installation.IconPath = await _icons.CommitIconAsync(_temporaryIconPath, installation.Id);
                _temporaryIconPath = string.Empty;
            }

            // Saving a Vanilla instance always disables mods and shader packs first.
            if (installation.Loader == ModLoaderType.Vanilla)
                await _policy.ApplyLoaderAsync(installation, installation.Loader);

            _finished = true;
            var shouldInstall = installNow && NeedsInstall;
            Completed?.Invoke(new InstallationEditorResult(installation, shouldInstall));
        }
        catch (Exception ex)
        {
            ValidationError = Loc.F("Editor.Validation.SaveFailed", ex.Message);
        }
        finally
        {
            IsSaving = false;
        }
    }

    private string ResolveVersionId(Installation installation)
    {
        if (installation.Loader == ModLoaderType.Vanilla)
            return installation.MinecraftVersion;

        var unchanged = string.Equals(installation.MinecraftVersion, _originalVersion, StringComparison.OrdinalIgnoreCase) &&
                        installation.Loader == _originalLoader &&
                        string.Equals(installation.LoaderVersion, _originalLoaderVersion, StringComparison.OrdinalIgnoreCase);
        if (unchanged && !string.IsNullOrWhiteSpace(_existing?.VersionId))
            return _existing!.VersionId;
        return string.Empty;
    }

    private bool Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Trim().Length < 2)
        {
            ValidationError = Loc.T("Editor.Validation.NameShort");
            return false;
        }

        if (Name.Trim().Length > 64)
        {
            ValidationError = Loc.T("Editor.Validation.NameLong");
            return false;
        }

        if (string.IsNullOrWhiteSpace(MinecraftVersion))
        {
            ValidationError = Loc.T("Editor.Validation.ChooseVersion");
            return false;
        }

        if (Loader != ModLoaderType.Vanilla && string.IsNullOrWhiteSpace(LoaderVersion))
        {
            ValidationError = Loc.F("Editor.Validation.ChooseLoader", Loader.DisplayName());
            return false;
        }

        if (string.IsNullOrWhiteSpace(GameDirectory))
        {
            ValidationError = Loc.T("Editor.Validation.ChooseDirectory");
            return false;
        }

        try
        {
            GameDirectory = AppPaths.NormalizePath(GameDirectory);
        }
        catch (Exception ex)
        {
            ValidationError = Loc.F("Editor.Validation.InvalidDirectory", ex.Message);
            return false;
        }

        if (MinMemoryMb < 256 || MaxMemoryMb > 65536 || MinMemoryMb > MaxMemoryMb)
        {
            ValidationError = Loc.T("Editor.Validation.Memory");
            return false;
        }

        if (!string.IsNullOrWhiteSpace(SelectedJava?.Path) && !File.Exists(SelectedJava.Path))
        {
            ValidationError = Loc.T("Editor.Validation.JavaMissing");
            return false;
        }

        if (JavaWarning is not null && SelectedJava?.Runtime is not null)
        {
            var requirement = _java.GetExpectedRequirement(MinecraftVersion);
            if (SelectedJava.Runtime.MajorVersion < requirement.MajorVersion)
            {
                ValidationError = Loc.F("Editor.Validation.JavaTooOld", MinecraftVersion,
                    JavaGuidance.ForMajor(requirement.MajorVersion));
                return false;
            }
        }

        return true;
    }

    private static bool SelectedVersionLooksLikeSnapshot(string versionId, string? profileId)
        => versionId.Contains("snapshot", StringComparison.OrdinalIgnoreCase) ||
           versionId.Contains("pre", StringComparison.OrdinalIgnoreCase) ||
           (profileId?.Contains("snapshot", StringComparison.OrdinalIgnoreCase) ?? false);

    private static string ShortenPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return Loc.T("Editor.Paths.NoDirectory");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home) && path.StartsWith(home, StringComparison.OrdinalIgnoreCase))
            return "~" + path[home.Length..];
        return path;
    }
}
