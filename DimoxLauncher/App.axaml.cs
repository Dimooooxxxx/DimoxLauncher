using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using DimoxLauncher.Database;
using DimoxLauncher.Localization;
using DimoxLauncher.Services;
using DimoxLauncher.Services.Content;
using DimoxLauncher.Services.Minecraft;
using DimoxLauncher.ViewModels;
using DimoxLauncher.Views;
using Microsoft.Extensions.DependencyInjection;

namespace DimoxLauncher;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            AppPaths? paths = null;
            FileLogger? logger = null;
            try
            {
                var services = new ServiceCollection();
                paths = new AppPaths();
                paths.EnsureCreated();
                logger = new FileLogger(paths);

                services.AddSingleton(paths);
                services.AddSingleton<IAppLogger>(logger);
                services.AddSingleton(LauncherConfig.Load());
                services.AddSingleton<DatabaseService>();
                services.AddSingleton<InstallationRepository>();
                services.AddSingleton<AccountRepository>();
                services.AddSingleton<FriendRepository>();
                services.AddSingleton<FriendsService>();
                services.AddSingleton<TokenProtector>();
                services.AddSingleton<MicrosoftAuthService>();
                services.AddSingleton<SettingsService>();
                services.AddSingleton<AppState>();
                services.AddSingleton<NotificationService>();
                services.AddSingleton<ThemeService>();
                services.AddSingleton<HttpClientService>();
                services.AddSingleton<DownloadService>();
                services.AddSingleton<MinecraftVersionService>();
                services.AddSingleton<JavaService>();
                services.AddSingleton<MinecraftInstallService>();
                services.AddSingleton<ModLoaderService>();
                services.AddSingleton<LaunchService>();
                services.AddSingleton<IconService>();
                services.AddSingleton<SkinService>();
                services.AddSingleton<InstallationArchiveService>();
                services.AddSingleton<DialogService>();
                services.AddSingleton<WorldService>();
                services.AddSingleton<ScreenshotService>();
                services.AddSingleton<ServerListService>();
                services.AddSingleton<ContentIndexService>();
                services.AddSingleton<ModrinthClient>();
                services.AddSingleton<ContentManagerService>();
                services.AddSingleton<ModpackInstallService>();
                services.AddSingleton<ModCompatibilityService>();
                services.AddSingleton<ContentPolicyService>();
                services.AddSingleton<AppUpdateService>();

                services.AddSingleton<HomeViewModel>();
                services.AddSingleton<FriendsViewModel>();
                services.AddSingleton<InstallationsViewModel>();
                services.AddSingleton<VersionsViewModel>();
                services.AddSingleton<BrowseViewModel>();
                services.AddSingleton<ModsViewModel>();
                services.AddSingleton<AccountsViewModel>();
                services.AddSingleton<DownloadsViewModel>();
                services.AddSingleton<SettingsViewModel>();
                services.AddSingleton<MainWindowViewModel>();

                Services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

                var settings = Services.GetRequiredService<SettingsService>();
                settings.LoadAsync().GetAwaiter().GetResult();

                // Localisation must be ready before any view model is resolved: page titles,
                // navigation labels and the first notifications are localised in constructors.
                LocalizationService.Instance.Initialize(settings.Settings.Language);
                Services.GetRequiredService<ThemeService>().Apply(settings.Settings);

                var viewModel = Services.GetRequiredService<MainWindowViewModel>();
                var window = new MainWindow { DataContext = viewModel };
                desktop.MainWindow = window;
                window.Show();

                desktop.Exit += (_, _) =>
                {
                    try { logger.Dispose(); } catch { }
                    if (Services is IDisposable disposable)
                        disposable.Dispose();
                };
            }
            catch (Exception ex)
            {
                logger?.Error("Fatal error during startup.", ex, "Startup");
                var strings = LocalizationService.Instance;
                var logLine = logger is null ? string.Empty : "\n\n" + strings.Format("App.LogFile", logger.CurrentLogFile);
                var errorWindow = new Window
                {
                    Title = strings.Get("App.StartupErrorTitle"),
                    Width = 720,
                    Height = 460,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen,
                    Content = new TextBlock
                    {
                        Margin = new Thickness(28),
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                        Text = strings.Get("App.StartupErrorHeading") + "\n\n" + ex + logLine
                    }
                };
                desktop.MainWindow = errorWindow;
                errorWindow.Show();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
