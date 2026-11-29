using CommunityToolkit.Mvvm.ComponentModel;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Services;

namespace DimoxLauncher.ViewModels;

/// <summary>
/// Honest friends page. A real Xbox friends list requires the Xbox Live social service and
/// a signed-in Microsoft/Xbox session; the launcher does not fabricate contacts. The page
/// explains the requirement and links the user to the account section instead.
/// </summary>
public partial class FriendsViewModel : PageViewModelBase
{
    private readonly AppState _appState;
    private readonly LocalizationService _localization;

    [ObservableProperty] private string _statusTitle = string.Empty;
    [ObservableProperty] private string _statusBody = string.Empty;

    public FriendsViewModel(AppState appState)
        : base("Nav.Friends", "Page.Friends.Subtitle")
    {
        _appState = appState;
        _localization = LocalizationService.Instance;
        _appState.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppState.ActiveAccount))
                RefreshState();
        };
        _localization.LanguageChanged += (_, _) => RefreshState();
        RefreshState();
    }

    public bool HasActiveAccount => _appState.ActiveAccount is not null;
    public bool HasMicrosoftAccount => _appState.ActiveAccount?.HasMicrosoftSession == true;
    public bool HasOfflineAccount => _appState.ActiveAccount is { IsOffline: true };
    public bool ShowSignIn => !HasActiveAccount;
    public bool ShowMicrosoftNote => _appState.ActiveAccount is { HasMicrosoftSession: true };
    public bool ShowOfflineNote => _appState.ActiveAccount is { IsOffline: true };
    public string AccountName => _appState.ActiveAccount?.Username ?? Loc.T("Friends.NoAccount");

    public override Task OnNavigatedToAsync(CancellationToken cancellationToken = default)
    {
        RefreshState();
        return Task.CompletedTask;
    }

    private void RefreshState()
    {
        if (!HasActiveAccount)
        {
            StatusTitle = Loc.T("Friends.Status.SignIn.Title");
            StatusBody = Loc.T("Friends.Status.SignIn.Body");
        }
        else if (ShowOfflineNote)
        {
            StatusTitle = Loc.T("Friends.Status.Offline.Title");
            StatusBody = Loc.T("Friends.Status.Offline.Body");
        }
        else
        {
            StatusTitle = Loc.T("Friends.Status.Microsoft.Title");
            StatusBody = Loc.T("Friends.Status.Microsoft.Body");
        }

        OnPropertyChanged(nameof(HasActiveAccount));
        OnPropertyChanged(nameof(HasMicrosoftAccount));
        OnPropertyChanged(nameof(HasOfflineAccount));
        OnPropertyChanged(nameof(ShowSignIn));
        OnPropertyChanged(nameof(ShowMicrosoftNote));
        OnPropertyChanged(nameof(ShowOfflineNote));
        OnPropertyChanged(nameof(AccountName));
    }
}
