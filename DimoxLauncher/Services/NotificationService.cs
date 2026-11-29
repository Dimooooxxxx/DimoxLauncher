using System.Collections.ObjectModel;
using Avalonia.Threading;
using DimoxLauncher.Models;

namespace DimoxLauncher.Services;

public sealed class NotificationService
{
    private readonly IAppLogger _logger;
    private readonly DispatcherTimer _timer;

    public NotificationService(IAppLogger logger)
    {
        _logger = logger;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => RemoveExpired();
        _timer.Start();
    }

    public ObservableCollection<AppNotification> Notifications { get; } = new();

    public void Show(string title, string message, NotificationKind kind = NotificationKind.Info)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Show(title, message, kind));
            return;
        }

        Notifications.Insert(0, new AppNotification(title, message, kind));
        while (Notifications.Count > 4)
            Notifications.RemoveAt(Notifications.Count - 1);
        _logger.Debug($"Notification [{kind}] {title}: {message}", "Notifications");
    }

    public void Success(string title, string message) => Show(title, message, NotificationKind.Success);
    public void Info(string title, string message) => Show(title, message, NotificationKind.Info);
    public void Warning(string title, string message) => Show(title, message, NotificationKind.Warning);
    public void Error(string title, string message) => Show(title, message, NotificationKind.Error);

    public void Error(string title, string message, Exception exception)
    {
        _logger.Error($"{title}: {message}", exception, "Notifications");
        Show(title, message, NotificationKind.Error);
    }

    public void Dismiss(AppNotification notification)
    {
        if (Dispatcher.UIThread.CheckAccess())
            Notifications.Remove(notification);
        else
            Dispatcher.UIThread.Post(() => Notifications.Remove(notification));
    }

    private void RemoveExpired()
    {
        var cutoff = DateTime.UtcNow.AddSeconds(-7);
        for (var i = Notifications.Count - 1; i >= 0; i--)
        {
            if (Notifications[i].CreatedUtc < cutoff)
                Notifications.RemoveAt(i);
        }
    }
}
