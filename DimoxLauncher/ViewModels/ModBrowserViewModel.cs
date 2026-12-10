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

namespace DimoxLauncher.ViewModels;

/// <summary>One entry in the mod browser's sort selector.</summary>
public sealed record ModBrowserSortOption(string Key, string LabelKey)
{
    public string Label => Loc.T(LabelKey);
    public override string ToString() => Label;
}

/// <summary>One page tab (1, 2, 3, ..., N) or ellipsis separator in the browser pagination bar.</summary>
public sealed class ModBrowserPageTabViewModel
{
    public ModBrowserPageTabViewModel(int? pageNumber, bool isCurrent)
    {
        PageNumber = pageNumber;
        IsCurrent = isCurrent;
    }

    public int? PageNumber { get; }
    public bool IsCurrent { get; }
    public bool IsEllipsis => PageNumber is null;
    public bool IsPage => PageNumber is not null;
    public string Label => PageNumber?.ToString() ?? "…";
}

/// <summary>
/// Modrinth + CurseForge content browser with numbered pagination tabs (1, 2, 3, 4, 5, 6...).
/// Selections persist across pages, searches and sources so the user can review the full list
/// before installing.
/// </summary>
public sealed partial class ModBrowserViewModel : ObservableObject
{
    private const int PageSize = 20;

    private readonly Installation _installation;
    private readonly ContentType _contentType;
    private readonly SettingsService _settings;
    private readonly ContentIndexService _index;
    private readonly ContentManagerService _manager;
    private readonly ModrinthClient _modrinth;
    private readonly CurseForgeClient _curseForge;
    private readonly HttpClientService _http;
    private readonly NotificationService _notifications;
    private readonly IAppLogger _logger;
    private readonly HashSet<string> _installedProjectKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, EditorModrinthHitViewModel> _selectedByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Bitmap?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _iconLoading = new(StringComparer.OrdinalIgnoreCase);
    private bool _initialized;

    [ObservableProperty] private ContentSource _activeSource = ContentSource.Modrinth;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private ModBrowserSortOption? _selectedSort;
    [ObservableProperty] private int _selectedCount;
    [ObservableProperty] private bool _hasSearched;
    [ObservableProperty] private bool _isReviewOpen;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _totalPages;
    [ObservableProperty] private int _totalHits;

