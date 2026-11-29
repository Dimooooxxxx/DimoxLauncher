using DimoxLauncher.Services;

namespace DimoxLauncher.ViewModels;

public partial class DownloadsViewModel : PageViewModelBase
{
    public DownloadsViewModel(AppState appState, SettingsService settings, NotificationService notifications)
        : base("Nav.Downloads", "Page.Downloads.Subtitle")
    {
    }
}
