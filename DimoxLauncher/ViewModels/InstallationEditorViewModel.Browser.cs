using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Services;
using DimoxLauncher.Services.Content;
using DimoxLauncher.Services.Minecraft;

namespace DimoxLauncher.ViewModels;

/// <summary>
/// The seven-tab installation editor: general settings plus screenshots, worlds, servers
/// and the three content managers. This part owns the instance browser tabs so the main
/// settings view model stays readable.
/// </summary>
public partial class InstallationEditorViewModel
{
    private bool _screenshotsLoaded;
    private bool _worldsLoaded;
    private bool _serversLoaded;
    private bool _loaderPolicyPending;

    public bool HasScreenshots => Screenshots.Count > 0;
    public bool HasNoScreenshots => Screenshots.Count == 0 && !IsTabBusy;
    public bool HasWorlds => Worlds.Count > 0;
    public bool HasNoWorlds => Worlds.Count == 0 && !IsTabBusy;
    public bool HasServers => Servers.Count > 0;
    public bool HasNoServers => Servers.Count == 0 && !IsTabBusy;
    public bool IsEditingServer => SelectedServer is not null;
    public string ServerFormTitle => SelectedServer is null
        ? Loc.T("Editor.Servers.AddTitle")
        : Loc.T("Editor.Servers.EditTitle");
    public string ScreenshotCountLabel => Loc.F("Editor.Screenshots.Count", Screenshots.Count);
    public string WorldCountLabel => Loc.F("Editor.Worlds.Count", Worlds.Count);
    public string ServerCountLabel => Loc.F("Editor.Servers.Count", Servers.Count);

    private Installation CreateSnapshot()
    {
        var directory = GameDirectory;
        try
        {
            if (!string.IsNullOrWhiteSpace(directory))
                directory = AppPaths.NormalizePath(directory);
        }
        catch
        {
        }

        if (string.IsNullOrWhiteSpace(directory))
            directory = _paths.GetInstanceDirectory(_installationId);

        return new Installation
        {
            Id = _installationId,
            Name = string.IsNullOrWhiteSpace(Name) ? Loc.T("Editor.NewTitle") : Name.Trim(),
            MinecraftVersion = MinecraftVersion,
            Loader = Loader,
            LoaderVersion = LoaderVersion,
            VersionId = VersionId,
            GameDirectory = directory,
            CreatedUtc = _existing?.CreatedUtc ?? DateTime.UtcNow
        };
    }

    private async Task OpenContentBrowserAsync(ContentType type)
    {
        if (ContentPolicyService.IsBlockedForLoader(Loader, type))
        {
            _notifications.Warning(Loc.T("ModBrowser.CannotOpenTitle"),
                type == ContentType.ShaderPack ? Loc.T("ShaderBrowser.Vanilla") : Loc.T("ModBrowser.Vanilla"));
            return;
        }

        if (string.IsNullOrWhiteSpace(MinecraftVersion))
        {
            _notifications.Warning(Loc.T("ModBrowser.CannotOpenTitle"), Loc.T("ModBrowser.NoVersion"));
            return;
        }

        var browser = new ModBrowserViewModel(CreateSnapshot(), _contentIndex, _content, _modrinth,
            _http, _notifications, _logger, type);
        await _dialogs.ShowModBrowserAsync(browser);

        var tab = type switch
        {
            ContentType.ResourcePack => ResourcePacksTab,
            ContentType.ShaderPack => ShadersTab,
            _ => ModsTab
        };
        if (tab.IsInitialized)
            await tab.LoadAsync();
    }