    public ModBrowserViewModel(Installation installation, SettingsService settings, ContentIndexService index,
        ContentManagerService manager, ModrinthClient modrinth, CurseForgeClient curseForge,
        HttpClientService http, NotificationService notifications, IAppLogger logger,
        ContentType contentType = ContentType.Mod)
    {
        _installation = installation;
        _contentType = contentType;
        _settings = settings;
        _index = index;
        _manager = manager;
        _modrinth = modrinth;
        _curseForge = curseForge;
        _http = http;
        _notifications = notifications;
        _logger = logger;

        if (Enum.TryParse<ContentSource>(settings.Settings.PreferredModSource, true, out var savedSource) &&
            savedSource is ContentSource.Modrinth or ContentSource.CurseForge &&
            (savedSource != ContentSource.CurseForge || curseForge.IsConfigured))
        {
            _activeSource = savedSource;
        }

        SortOptions = new ObservableCollection<ModBrowserSortOption>
        {
            new("relevance", "ModBrowser.Sort.Relevance"),
            new("downloads", "ModBrowser.Sort.Downloads"),
            new("newest", "ModBrowser.Sort.Newest"),
            new("updated", "ModBrowser.Sort.Updated")
        };
        _selectedSort = SortOptions[0];
        StatusMessage = Hint;

        Results.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasResults));
            OnPropertyChanged(nameof(HasNoResults));
        };
    }

    public event EventHandler? CloseRequested;

    public ObservableCollection<EditorModrinthHitViewModel> Results { get; } = new();
    public ObservableCollection<EditorModrinthHitViewModel> SelectedItems { get; } = new();
    public ObservableCollection<ModBrowserSortOption> SortOptions { get; }
    public ObservableCollection<ModBrowserPageTabViewModel> PageTabs { get; } = new();

    public bool IsModrinthSource => ActiveSource == ContentSource.Modrinth;
    public bool IsCurseForgeSource => ActiveSource == ContentSource.CurseForge;
    public string ActiveSourceName => ActiveSource == ContentSource.CurseForge
        ? Loc.T("ModBrowser.Source.CurseForge")
        : Loc.T("ModBrowser.Source.Modrinth");
    public bool IsCurseForgeConfigured => _curseForge.IsConfigured;
    public string CurseForgeStatusLabel => IsCurseForgeConfigured
        ? Loc.T("ModBrowser.Source.Online")
        : Loc.T("ModBrowser.Source.NoKey");

    public bool ShowPagination => TotalPages > 1;
    public bool CanGoPrevious => !IsBusy && CurrentPage > 1;
    public bool CanGoNext => !IsBusy && CurrentPage < TotalPages;

    public string WindowTitle => _contentType switch
    {
        ContentType.ResourcePack => Loc.T("ResourcePackBrowser.WindowTitle"),
        ContentType.ShaderPack => Loc.T("ShaderBrowser.WindowTitle"),
        _ => Loc.T("ModBrowser.WindowTitle")
    };
    public string HeaderIconKey => _contentType switch
    {
        ContentType.ResourcePack => "IconPalette",
        ContentType.ShaderPack => "IconSparkle",
        _ => "IconMod"
    };
    public string SourcesLabel => Loc.T("ModBrowser.Sources");
    public string BrandsLabel => Loc.T("ModBrowser.Source.Online");
    public string SearchPlaceholder => _contentType switch
    {
        ContentType.ResourcePack => Loc.F("ResourcePackBrowser.SearchPlaceholder", ActiveSourceName),
        ContentType.ShaderPack => Loc.F("ShaderBrowser.SearchPlaceholder", ActiveSourceName),
        _ => Loc.F("ModBrowser.SearchPlaceholder", ActiveSourceName)
    };
    public string SearchLabel => Loc.T("ModBrowser.Search");
    public string SortLabel => Loc.T("ModBrowser.Sort");
    public string InstallSelectedLabel => Loc.T("ModBrowser.InstallSelected");
    public string ConfirmButtonLabel => Loc.F("ModBrowser.Confirm", SelectedCount);
    public string ReviewTitle => Loc.F("ModBrowser.Review.Title", SelectedCount);
    public string ReviewSubtitle => Loc.T("ModBrowser.Review.Subtitle");
    public string ReviewBackLabel => Loc.T("ModBrowser.Review.Back");
    public string ReviewRemoveLabel => Loc.T("ModBrowser.Review.Remove");
    public string InstalledLabel => Loc.T("ModBrowser.Installed");
    public string FilterLabel => Loc.T("ModBrowser.Filters");
    public string ScopeNotice => _contentType switch
    {
        ContentType.ResourcePack => Loc.T("ResourcePackBrowser.ScopeNotice"),
        ContentType.ShaderPack => Loc.T("ShaderBrowser.ScopeNotice"),
        _ => Loc.T("ModBrowser.ScopeNotice")
    };
    public string EmptyLabel => _contentType switch
    {
        ContentType.ResourcePack => Loc.T("ResourcePackBrowser.Empty"),
        ContentType.ShaderPack => Loc.T("ShaderBrowser.Empty"),
        _ => Loc.T("ModBrowser.Empty")
    };
    public string SelectionHint => Loc.T("ModBrowser.SelectionHint");

    public string GameVersion => string.IsNullOrWhiteSpace(_installation.MinecraftVersion)
        ? _installation.VersionId
        : _installation.MinecraftVersion;

    public bool HasGameVersion => !string.IsNullOrWhiteSpace(GameVersion);
    public string LoaderLabel => _installation.Loader.DisplayName();
    public string FilterSummary => HasGameVersion
        ? Loc.F("ModBrowser.FilterSummary", GameVersion, LoaderLabel)
        : Loc.T("ModBrowser.NoVersion");
    public string FilterHint => _contentType switch
    {
        ContentType.ResourcePack => Loc.T("ResourcePackBrowser.FilterHint"),
        ContentType.ShaderPack => Loc.T("ShaderBrowser.FilterHint"),
        _ => Loc.T("ModBrowser.FilterHint")
    };
    public bool IsLoaderSupported => !ContentPolicyService.IsBlockedForLoader(_installation.Loader, _contentType);

    public string Hint => !HasGameVersion
        ? Loc.T("ModBrowser.NoVersion")
        : !IsLoaderSupported
            ? (_contentType == ContentType.ShaderPack ? Loc.T("ShaderBrowser.Vanilla") : Loc.T("ModBrowser.Vanilla"))
            : ActiveSource == ContentSource.CurseForge && !IsCurseForgeConfigured
                ? Loc.T("CurseForge.Error.NotConfigured")
                : _contentType switch
                {
                    ContentType.ResourcePack => Loc.T("ResourcePackBrowser.SearchHint"),
                    ContentType.ShaderPack => Loc.T("ShaderBrowser.SearchHint"),
                    _ => Loc.T("ModBrowser.SearchHint")
                };

    public bool CanSearch => !IsBusy && HasGameVersion && IsLoaderSupported &&
                             (ActiveSource != ContentSource.CurseForge || IsCurseForgeConfigured);
    public bool HasResults => Results.Count > 0;
    public bool HasNoResults => HasSearched && !HasResults && !IsBusy;
    public bool ShowEmptyHint => !HasSearched && !IsBusy;
    public string SelectionLabel => Loc.F("ModBrowser.Selected", SelectedCount);
    public bool CanInstallSelected => !IsBusy && SelectedCount > 0;

    public async Task InitializeAsync()
    {
        if (_initialized) return;
        _initialized = true;
        await ReloadInstalledAsync();
        if (CanSearch)
            await SearchPageCoreAsync(1);
        else
            StatusMessage = Hint;
    }

    [RelayCommand]
    private void SelectModrinth() => SwitchSource(ContentSource.Modrinth);

    [RelayCommand]
    private void SelectCurseForge() => SwitchSource(ContentSource.CurseForge);

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void OpenReview()
    {
        if (SelectedCount == 0 || IsBusy) return;
        IsReviewOpen = true;
    }

    [RelayCommand]
    private void CloseReview()
    {
        if (IsBusy) return;
        IsReviewOpen = false;
    }

    [RelayCommand]
    private void RemoveFromSelection(EditorModrinthHitViewModel? item)
    {
        if (item is null || IsBusy) return;
        item.IsSelected = false;
        if (SelectedItems.Count == 0)
            IsReviewOpen = false;
    }

    [RelayCommand]
    private Task SearchAsync() => SearchPageCoreAsync(1);

    [RelayCommand]
    private Task GoToPageAsync(ModBrowserPageTabViewModel? tab)
    {
        if (tab?.PageNumber is not { } page || page == CurrentPage || IsBusy)
            return Task.CompletedTask;
        return SearchPageCoreAsync(page);
    }

    [RelayCommand]
    private Task PreviousPageAsync()
        => CanGoPrevious ? SearchPageCoreAsync(CurrentPage - 1) : Task.CompletedTask;

    [RelayCommand]
    private Task NextPageAsync()
        => CanGoNext ? SearchPageCoreAsync(CurrentPage + 1) : Task.CompletedTask;

    private async Task SearchPageCoreAsync(int pageNumber)
    {
        if (!CanSearch)
        {
            ClearResults();
            HasSearched = false;
            TotalHits = 0;
            TotalPages = 0;
            RebuildPageTabs();
            ErrorMessage = null;
            StatusMessage = Hint;
            return;
        }

        var targetPage = Math.Max(1, pageNumber);
        var offset = (targetPage - 1) * PageSize;

        IsBusy = true;
        ErrorMessage = null;
        StatusMessage = Loc.T("Content.Manager.Searching");
        try
        {
            var sort = SelectedSort?.Key ?? "relevance";
            ContentSearchPage page;
            if (ActiveSource == ContentSource.CurseForge)
            {
                page = await _curseForge.SearchPageAsync(_contentType, SearchText.Trim(), GameVersion,
                    _installation.Loader, sortIndex: sort, offset: offset, limit: PageSize);
            }
            else
            {
                page = await _modrinth.SearchPageAsync(_contentType, SearchText.Trim(), GameVersion,
                    _installation.Loader, sortIndex: sort, offset: offset, limit: PageSize);
                foreach (var hit in page.Hits)
                {
                    hit.Source = ContentSource.Modrinth;
                    hit.ContentKind = _contentType;
                }
            }

            ClearResults();
            foreach (var hit in page.Hits.Where(hit => !string.IsNullOrWhiteSpace(hit.ProjectId)))
            {
                var key = SelectionKey(hit);
                EditorModrinthHitViewModel item;
                if (_selectedByKey.TryGetValue(key, out var existing))
                {
                    existing.IsInstalled = _installedProjectKeys.Contains(InstalledKey(hit.ContentKind, hit.ProjectId));
                    item = existing;
                }
                else
                {
                    item = new EditorModrinthHitViewModel(hit)
                    {
                        IsInstalled = _installedProjectKeys.Contains(InstalledKey(hit.ContentKind, hit.ProjectId))
                    };
                    item.PropertyChanged += OnHitPropertyChanged;
                    if (!string.IsNullOrWhiteSpace(hit.IconUrl))
                        _ = LoadIconAsync(item, hit.IconUrl!);
                }

                Results.Add(item);
            }

            CurrentPage = targetPage;
            TotalHits = page.TotalHits;
            TotalPages = TotalHits <= 0 ? 0 : (int)Math.Ceiling(TotalHits / (double)PageSize);
            RebuildPageTabs();

            HasSearched = true;
            StatusMessage = Results.Count == 0
                ? EmptyLabel
                : _contentType switch
                {
                    ContentType.ResourcePack => Loc.F("ResourcePackBrowser.Results", TotalHits),
                    ContentType.ShaderPack => Loc.F("ShaderBrowser.Results", TotalHits),
                    _ => Loc.F("ModBrowser.Results", TotalHits)
                };
            UpdateSelectionState();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            StatusMessage = Loc.T("Content.Manager.SearchFailed");
            _logger.Warning($"{ActiveSource} {_contentType} search failed: {ex.Message}", "Content");
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(CanGoPrevious));
            OnPropertyChanged(nameof(CanGoNext));
        }
    }

    [RelayCommand]
    private async Task InstallSelectedAsync()
    {
        var selected = SelectedItems.Where(item => !item.IsInstalled).ToList();
        if (selected.Count == 0 || IsBusy) return;

        IsBusy = true;
        ErrorMessage = null;
        var installed = 0;
        try
        {
            foreach (var item in selected)
            {
                item.IsInstalling = true;
                StatusMessage = Loc.F("ModBrowser.InstallProgress", item.Title);
                var itemType = item.Hit.ContentKind;
                var isCf = item.Hit.Source == ContentSource.CurseForge;
                try
                {
                    var project = isCf
                        ? await _curseForge.GetProjectAsync(item.Hit.ProjectId)
                        : await _modrinth.GetProjectAsync(item.Hit.ProjectId);

                    ModrinthVersion? version = item.SelectedVersion;
                    if (version is null)
                    {
                        var versions = isCf
                            ? await _curseForge.GetVersionsAsync(project.Id, itemType, GameVersion, _installation.Loader)
                            : await _modrinth.GetVersionsAsync(project.Id, itemType, GameVersion, _installation.Loader);
                        version = versions.FirstOrDefault();
                    }

                    if (version is null)
                        throw new InvalidOperationException(Loc.T("Content.Error.NoCompatibleVersion"));

                    var progress = new Progress<string>(message => StatusMessage = message);
                    var result = isCf
                        ? await _manager.InstallFromCurseForgeAsync(_installation, itemType,
                            project, version, item.Hit.Author, true, progress)
                        : await _manager.InstallFromModrinthAsync(_installation, itemType,
                            project, version, item.Hit.Author, true, progress);

                    item.IsInstalled = true;
                    _installedProjectKeys.Add(InstalledKey(itemType, project.Id));
                    RemoveSelectedRecord(SelectionKey(item.Hit));
                    installed++;

                    if (result.HasWarnings)
                        _logger.Warning(
                            $"{itemType} {project.Title} installed with warnings: {string.Join("; ", result.Warnings)}",
                            "Content");
                }
                catch (Exception ex)
                {
                    ErrorMessage = ex.Message;
                    _logger.Error($"Could not install {itemType} {item.Title} from {item.Hit.Source}.", ex, "Content");
                    _notifications.Error(Loc.T("Content.Manager.InstallFailedTitle"), ex.Message);
                }
                finally
                {
                    item.IsInstalling = false;
                }
            }

            if (installed > 0)
            {
                await ReloadInstalledAsync();
                IsReviewOpen = false;
                var summary = _contentType switch
                {
                    ContentType.ResourcePack => Loc.F("ResourcePackBrowser.InstallSummary", installed),
                    ContentType.ShaderPack => Loc.F("ShaderBrowser.InstallSummary", installed),
                    _ => Loc.F("ModBrowser.InstallSummary", installed)
                };
                StatusMessage = summary;
                _notifications.Success(Loc.T("Content.Manager.InstalledTitle"), summary);
            }
        }
        finally
        {
            IsBusy = false;
            UpdateSelectionState();
        }
    }

    private void SwitchSource(ContentSource source)
    {
        if (ActiveSource == source || IsBusy) return;
        ActiveSource = source;
        _settings.Settings.PreferredModSource = source.ToString();
        _ = _settings.SaveAsync();
        OnPropertyChanged(nameof(IsModrinthSource));
        OnPropertyChanged(nameof(IsCurseForgeSource));
        OnPropertyChanged(nameof(ActiveSourceName));
        OnPropertyChanged(nameof(SearchPlaceholder));
        OnPropertyChanged(nameof(Hint));
        OnPropertyChanged(nameof(CanSearch));
        if (_initialized)
            _ = SearchPageCoreAsync(1);
    }

    private void RebuildPageTabs()
    {
        PageTabs.Clear();
        if (TotalPages <= 1)
        {
            OnPropertyChanged(nameof(ShowPagination));
            OnPropertyChanged(nameof(CanGoPrevious));
            OnPropertyChanged(nameof(CanGoNext));
            return;
        }

        void AddPage(int p) => PageTabs.Add(new ModBrowserPageTabViewModel(p, p == CurrentPage));
        void AddEllipsis() => PageTabs.Add(new ModBrowserPageTabViewModel(null, false));

        if (TotalPages <= 9)
        {
            for (var p = 1; p <= TotalPages; p++)
                AddPage(p);
        }
        else if (CurrentPage <= 5)
        {
            for (var p = 1; p <= 7; p++)
                AddPage(p);
            AddEllipsis();
            AddPage(TotalPages);
        }
        else if (CurrentPage >= TotalPages - 4)
        {
            AddPage(1);
            AddEllipsis();
            for (var p = TotalPages - 6; p <= TotalPages; p++)
                AddPage(p);
        }
        else
        {
            AddPage(1);
            AddEllipsis();
            for (var p = CurrentPage - 2; p <= CurrentPage + 2; p++)
                AddPage(p);
            AddEllipsis();
            AddPage(TotalPages);
        }

        OnPropertyChanged(nameof(ShowPagination));
        OnPropertyChanged(nameof(CanGoPrevious));
        OnPropertyChanged(nameof(CanGoNext));
    }

    private async Task ReloadInstalledAsync()
    {
        try
        {
            var entries = await _index.LoadAsync(_installation);
            _installedProjectKeys.Clear();
            foreach (var entry in entries.Where(entry => !string.IsNullOrWhiteSpace(entry.ProjectId)))
                _installedProjectKeys.Add(InstalledKey(entry.Type, entry.ProjectId!));
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not read installed content entries: {ex.Message}", "Content");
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
            _logger.Debug($"Could not load content icon {url}: {ex.Message}", "Content");
        }
        finally
        {
            _iconLoading.Remove(url);
        }
    }

    private void ClearResults()
    {
        foreach (var item in Results)
        {
            if (!_selectedByKey.ContainsKey(SelectionKey(item.Hit)))
                item.PropertyChanged -= OnHitPropertyChanged;
        }

        Results.Clear();
    }

    private void OnHitPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not EditorModrinthHitViewModel hit || e.PropertyName is not nameof(EditorModrinthHitViewModel.IsSelected))
            return;

        var key = SelectionKey(hit.Hit);
        if (hit.IsSelected && !hit.IsInstalled)
        {
            if (!_selectedByKey.ContainsKey(key))
            {
                _selectedByKey[key] = hit;
                SelectedItems.Add(hit);
            }

            if (!hit.HasAvailableVersions && !hit.IsLoadingVersions)
                _ = LoadVersionsForHitAsync(hit);
        }
        else
        {
            RemoveSelectedRecord(key);
        }

        UpdateSelectionState();
    }

    private void RemoveSelectedRecord(string key)
    {
        if (_selectedByKey.Remove(key, out var existing))
        {
            SelectedItems.Remove(existing);
            if (!Results.Contains(existing))
                existing.PropertyChanged -= OnHitPropertyChanged;
        }
    }

    private async Task LoadVersionsForHitAsync(EditorModrinthHitViewModel item)
    {
        item.IsLoadingVersions = true;
        try
        {
            var versions = item.Hit.Source == ContentSource.CurseForge
                ? await _curseForge.GetVersionsAsync(item.Hit.ProjectId, item.Hit.ContentKind, GameVersion, _installation.Loader)
                : await _modrinth.GetVersionsAsync(item.Hit.ProjectId, item.Hit.ContentKind, GameVersion, _installation.Loader);
            await Dispatcher.UIThread.InvokeAsync(() => item.SetAvailableVersions(versions));
        }
        catch (Exception ex)
        {
            _logger.Debug($"Could not load versions for {item.Title}: {ex.Message}", "Content");
        }
        finally
        {
            item.IsLoadingVersions = false;
        }
    }

    private void UpdateSelectionState()
    {
        SelectedCount = SelectedItems.Count(item => !item.IsInstalled);
    }

    private static string SelectionKey(ModrinthSearchHit hit)
        => $"{hit.Source}:{hit.ContentKind}:{hit.ProjectId}";

    private static string InstalledKey(ContentType type, string projectId)
        => $"{type}:{projectId}";

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanSearch));
        OnPropertyChanged(nameof(CanInstallSelected));
        OnPropertyChanged(nameof(CanGoPrevious));
        OnPropertyChanged(nameof(CanGoNext));
        OnPropertyChanged(nameof(HasNoResults));
        OnPropertyChanged(nameof(ShowEmptyHint));
    }

    partial void OnSelectedCountChanged(int value)
    {
        OnPropertyChanged(nameof(SelectionLabel));
        OnPropertyChanged(nameof(ConfirmButtonLabel));
        OnPropertyChanged(nameof(ReviewTitle));
        OnPropertyChanged(nameof(CanInstallSelected));
    }

    partial void OnHasSearchedChanged(bool value)
    {
        OnPropertyChanged(nameof(HasNoResults));
        OnPropertyChanged(nameof(ShowEmptyHint));
    }

    partial void OnSelectedSortChanged(ModBrowserSortOption? value)
    {
        if (_initialized && HasSearched && !IsBusy)
            _ = SearchPageCoreAsync(1);
    }
}
