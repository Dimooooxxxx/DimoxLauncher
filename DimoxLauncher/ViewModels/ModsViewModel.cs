using DimoxLauncher.Services;

namespace DimoxLauncher.ViewModels;

public partial class ModsViewModel : PageViewModelBase
{
    public ModsViewModel(AppState appState, SettingsService settings, NotificationService notifications)
        : base("Nav.Content", "Page.Content.Subtitle")
    {
    }
}
