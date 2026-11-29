using DimoxLauncher.Services;

namespace DimoxLauncher.ViewModels;

public partial class BrowseViewModel : PageViewModelBase
{
    public BrowseViewModel(AppState appState, SettingsService settings, NotificationService notifications)
        : base("Nav.Browse", "Page.Browse.Subtitle")
    {
    }
}
