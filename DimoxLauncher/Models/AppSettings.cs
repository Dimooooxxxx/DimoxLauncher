using System.Text.Json.Serialization;

namespace DimoxLauncher.Models;

public sealed class AppSettings
{
    public string Theme { get; set; } = "Dark";
    public string Accent { get; set; } = "Lime";
    /// <summary>Empty means "follow the operating system"; otherwise a supported culture code.</summary>
    public string Language { get; set; } = string.Empty;

    public string MinecraftDirectory { get; set; } = string.Empty;
    public string DownloadDirectory { get; set; } = string.Empty;
    public string DefaultJavaPath { get; set; } = string.Empty;
    public int DefaultMinRamMb { get; set; } = 1024;
    public int DefaultMaxRamMb { get; set; } = 4096;
    public string DefaultJvmArguments { get; set; } = string.Empty;
    public string DefaultGameArguments { get; set; } = string.Empty;
    public int DownloadConcurrency { get; set; } = 4;

    public bool CloseLauncherOnLaunch { get; set; }
    public bool MinimizeLauncherOnLaunch { get; set; } = true;
    public bool AutoCheckUpdates { get; set; } = true;
    public string UpdateFeedUrl { get; set; } = string.Empty;
    public bool ShowSnapshots { get; set; }
    public bool KeepLauncherOpenOnCrash { get; set; } = true;

    public string MicrosoftClientId { get; set; } = string.Empty;
    public string MicrosoftTenant { get; set; } = "consumers";

    public string? SelectedInstallationId { get; set; }
    public string PreferredModSource { get; set; } = "Modrinth";
    public string? PreviewSkinPath { get; set; }
    public SkinModel PreviewSkinModel { get; set; } = SkinModel.Classic;

    public int LaunchWidth { get; set; } = 1280;
    public int LaunchHeight { get; set; } = 720;
    public bool LaunchFullscreen { get; set; }

    public double WindowWidth { get; set; } = 1440;
    public double WindowHeight { get; set; } = 900;
    public bool WindowMaximized { get; set; }

    [JsonIgnore]
    public bool HasMicrosoftClientId => !string.IsNullOrWhiteSpace(MicrosoftClientId);
}