    private async Task LoadTabAsync(int index)
    {
        try
        {
            switch (index)
            {
                case 1:
                    await LoadScreenshotsAsync(force: !_screenshotsLoaded);
                    break;
                case 2:
                    await LoadWorldsAsync(force: !_worldsLoaded);
                    break;
                case 3:
                    await LoadServersAsync(force: !_serversLoaded);
                    break;
                case 4:
                    if (!ResourcePacksTab.IsInitialized) await ResourcePacksTab.LoadAsync();
                    break;
                case 5:
                    if (!ModsTab.IsInitialized) await ModsTab.LoadAsync();
                    break;
                case 6:
                    if (!ShadersTab.IsInitialized) await ShadersTab.LoadAsync();
                    break;
            }
        }
        catch (Exception ex)
        {
            TabStatus = ex.Message;
            _logger.Warning($"Could not load editor tab {index}: {ex.Message}", "Editor");
        }
    }

    partial void OnSelectedTabIndexChanged(int value) => _ = LoadTabAsync(value);

    /// <summary>
    /// Applies the Vanilla rule (disable mods and shaders, keep files) or evaluates which
    /// disabled files can be restored after switching to a real mod loader. Never enables
    /// anything automatically.
    /// </summary>
    private async Task ApplyLoaderPolicyAsync(bool announce)
    {
        if (IsLoaderPolicyBusy)
        {
            _loaderPolicyPending = true;
            return;
        }

        IsLoaderPolicyBusy = true;
        try
        {
            var disabledMods = 0;
            var disabledShaders = 0;
            LoaderPolicyResult? final = null;

            // Loader selection can change while files are being renamed. Repeat until the
            // policy result matches the loader that is currently selected.
            while (true)
            {
                _loaderPolicyPending = false;
                var loader = Loader;
                var installation = CreateSnapshot();
                var result = await _policy.ApplyLoaderAsync(installation, loader);
                disabledMods += result.DisabledMods;
                disabledShaders += result.DisabledShaders;

                if (loader != Loader || _loaderPolicyPending)
                    continue;

                final = result;
                break;
            }

            RestorableContent.Clear();
            foreach (var item in final.Restorable
                         .OrderBy(item => item.Entry.Type)
                         .ThenBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase))
                RestorableContent.Add(new ContentPolicyItemViewModel(item));

            BlockedContent.Clear();
            foreach (var item in final.Blocked
                         .OrderBy(item => item.Entry.Type)
                         .ThenBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase))
                BlockedContent.Add(new ContentPolicyItemViewModel(item));

            ShowVanillaWarning = Loader == ModLoaderType.Vanilla;
            VanillaWarning = ShowVanillaWarning ? Loc.T("Content.Vanilla.Blocked") : string.Empty;
            LoaderPolicyMessage = BuildLoaderPolicyMessage(final);
            HasLoaderPolicyMessage = !string.IsNullOrWhiteSpace(LoaderPolicyMessage);
            NotifyContentPolicyState();

            if (announce && disabledMods + disabledShaders > 0)
            {
                _notifications.Warning(Loc.T("Content.Policy.AutoDisabledTitle"),
                    Loc.F("Content.Policy.AutoDisabledBody", disabledMods, disabledShaders));
            }

