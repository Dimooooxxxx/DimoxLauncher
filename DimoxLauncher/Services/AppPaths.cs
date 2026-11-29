namespace DimoxLauncher.Services;

/// <summary>
/// Central, cross-platform location for every file DimoxLauncher owns.
/// Override with DIMOX_DATA_DIR for portable/test installations.
/// </summary>
public sealed class AppPaths
{
    public AppPaths()
    {
        var overridden = Environment.GetEnvironmentVariable("DIMOX_DATA_DIR");
        DataDirectory = string.IsNullOrWhiteSpace(overridden)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DimoxLauncher")
            : Path.GetFullPath(overridden);

        LogsDirectory = Path.Combine(DataDirectory, "logs");
        InstancesDirectory = Path.Combine(DataDirectory, "instances");
        SkinsDirectory = Path.Combine(DataDirectory, "skins");
        IconsDirectory = Path.Combine(DataDirectory, "icons");
        DownloadsDirectory = Path.Combine(DataDirectory, "downloads");
        DefaultSkinsDirectory = Path.Combine(DataDirectory, "skins", "defaults");
        CacheDirectory = Path.Combine(DataDirectory, "cache");
        DatabasePath = Path.Combine(DataDirectory, "dimox.db");
        SettingsPath = Path.Combine(DataDirectory, "settings.json");
        SecretsPath = Path.Combine(DataDirectory, "secrets.key");
        MsalCachePath = Path.Combine(DataDirectory, "msal.cache");
        DefaultMinecraftDirectory = Path.Combine(DataDirectory, "minecraft");
    }

    public string DataDirectory { get; }
    public string LogsDirectory { get; }
    public string InstancesDirectory { get; }
    public string SkinsDirectory { get; }
    public string IconsDirectory { get; }
    public string DownloadsDirectory { get; }
    public string DefaultSkinsDirectory { get; }
    public string CacheDirectory { get; }
    public string DatabasePath { get; }
    public string SettingsPath { get; }
    public string SecretsPath { get; }
    public string MsalCachePath { get; }
    public string DefaultMinecraftDirectory { get; }

    public void EnsureCreated()
    {
        foreach (var directory in new[]
                 {
                     DataDirectory, LogsDirectory, InstancesDirectory, SkinsDirectory,
                     IconsDirectory, DownloadsDirectory, DefaultSkinsDirectory, CacheDirectory,
                     DefaultMinecraftDirectory
                 })
        {
            Directory.CreateDirectory(directory);
        }
    }

    public string GetInstanceDirectory(string installationId)
        => Path.Combine(InstancesDirectory, installationId);

    public string GetInstanceLogsDirectory(string installationId)
        => Path.Combine(GetInstanceDirectory(installationId), "logs");

    public static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;
        var expanded = Environment.ExpandEnvironmentVariables(path.Trim());
        if (expanded == "~" || expanded.StartsWith("~/") || expanded.StartsWith("~\\"))
            expanded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), expanded[2..]);
        return Path.GetFullPath(expanded);
    }

    public static string OpenFolderCommand()
        => OperatingSystem.IsWindows() ? "explorer.exe"
            : OperatingSystem.IsMacOS() ? "open"
            : "xdg-open";
}
