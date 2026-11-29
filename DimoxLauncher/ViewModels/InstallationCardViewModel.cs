using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Utilities;

namespace DimoxLauncher.ViewModels;

/// <summary>Presentation wrapper for one installation card. Keeps view logic out of the model.</summary>
public partial class InstallationCardViewModel : ObservableObject, IDisposable
{
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isInstalled;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string? _busyMessage;
    [ObservableProperty] private string _installStatusDetail = Loc.T("Installations.Card.NotInstalled");

    public InstallationCardViewModel(Installation installation)
    {
        Installation = installation;
        Installation.PropertyChanged += OnInstallationChanged;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
    }

    public Installation Installation { get; }
    public string Id => Installation.Id;
    public string Name => Installation.Name;
    public string IconKey => Installation.IconKey;
    public string? CustomIconPath => !string.IsNullOrWhiteSpace(Installation.IconPath) && File.Exists(Installation.IconPath)
        ? Installation.IconPath
        : null;
    public string VersionLabel => Installation.VersionLabel;
    public string LoaderLabel => Installation.LoaderLabel;
    public ModLoaderType Loader => Installation.Loader;
    public bool IsModded => Installation.Loader.IsModded();
    public string MinecraftVersion => Installation.MinecraftVersion;
    public string GameDirectory => Installation.GameDirectory;
    public string Notes => Installation.Notes;
    public string MemoryLabel => $"{Installation.MinMemoryMb:N0}–{Installation.MaxMemoryMb:N0} MB";
    public string LastPlayedLabel => Installation.LastPlayedUtc is null
        ? Loc.T("Installations.Card.NeverPlayed")
        : Loc.F("Installations.Card.LastPlayed", Format.RelativeDate(Installation.LastPlayedUtc));
    public bool IsEnabled => Installation.IsEnabled;

    public string StatusLabel => IsBusy
        ? BusyMessage ?? Loc.T("Common.Working")
        : IsRunning
            ? Loc.T("Installations.Card.Running")
            : !Installation.IsEnabled
                ? Loc.T("Installations.Card.Disabled")
                : IsInstalled ? Loc.T("Installations.Card.ReadyToLaunch") : Loc.T("Installations.Card.SetupRequired");

    public string PrimaryActionLabel => IsRunning
        ? Loc.T("Installations.Card.PrimaryStop")
        : IsInstalled ? Loc.T("Installations.Card.PrimaryPlay") : Loc.T("Installations.Card.PrimaryInstall");
    public string PrimaryActionIcon => IsRunning ? "IconStop" : IsInstalled ? "IconPlay" : "IconDownload";

    public string StatusDetail => IsBusy
        ? BusyMessage ?? Loc.T("Installations.Card.InProgress")
        : IsRunning
            ? Loc.T("Installations.Card.MinecraftRunning")
            : IsInstalled
                ? InstallStatusDetail
                : Loc.T("Installations.Card.OpenSettings");

    public bool ShowInstallBadge => !IsInstalled && !IsBusy;

    public void MarkInstalled(string detail)
    {
        IsInstalled = true;
        InstallStatusDetail = detail;
        OnPropertyChanged(nameof(StatusDetail));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(PrimaryActionLabel));
        OnPropertyChanged(nameof(PrimaryActionIcon));
        OnPropertyChanged(nameof(ShowInstallBadge));
    }

    public void MarkNotInstalled()
    {
        IsInstalled = false;
        InstallStatusDetail = Loc.T("Installations.Card.NotInstalled");
        OnPropertyChanged(nameof(StatusDetail));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(PrimaryActionLabel));
        OnPropertyChanged(nameof(ShowInstallBadge));
    }

    public void FinishOperation()
    {
        IsBusy = false;
        BusyMessage = null;
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(StatusDetail));
    }

    public void BeginOperation(string message)
    {
        IsBusy = true;
        BusyMessage = message;
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(StatusDetail));
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(StatusDetail));
        OnPropertyChanged(nameof(ShowInstallBadge));
    }

    partial void OnIsRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(StatusDetail));
        OnPropertyChanged(nameof(PrimaryActionLabel));
        OnPropertyChanged(nameof(PrimaryActionIcon));
    }

    partial void OnIsInstalledChanged(bool value)
    {
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(StatusDetail));
        OnPropertyChanged(nameof(PrimaryActionLabel));
        OnPropertyChanged(nameof(PrimaryActionIcon));
        OnPropertyChanged(nameof(ShowInstallBadge));
    }

    partial void OnBusyMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(StatusDetail));
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => RefreshAll();

    public void RefreshAll()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(IconKey));
        OnPropertyChanged(nameof(CustomIconPath));
        OnPropertyChanged(nameof(VersionLabel));
        OnPropertyChanged(nameof(LoaderLabel));
        OnPropertyChanged(nameof(Loader));
        OnPropertyChanged(nameof(IsModded));
        OnPropertyChanged(nameof(MinecraftVersion));
        OnPropertyChanged(nameof(GameDirectory));
        OnPropertyChanged(nameof(Notes));
        OnPropertyChanged(nameof(MemoryLabel));
        OnPropertyChanged(nameof(LastPlayedLabel));
        OnPropertyChanged(nameof(IsEnabled));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(StatusDetail));
        OnPropertyChanged(nameof(PrimaryActionLabel));
        OnPropertyChanged(nameof(PrimaryActionIcon));
        OnPropertyChanged(nameof(ShowInstallBadge));
    }

    private void OnInstallationChanged(object? sender, PropertyChangedEventArgs e) => RefreshAll();

    public void Dispose()
    {
        Installation.PropertyChanged -= OnInstallationChanged;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
