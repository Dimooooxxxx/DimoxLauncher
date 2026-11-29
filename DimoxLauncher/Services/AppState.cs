using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DimoxLauncher.Database;
using DimoxLauncher.Models;

namespace DimoxLauncher.Services;

/// <summary>
/// Shared, observable launcher state: accounts, installations and the current selection.
/// </summary>
public sealed partial class AppState : ObservableObject
{
    private readonly InstallationRepository _installations;
    private readonly AccountRepository _accounts;
    private readonly SettingsService _settings;
    private readonly IAppLogger _logger;
    private readonly AppPaths _paths;

    public AppState(InstallationRepository installations, AccountRepository accounts, SettingsService settings, IAppLogger logger, AppPaths paths)
    {
        _installations = installations;
        _accounts = accounts;
        _settings = settings;
        _logger = logger;
        _paths = paths;
    }

    public ObservableCollection<Installation> Installations { get; } = new();
    public ObservableCollection<Account> Accounts { get; } = new();

    [ObservableProperty] private Installation? _selectedInstallation;
    [ObservableProperty] private Account? _activeAccount;
    [ObservableProperty] private bool _isInitialized;

    public bool HasInstallations => Installations.Count > 0;
    public bool HasActiveAccount => ActiveAccount is not null;

    public event EventHandler? SelectionChanged;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await ReloadAccountsAsync(cancellationToken);
        await ReloadInstallationsAsync(cancellationToken);
        ActiveAccount = Accounts.FirstOrDefault(a => a.IsActive) ?? Accounts.FirstOrDefault();

        var savedSelection = _settings.Settings.SelectedInstallationId;
        SelectedInstallation = Installations.FirstOrDefault(i => i.Id == savedSelection)
                               ?? Installations.FirstOrDefault();
        IsInitialized = true;
        _logger.Info($"State loaded: {Installations.Count} installation(s), {Accounts.Count} account(s).", "AppState");
    }

    public async Task ReloadInstallationsAsync(CancellationToken cancellationToken = default)
    {
        var selectedId = SelectedInstallation?.Id;
        var items = await _installations.GetAllAsync(cancellationToken);
        Installations.Clear();
        foreach (var item in items)
            Installations.Add(item);
        OnPropertyChanged(nameof(HasInstallations));
        SelectedInstallation = Installations.FirstOrDefault(i => i.Id == selectedId)
                               ?? (SelectedInstallation is null ? null : Installations.FirstOrDefault());
    }

    public async Task ReloadAccountsAsync(CancellationToken cancellationToken = default)
    {
        var activeId = ActiveAccount?.Id;
        var items = await _accounts.GetAllAsync(cancellationToken);
        Accounts.Clear();
        foreach (var item in items)
            Accounts.Add(item);
        if (activeId is not null)
            ActiveAccount = Accounts.FirstOrDefault(a => a.Id == activeId);
    }

    public async Task AddInstallationAsync(Installation installation, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(installation.GameDirectory))
            installation.GameDirectory = _paths.GetInstanceDirectory(installation.Id);

        await _installations.SaveAsync(installation, cancellationToken);
        var existing = Installations.FirstOrDefault(i => i.Id == installation.Id);
        if (existing is not null)
        {
            var index = Installations.IndexOf(existing);
            Installations[index] = installation;
        }
        else
        {
            Installations.Add(installation);
        }

        OnPropertyChanged(nameof(HasInstallations));
        await SelectInstallationAsync(installation, cancellationToken);
    }

    public async Task UpdateInstallationAsync(Installation installation, CancellationToken cancellationToken = default)
    {
        await _installations.SaveAsync(installation, cancellationToken);
        if (!Installations.Contains(installation))
            Installations.Add(installation);
        if (SelectedInstallation?.Id == installation.Id)
            SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task SelectInstallationAsync(Installation? installation, CancellationToken cancellationToken = default)
    {
        if (installation is not null && !Installations.Contains(installation))
            return;
        SelectedInstallation = installation;
        _settings.Settings.SelectedInstallationId = installation?.Id;
        await _settings.SaveAsync(cancellationToken);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task DeleteInstallationAsync(Installation installation, bool deleteFiles, CancellationToken cancellationToken = default)
    {
        await _installations.DeleteAsync(installation.Id, cancellationToken);
        Installations.Remove(installation);
        if (deleteFiles && Directory.Exists(installation.GameDirectory))
        {
            try { Directory.Delete(installation.GameDirectory, true); }
            catch (Exception ex) { _logger.Warning($"Could not delete {installation.GameDirectory}: {ex.Message}", "AppState"); }
        }

        if (SelectedInstallation?.Id == installation.Id)
            await SelectInstallationAsync(Installations.FirstOrDefault(), cancellationToken);
        OnPropertyChanged(nameof(HasInstallations));
    }

    public async Task SetActiveAccountAsync(Account? account, CancellationToken cancellationToken = default)
    {
        if (account is null)
        {
            await _accounts.ClearActiveAsync(cancellationToken);
            ActiveAccount = null;
            return;
        }

        await _accounts.SetActiveAsync(account.Id, cancellationToken);
        foreach (var item in Accounts)
            item.IsActive = item.Id == account.Id;
        ActiveAccount = account;
    }

    public async Task SaveAccountAsync(Account account, CancellationToken cancellationToken = default)
    {
        await _accounts.SaveAsync(account, cancellationToken);
        if (!Accounts.Contains(account))
            Accounts.Add(account);
        OnPropertyChanged(nameof(HasActiveAccount));
    }

    public async Task RemoveAccountAsync(Account account, CancellationToken cancellationToken = default)
    {
        await _accounts.DeleteAsync(account.Id, cancellationToken);
        Accounts.Remove(account);
        if (ActiveAccount?.Id == account.Id)
            ActiveAccount = Accounts.FirstOrDefault();
        if (ActiveAccount is not null)
            await SetActiveAccountAsync(ActiveAccount, cancellationToken);
        OnPropertyChanged(nameof(HasActiveAccount));
    }

    partial void OnActiveAccountChanged(Account? value)
    {
        OnPropertyChanged(nameof(HasActiveAccount));
    }

    partial void OnSelectedInstallationChanged(Installation? value)
    {
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }
}
