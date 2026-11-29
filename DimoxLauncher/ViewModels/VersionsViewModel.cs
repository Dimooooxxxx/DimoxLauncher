using DimoxLauncher.Services;

namespace DimoxLauncher.ViewModels;

public partial class VersionsViewModel : PageViewModelBase
{
    public VersionsViewModel(AppState appState, SettingsService settings, NotificationService notifications)
        : base("Nav.Versions", "Page.Versions.Subtitle")
    {
    }
}