            await RefreshContentTabsAsync();
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not apply the loader policy for '{Name}': {ex.Message}", "Editor");
            if (announce)
                _notifications.Error(Loc.T("Content.Policy.ApplyFailedTitle"), ex.Message);
        }
        finally
        {
            IsLoaderPolicyBusy = false;
        }
    }

    private string BuildLoaderPolicyMessage(LoaderPolicyResult result)
    {
        if (Loader == ModLoaderType.Vanilla)
        {
            return result.DisabledAnything
                ? Loc.F("Content.Policy.VanillaDisabled", result.DisabledMods, result.DisabledShaders)
                : Loc.T("Content.Policy.VanillaNoContent");
        }

        return result.HasRestorable || result.HasBlocked
            ? Loc.F("Content.Policy.RestoreSummary", result.Restorable.Count, result.Blocked.Count)
            : string.Empty;
    }

    private async Task RefreshContentTabsAsync()
    {
        ResourcePacksTab.RefreshLoaderState();
        ModsTab.RefreshLoaderState();
        ShadersTab.RefreshLoaderState();
        try
        {
            if (ResourcePacksTab.IsInitialized) await ResourcePacksTab.LoadAsync();
            if (ModsTab.IsInitialized) await ModsTab.LoadAsync();
            if (ShadersTab.IsInitialized) await ShadersTab.LoadAsync();
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not refresh content tabs: {ex.Message}", "Editor");
        }
    }

    [RelayCommand]
    private async Task EnableCompatibleContentAsync()
    {
        await EnablePolicyItemsAsync(RestorableContent.Where(item => item.IsCompatible)
            .Select(item => item.Item).ToList());
    }

    [RelayCommand]
    private async Task EnablePolicyItemAsync(ContentPolicyItemViewModel? item)
    {
        if (item is null || !item.IsCompatible) return;
        await EnablePolicyItemsAsync(new[] { item.Item });
    }

    private async Task EnablePolicyItemsAsync(IReadOnlyList<ContentPolicyItem> items)
    {
        if (IsLoaderPolicyBusy || Loader == ModLoaderType.Vanilla || items.Count == 0) return;
        IsLoaderPolicyBusy = true;
        var enabled = 0;
        try
        {
            enabled = await _policy.EnableCompatibleAsync(CreateSnapshot(), items);
            if (enabled > 0)
                _notifications.Success(Loc.T("Content.Policy.EnabledTitle"),
                    Loc.F("Content.Policy.EnabledBody", enabled));
        }
        catch (Exception ex)
        {
            _logger.Error("Could not re-enable compatible content.", ex, "Editor");
            _notifications.Error(Loc.T("Content.Policy.EnableFailedTitle"), ex.Message);
        }
        finally
        {
            IsLoaderPolicyBusy = false;
        }

        if (enabled > 0)
            await ApplyLoaderPolicyAsync(announce: false);
    }

    private void NotifyContentPolicyState()
    {
        OnPropertyChanged(nameof(HasRestorableContent));
        OnPropertyChanged(nameof(HasBlockedContent));
        OnPropertyChanged(nameof(HasLoaderPolicyReport));
        OnPropertyChanged(nameof(RestorableHeader));
        OnPropertyChanged(nameof(BlockedHeader));
        OnPropertyChanged(nameof(EnableCompatibleLabel));
    }

    [RelayCommand]
    private async Task RefreshScreenshotsAsync() => await LoadScreenshotsAsync(force: true);

    private async Task LoadScreenshotsAsync(bool force)
    {
        if (!force || IsTabBusy) return;
        IsTabBusy = true;
        TabStatus = string.Empty;
        try
        {
            var items = await _screenshots.GetScreenshotsAsync(CreateSnapshot());
            Screenshots.Clear();
            foreach (var item in items)
                Screenshots.Add(new EditorScreenshotViewModel(item));
            _screenshotsLoaded = true;
            OnPropertyChanged(nameof(HasScreenshots));
            OnPropertyChanged(nameof(HasNoScreenshots));
            OnPropertyChanged(nameof(ScreenshotCountLabel));
        }
        catch (Exception ex)
        {
            TabStatus = ex.Message;
        }
        finally
        {
            IsTabBusy = false;
            OnPropertyChanged(nameof(HasNoScreenshots));
        }
    }

    [RelayCommand]
    private void OpenScreenshotsFolder()
        => _dialogs.OpenFolder(Path.Combine(CreateSnapshot().GameDirectory, "screenshots"));

    [RelayCommand]
    private void OpenScreenshot(EditorScreenshotViewModel? item)
    {
        if (item is null) return;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = item.Path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _notifications.Warning(Loc.T("Editor.Screenshots.OpenFailed"), ex.Message);
        }
    }

    [RelayCommand]
    private async Task DeleteScreenshotAsync(EditorScreenshotViewModel? item)
    {
        if (item is null || IsTabBusy) return;
        var confirmed = await _dialogs.ConfirmAsync(
            Loc.T("Screenshots.Delete.Title"),
            Loc.F("Screenshots.Delete.Body", item.FileName),
            Loc.T("Common.Delete"), Loc.T("Common.Cancel"), destructive: true);
        if (!confirmed) return;

        try
        {
            await _screenshots.DeleteAsync(item.Info);
            Screenshots.Remove(item);
            if (ReferenceEquals(SelectedScreenshot, item)) SelectedScreenshot = null;
            OnPropertyChanged(nameof(HasScreenshots));
            OnPropertyChanged(nameof(HasNoScreenshots));
            OnPropertyChanged(nameof(ScreenshotCountLabel));
        }
        catch (Exception ex)
        {
            _notifications.Error(Loc.T("Screenshots.Delete.Failed"), ex.Message);
        }
    }

    [RelayCommand]
    private async Task RefreshWorldsAsync() => await LoadWorldsAsync(force: true);

    private async Task LoadWorldsAsync(bool force)
    {
        if (!force || IsTabBusy) return;
        IsTabBusy = true;
        TabStatus = string.Empty;
        try
        {
            var items = await _worlds.GetWorldsAsync(CreateSnapshot());
            Worlds.Clear();
            foreach (var item in items)
                Worlds.Add(new EditorWorldViewModel(item));
            _worldsLoaded = true;
            OnPropertyChanged(nameof(HasWorlds));
            OnPropertyChanged(nameof(HasNoWorlds));
            OnPropertyChanged(nameof(WorldCountLabel));
        }
        catch (Exception ex)
        {
            TabStatus = ex.Message;
        }
        finally
        {
            IsTabBusy = false;
            OnPropertyChanged(nameof(HasNoWorlds));
        }
    }

    [RelayCommand]
    private void OpenWorldsFolder()
        => _dialogs.OpenFolder(Path.Combine(CreateSnapshot().GameDirectory, "saves"));

    [RelayCommand]
    private void OpenWorldFolder(EditorWorldViewModel? item)
    {
        if (item is null) return;
        _dialogs.OpenFolder(item.FolderPath);
    }

    [RelayCommand]
    private async Task DeleteWorldAsync(EditorWorldViewModel? item)
    {
        if (item is null || IsTabBusy) return;
        var confirmed = await _dialogs.ConfirmAsync(
            Loc.T("Worlds.Delete.Title"),
            Loc.F("Worlds.Delete.Body", item.Name),
            Loc.T("Common.Delete"), Loc.T("Common.Cancel"), destructive: true);
        if (!confirmed) return;

        try
        {
            await _worlds.DeleteAsync(item.Info);
            Worlds.Remove(item);
            if (ReferenceEquals(SelectedWorld, item)) SelectedWorld = null;
            OnPropertyChanged(nameof(HasWorlds));
            OnPropertyChanged(nameof(HasNoWorlds));
            OnPropertyChanged(nameof(WorldCountLabel));
        }
        catch (Exception ex)
        {
            _notifications.Error(Loc.T("Worlds.Delete.Failed"), ex.Message);
        }
    }

    [RelayCommand]
    private async Task RefreshServersAsync() => await LoadServersAsync(force: true);

    private async Task LoadServersAsync(bool force)
    {
        if (!force || IsTabBusy) return;
        IsTabBusy = true;
        TabStatus = string.Empty;
        try
        {
            var items = await _servers.LoadAsync(CreateSnapshot());
            Servers.Clear();
            foreach (var item in items)
                Servers.Add(new EditorServerViewModel(item));
            _serversLoaded = true;
            OnPropertyChanged(nameof(HasServers));
            OnPropertyChanged(nameof(HasNoServers));
            OnPropertyChanged(nameof(ServerCountLabel));
        }
        catch (Exception ex)
        {
            TabStatus = ex.Message;
        }
        finally
        {
            IsTabBusy = false;
            OnPropertyChanged(nameof(HasNoServers));
        }
    }

    [RelayCommand]
    private void NewServer()
    {
        SelectedServer = null;
        ServerName = string.Empty;
        ServerAddress = string.Empty;
        ServerDescription = string.Empty;
        ServerError = null;
        OnPropertyChanged(nameof(IsEditingServer));
        OnPropertyChanged(nameof(ServerFormTitle));
    }

    [RelayCommand]
    private void EditServer(EditorServerViewModel? item)
    {
        if (item is null) return;
        SelectedServer = item;
        ServerName = item.Entry.Name;
        ServerAddress = item.Entry.Address;
        ServerDescription = item.Entry.Description;
        ServerError = null;
        OnPropertyChanged(nameof(IsEditingServer));
        OnPropertyChanged(nameof(ServerFormTitle));
    }

    [RelayCommand]
    private async Task SaveServerAsync()
    {
        if (IsTabBusy) return;
        ServerError = null;

        var name = ServerName.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ServerError = Loc.T("Editor.Servers.NameRequired");
            return;
        }

        var validation = ServerListService.ValidateAddress(ServerAddress);
        if (!validation.IsValid)
        {
            ServerError = Loc.T(validation.ErrorKey ?? "Servers.Error.AddressInvalid");
            return;
        }

        if (Servers.Any(item => !ReferenceEquals(item, SelectedServer) &&
                                item.Entry.Address.Equals(validation.NormalizedAddress,
                                    StringComparison.OrdinalIgnoreCase)))
        {
            ServerError = Loc.T("Editor.Servers.Duplicate");
            return;
        }

        IsTabBusy = true;
        try
        {
            var entry = SelectedServer?.Entry ?? new ServerEntry();
            entry.Name = name;
            entry.Address = validation.NormalizedAddress;
            entry.Description = ServerDescription.Trim();

            if (SelectedServer is null)
            {
                var item = new EditorServerViewModel(entry);
                Servers.Add(item);
                SelectedServer = item;
            }
            else
            {
                SelectedServer.Refresh();
            }

            await _servers.SaveAsync(CreateSnapshot(), Servers.Select(item => item.Entry).ToList());
            ServerName = string.Empty;
            ServerAddress = string.Empty;
            ServerDescription = string.Empty;
            SelectedServer = null;
            OnPropertyChanged(nameof(HasServers));
            OnPropertyChanged(nameof(HasNoServers));
            OnPropertyChanged(nameof(ServerCountLabel));
            OnPropertyChanged(nameof(IsEditingServer));
            OnPropertyChanged(nameof(ServerFormTitle));
            _notifications.Success(Loc.T("Editor.Servers.SavedTitle"), Loc.T("Editor.Servers.SavedBody"));
        }
        catch (Exception ex)
        {
            ServerError = ex.Message;
            _logger.Error("Could not save servers.dat.", ex, "Servers");
        }
        finally
        {
            IsTabBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteServerAsync(EditorServerViewModel? item)
    {
        if (item is null || IsTabBusy) return;
        var confirmed = await _dialogs.ConfirmAsync(
            Loc.T("Servers.Delete.Title"),
            Loc.F("Servers.Delete.Body", item.Name),
            Loc.T("Common.Delete"), Loc.T("Common.Cancel"), destructive: true);
        if (!confirmed) return;

        IsTabBusy = true;
        try
        {
            Servers.Remove(item);
            await _servers.SaveAsync(CreateSnapshot(), Servers.Select(server => server.Entry).ToList());
            if (ReferenceEquals(SelectedServer, item)) NewServer();
            OnPropertyChanged(nameof(HasServers));
            OnPropertyChanged(nameof(HasNoServers));
            OnPropertyChanged(nameof(ServerCountLabel));
        }
        catch (Exception ex)
        {
            _notifications.Error(Loc.T("Servers.Delete.Failed"), ex.Message);
        }
        finally
        {
            IsTabBusy = false;
        }
    }

    [RelayCommand]
    private void OpenServerFolder()
        => _dialogs.OpenFolder(CreateSnapshot().GameDirectory);

    partial void OnSelectedServerChanged(EditorServerViewModel? value)
    {
        OnPropertyChanged(nameof(IsEditingServer));
        OnPropertyChanged(nameof(ServerFormTitle));
    }

    partial void OnServerNameChanged(string value) => ServerError = null;
    partial void OnServerAddressChanged(string value) => ServerError = null;
}
