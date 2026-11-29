using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Services;
using DimoxLauncher.Services.Content;
using DimoxLauncher.Services.Minecraft;

namespace DimoxLauncher.ViewModels;

public sealed record ModpackVersionFilterOption(string? Version, string Label)
{
    public override string ToString() => Label;
}

public sealed record ModpackLoaderFilterOption(ModLoaderType? Loader, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Modrinth modpack browser mirrored after ModBrowserViewModel with search, sorting,
/// Minecraft version filter, mod loader filter, multi-selection and .mrpack import.
/// </summary>
public sealed partial class ModpackBrowserViewModel : ObservableObject
{
    private readonly ModrinthClient _modrinth;
    private readonly MinecraftVersionService _versions;
    private readonly ModpackInstallService _modpacks;
    private readonly HttpClientService _http;
    private readonly NotificationService _notifications;
    private readonly IAppLogger _logger;
    private readonly HashSet<string> _importedProjectIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Bitmap?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _iconLoading = new(StringComparer.OrdinalIgnoreCase);
    private bool _initialized;

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private ModBrowserSortOption? _selectedSort;
    [ObservableProperty] private ModpackVersionFilterOption? _selectedVersionFilter;
    [ObservableProperty] private ModpackLoaderFilterOption? _selectedLoaderFilter;
    [ObservableProperty] private int _selectedCount;
    [ObservableProperty] private bool _hasSearched;

    public ModpackBrowserViewModel(ModrinthClient modrinth, MinecraftVersionService versions,
        ModpackInstallService modpacks, HttpClientService http, NotificationService notifications,
        IAppLogger logger)
    {
        _modrinth = modrinth;
        _versions = versions;
        _modpacks = modpacks;
        _http = http;
        _notifications = notifications;
        _logger = logger;

        SortOptions = new ObservableCollection<ModBrowserSortOption>
        {
            new("downloads", "ModBrowser.Sort.Downloads"),
            new("relevance", "ModBrowser.Sort.Relevance"),
            new("newest", "ModBrowser.Sort.Newest"),
            new("updated", "ModBrowser.Sort.Updated")
        };
        _selectedSort = SortOptions[0];

        VersionFilters = new ObservableCollection<ModpackVersionFilterOption>
        {
            new(null, Loc.T("ModpackBrowser.AllVersions"))
        };
        _selectedVersionFilter = VersionFilters[0];

        LoaderFilters = new ObservableCollection<ModpackLoaderFilterOption>
        {
            new(null, Loc.T("ModpackBrowser.AllLoaders")),
            new(ModLoaderType.Fabric, "Fabric"),
            new(ModLoaderType.Quilt, "Quilt"),
            new(ModLoaderType.Forge, "Forge"),
            new(ModLoaderType.NeoForge, "NeoForge")
        };
        _selectedLoaderFilter = LoaderFilters[0];

        StatusMessage = Hint;

        Results.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasResults));
            OnPropertyChanged(nameof(HasNoResults));
        };
    }

    public event EventHandler? CloseRequested;

    public ObservableCollection<EditorModrinthHitViewModel> Results { get; } = new();
    public ObservableCollection<ModBrowserSortOption> SortOptions { get; }
    public ObservableCollection<ModpackVersionFilterOption> VersionFilters { get; }
    public ObservableCollection<ModpackLoaderFilterOption> LoaderFilters { get; }
    public Installation? LastImportedInstallation { get; private set; }

    public string WindowTitle => Loc.T("ModpackBrowser.WindowTitle");
    public string Header => Loc.T("ModBrowser.Source.Modrinth");
    public string SourcesLabel => Loc.T("ModBrowser.Sources");
    public string BrandsLabel => Loc.T("ModBrowser.Source.Online");
    public string CurseForgeLabel => Loc.T("ModBrowser.Source.CurseForge");
    public string SoonLabel => Loc.T("ModBrowser.Source.Soon");
    public string SourceHint => Loc.T("ModBrowser.Source.Hint");
    public string SearchPlaceholder => Loc.T("ModpackBrowser.SearchPlaceholder");
    public string SearchLabel => Loc.T("ModBrowser.Search");
    public string SortLabel => Loc.T("ModBrowser.Sort");
    public string InstallSelectedLabel => Loc.T("ModpackBrowser.InstallSelected");
    public string FilterLabel => Loc.T("ModpackBrowser.Filters");
    public string VersionFilterLabel => Loc.T("Editor.Version.Label");
    public string LoaderFilterLabel => Loc.T("Editor.Loader.Label");
    public string ClearFiltersLabel => Loc.T("Installations.ClearFilters");
    public string ScopeNotice => Loc.T("ModpackBrowser.ScopeNotice");
    public string EmptyLabel => Loc.T("ModpackBrowser.Empty");
    public string SelectionHint => Loc.T("ModpackBrowser.SelectionHint");
    public string Hint => Loc.T("ModpackBrowser.SearchHint");

    public string FilterSummary
    {
        get
        {
            var version = SelectedVersionFilter?.Version ?? Loc.T("ModpackBrowser.AllVersions");
            var loader = SelectedLoaderFilter?.Label ?? Loc.T("ModpackBrowser.AllLoaders");
            return $"{version} · {loader}";
        }
    }

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText) ||
        SelectedVersionFilter?.Version is not null ||
        SelectedLoaderFilter?.Loader is not null;

    public bool CanSearch => !IsBusy;
    public bool HasResults => Results.Count > 0;
    public bool HasNoResults => HasSearched && !HasResults && !IsBusy;
    public bool ShowEmptyHint => !HasSearched && !IsBusy;
    public string SelectionLabel => Loc.F("ModBrowser.Selected", SelectedCount);
    public bool CanInstallSelected => !IsBusy && SelectedCount > 0;

    public async Task InitializeAsync()
    {
        if (_initialized) return;
        _initialized = true;
        await LoadVersionFiltersAsync();
        await SearchAsync();
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private async Task ClearFiltersAsync()
    {
        SearchText = string.Empty;
        SelectedVersionFilter = VersionFilters[0];
        SelectedLoaderFilter = LoaderFilters[0];
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(FilterSummary));
        await SearchAsync();
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        if (!CanSearch) return;

        IsBusy = true;
        ErrorMessage = null;
        StatusMessage = Loc.T("Content.Manager.Searching");
        try
        {
            var hits = await _modrinth.SearchModpacksAsync(
                SearchText.Trim(),
                SelectedVersionFilter?.Version,
                SelectedLoaderFilter?.Loader,
                sortIndex: SelectedSort?.Key ?? "downloads",
                limit: 30);

            ClearResults();
            foreach (var hit in hits.Where(hit => !string.IsNullOrWhiteSpace(hit.ProjectId)))
            {
                var item = new EditorModrinthHitViewModel(hit)
                {
                    IsInstalled = _importedProjectIds.Contains(hit.ProjectId)
                };
                item.PropertyChanged += OnHitPropertyChanged;
                Results.Add(item);
                if (!string.IsNullOrWhiteSpace(hit.IconUrl))
                    _ = LoadIconAsync(item, hit.IconUrl!);
            }

            HasSearched = true;
            StatusMessage = Results.Count == 0
                ? EmptyLabel
                : Loc.F("ModpackBrowser.Results", Results.Count);
            UpdateSelectionState();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            StatusMessage = Loc.T("Content.Manager.SearchFailed");
            _logger.Warning($"Modrinth modpack search failed: {ex.Message}", "Modpack");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task InstallSelectedAsync()
    {
        var selected = Results.Where(item => item.IsSelected && !item.IsInstalled).ToList();
        if (selected.Count == 0 || IsBusy) return;

        IsBusy = true;
        ErrorMessage = null;
        var imported = 0;
        try
        {
            foreach (var item in selected)
            {
                item.IsInstalling = true;
                StatusMessage = Loc.F("ModpackBrowser.InstallProgress", item.Title);
                try
                {
                    var project = await _modrinth.GetProjectAsync(item.Hit.ProjectId);
                    var versions = await _modrinth.GetModpackVersionsAsync(
                        project.Id,
                        SelectedVersionFilter?.Version,
                        SelectedLoaderFilter?.Loader);
                    var version = versions.FirstOrDefault()
                                  ?? throw new InvalidOperationException(
                                      Loc.T("ModpackBrowser.NoCompatibleVersion"));

                    var progress = new Progress<string>(message => StatusMessage = message);
                    var result = await _modpacks.InstallFromModrinthAsync(project, version, progress);

                    LastImportedInstallation = result.Installation;
                    item.IsInstalled = true;
                    _importedProjectIds.Add(project.Id);
                    imported++;
                }
                catch (Exception ex)
                {
                    ErrorMessage = ex.Message;
                    _logger.Error($"Could not import modpack {item.Title} from Modrinth.", ex, "Modpack");
                    _notifications.Error(Loc.T("Installations.ImportFailedTitle"), ex.Message);
                }
                finally
                {
                    item.IsInstalling = false;
                }
            }

            if (imported > 0)
            {
                var summary = Loc.F("ModpackBrowser.InstallSummary", imported);
                StatusMessage = summary;
                _notifications.Success(Loc.T("Installations.ImportedTitle"), summary);
            }
        }
        finally
        {
            IsBusy = false;
            UpdateSelectionState();
        }
    }

    private async Task LoadVersionFiltersAsync()
    {
        try
        {
            var manifest = await _versions.GetManifestAsync();
            var releases = manifest.Versions
                .Where(v => string.Equals(v.Type, "release", StringComparison.OrdinalIgnoreCase))
                .Take(60)
                .ToList();

            foreach (var version in releases)
                VersionFilters.Add(new ModpackVersionFilterOption(version.Id, version.Id));
        }
        catch (Exception ex)
        {
            _logger.Debug($"Could not populate modpack version filters: {ex.Message}", "Modpack");
        }
    }

    private async Task LoadIconAsync(EditorModrinthHitViewModel item, string url)
    {
        if (_iconCache.TryGetValue(url, out var cached))
        {
            item.Icon = cached;
            return;
        }

        if (!_iconLoading.Add(url)) return;
        try
        {
            var bytes = await _http.DownloadClient.GetByteArrayAsync(url);
            if (bytes.Length == 0) return;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                try
                {
                    var bitmap = new Bitmap(new MemoryStream(bytes));
                    _iconCache[url] = bitmap;
                    item.Icon = bitmap;
                }
                catch
                {
                }
            });
        }
        catch (Exception ex)
        {
            _logger.Debug($"Could not load Modrinth icon {url}: {ex.Message}", "Modpack");
        }
        finally
        {
            _iconLoading.Remove(url);
        }
    }

    private void ClearResults()
    {
        foreach (var item in Results)
            item.PropertyChanged -= OnHitPropertyChanged;
        Results.Clear();
        SelectedCount = 0;
    }

    private void OnHitPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EditorModrinthHitViewModel.IsSelected))
            UpdateSelectionState();
    }

    private void UpdateSelectionState()
    {
        SelectedCount = Results.Count(item => item.IsSelected && !item.IsInstalled);
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanSearch));
        OnPropertyChanged(nameof(CanInstallSelected));
        OnPropertyChanged(nameof(HasNoResults));
        OnPropertyChanged(nameof(ShowEmptyHint));
    }

    partial void OnSelectedCountChanged(int value)
    {
        OnPropertyChanged(nameof(SelectionLabel));
        OnPropertyChanged(nameof(CanInstallSelected));
    }

    partial void OnHasSearchedChanged(bool value)
    {
        OnPropertyChanged(nameof(HasNoResults));
        OnPropertyChanged(nameof(ShowEmptyHint));
    }

    partial void OnSearchTextChanged(string value) => OnPropertyChanged(nameof(HasActiveFilters));

    partial void OnSelectedSortChanged(ModBrowserSortOption? value)
    {
        if (_initialized && !IsBusy)
            _ = SearchAsync();
    }

    partial void OnSelectedVersionFilterChanged(ModpackVersionFilterOption? value)
    {
        OnPropertyChanged(nameof(FilterSummary));
        OnPropertyChanged(nameof(HasActiveFilters));
        if (_initialized && !IsBusy)
            _ = SearchAsync();
    }

    partial void OnSelectedLoaderFilterChanged(ModpackLoaderFilterOption? value)
    {
        OnPropertyChanged(nameof(FilterSummary));
        OnPropertyChanged(nameof(HasActiveFilters));
        if (_initialized && !IsBusy)
            _ = SearchAsync();
    }
}
