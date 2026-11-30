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

/// <summary>
/// Standalone Modrinth browser used by the installation editor. Selections persist across
/// searches so the user can collect multiple mods, resource packs or shaders, review the
/// complete list in the confirmation overlay and remove extras before installing.
/// </summary>
public sealed partial class ModBrowserViewModel : ObservableObject
{
    private readonly Installation _installation;
    private readonly ContentType _contentType;
    private readonly ContentIndexService _index;
    private readonly ContentManagerService _manager;
    private readonly ModrinthClient _modrinth;
    private readonly HttpClientService _http;
    private readonly NotificationService _notifications;
    private readonly IAppLogger _logger;
    private readonly HashSet<string> _installedProjectIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, EditorModrinthHitViewModel> _selectedByProject = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Bitmap?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _iconLoading = new(StringComparer.OrdinalIgnoreCase);
    private bool _initialized;

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private ModBrowserSortOption? _selectedSort;
    [ObservableProperty] private int _selectedCount;
    [ObservableProperty] private bool _hasSearched;
    [ObservableProperty] private bool _isReviewOpen;

    public ModBrowserViewModel(Installation installation, ContentIndexService index,
        ContentManagerService manager, ModrinthClient modrinth, HttpClientService http,
        NotificationService notifications, IAppLogger logger, ContentType contentType = ContentType.Mod)
    {
        _installation = installation;
        _contentType = contentType;
        _index = index;
        _manager = manager;
        _modrinth = modrinth;
        _http = http;
        _notifications = notifications;
        _logger = logger;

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
    public string Header => Loc.T("ModBrowser.Source.Modrinth");
    public string SourcesLabel => Loc.T("ModBrowser.Sources");
    public string BrandsLabel => Loc.T("ModBrowser.Source.Online");
    public string SearchPlaceholder => _contentType switch
    {
        ContentType.ResourcePack => Loc.T("ResourcePackBrowser.SearchPlaceholder"),
        ContentType.ShaderPack => Loc.T("ShaderBrowser.SearchPlaceholder"),
        _ => Loc.T("ModBrowser.SearchPlaceholder")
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
            : _contentType switch
            {
                ContentType.ResourcePack => Loc.T("ResourcePackBrowser.SearchHint"),
                ContentType.ShaderPack => Loc.T("ShaderBrowser.SearchHint"),
                _ => Loc.T("ModBrowser.SearchHint")
            };

    public bool CanSearch => !IsBusy && HasGameVersion && IsLoaderSupported;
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
            await SearchAsync();
        else
            StatusMessage = Hint;
    }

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
    private async Task SearchAsync()
    {
        if (!CanSearch)
        {
            StatusMessage = Hint;
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        StatusMessage = Loc.T("Content.Manager.Searching");
        try
        {
            var hits = await _modrinth.SearchAsync(_contentType, SearchText.Trim(), GameVersion,
                _installation.Loader, sortIndex: SelectedSort?.Key ?? "relevance");
            ClearResults();
            foreach (var hit in hits.Where(hit => !string.IsNullOrWhiteSpace(hit.ProjectId)))
            {
                EditorModrinthHitViewModel item;
                if (_selectedByProject.TryGetValue(hit.ProjectId, out var existing))
                {
                    existing.IsInstalled = _installedProjectIds.Contains(hit.ProjectId);
                    item = existing;
                }
                else
                {
                    item = new EditorModrinthHitViewModel(hit)
                    {
                        IsInstalled = _installedProjectIds.Contains(hit.ProjectId)
                    };
                    item.PropertyChanged += OnHitPropertyChanged;
                    if (!string.IsNullOrWhiteSpace(hit.IconUrl))
                        _ = LoadIconAsync(item, hit.IconUrl!);
                }

                Results.Add(item);
            }

            HasSearched = true;
            StatusMessage = Results.Count == 0
                ? EmptyLabel
                : _contentType switch
                {
                    ContentType.ResourcePack => Loc.F("ResourcePackBrowser.Results", Results.Count),
                    ContentType.ShaderPack => Loc.F("ShaderBrowser.Results", Results.Count),
                    _ => Loc.F("ModBrowser.Results", Results.Count)
                };
            UpdateSelectionState();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            StatusMessage = Loc.T("Content.Manager.SearchFailed");
            _logger.Warning($"Modrinth {_contentType} search failed: {ex.Message}", "Content");
        }
        finally
        {
            IsBusy = false;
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
                try
                {
                    var project = await _modrinth.GetProjectAsync(item.Hit.ProjectId);
                    ModrinthVersion? version = item.SelectedVersion;
                    if (version is null)
                    {
                        var versions = await _modrinth.GetVersionsAsync(project.Id, _contentType,
                            GameVersion, _installation.Loader);
                        version = versions.FirstOrDefault();
                    }

                    if (version is null)
                        throw new InvalidOperationException(Loc.T("Content.Error.NoCompatibleVersion"));

                    var progress = new Progress<string>(message => StatusMessage = message);
                    var result = await _manager.InstallFromModrinthAsync(_installation, _contentType,
                        project, version, item.Hit.Author, true, progress);

                    item.IsInstalled = true;
                    _installedProjectIds.Add(project.Id);
                    RemoveSelectedRecord(project.Id);
                    installed++;

                    if (result.HasWarnings)
                        _logger.Warning(
                            $"{_contentType} {project.Title} installed with warnings: {string.Join("; ", result.Warnings)}",
                            "Content");
                }
                catch (Exception ex)
                {
                    ErrorMessage = ex.Message;
                    _logger.Error($"Could not install {_contentType} {item.Title} from Modrinth.", ex, "Content");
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

    private async Task ReloadInstalledAsync()
    {
        try
        {
            var entries = await _index.LoadAsync(_installation);
            _installedProjectIds.Clear();
            foreach (var entry in entries.Where(entry =>
                         entry.Type == _contentType && !string.IsNullOrWhiteSpace(entry.ProjectId)))
                _installedProjectIds.Add(entry.ProjectId!);
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not read installed {_contentType} entries: {ex.Message}", "Content");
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
            _logger.Debug($"Could not load Modrinth icon {url}: {ex.Message}", "Content");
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
            if (!_selectedByProject.ContainsKey(item.Hit.ProjectId))
                item.PropertyChanged -= OnHitPropertyChanged;
        }

        Results.Clear();
    }

    private void OnHitPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not EditorModrinthHitViewModel hit || e.PropertyName is not nameof(EditorModrinthHitViewModel.IsSelected))
            return;

        if (hit.IsSelected && !hit.IsInstalled)
        {
            if (!_selectedByProject.ContainsKey(hit.Hit.ProjectId))
            {
                _selectedByProject[hit.Hit.ProjectId] = hit;
                SelectedItems.Add(hit);
            }

            if (!hit.HasAvailableVersions && !hit.IsLoadingVersions)
                _ = LoadVersionsForHitAsync(hit);
        }
        else
        {
            RemoveSelectedRecord(hit.Hit.ProjectId);
        }

        UpdateSelectionState();
    }

    private void RemoveSelectedRecord(string projectId)
    {
        if (_selectedByProject.Remove(projectId, out var existing))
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
            var versions = await _modrinth.GetVersionsAsync(item.Hit.ProjectId, _contentType,
                GameVersion, _installation.Loader);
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
            _ = SearchAsync();
    }
}
