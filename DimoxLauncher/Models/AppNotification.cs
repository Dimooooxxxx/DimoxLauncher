using CommunityToolkit.Mvvm.ComponentModel;

namespace DimoxLauncher.Models;

public partial class AppNotification : ObservableObject
{
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public DateTime CreatedUtc { get; } = DateTime.UtcNow;
    [ObservableProperty] private string _title;
    [ObservableProperty] private string _message;
    [ObservableProperty] private NotificationKind _kind;

    public AppNotification(string title, string message, NotificationKind kind = NotificationKind.Info)
    {
        _title = title;
        _message = message;
        _kind = kind;
    }
}
