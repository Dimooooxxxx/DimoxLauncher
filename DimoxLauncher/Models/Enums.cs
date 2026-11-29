using DimoxLauncher.Localization;

namespace DimoxLauncher.Models;

public enum ModLoaderType
{
    Vanilla = 0,
    Fabric = 1,
    Quilt = 2,
    Forge = 3,
    NeoForge = 4
}

public enum ContentType
{
    Mod,
    ResourcePack,
    ShaderPack
}

public enum DownloadCategory
{
    Minecraft,
    ModLoader,
    Mod,
    Dependency,
    Java,
    Launcher,
    Other
}

public enum DownloadStatus
{
    Queued,
    Running,
    Paused,
    Completed,
    Failed,
    Canceled
}

public enum NotificationKind
{
    Info,
    Success,
    Warning,
    Error
}

public enum SkinModel
{
    Classic,
    Slim
}

public enum LogSeverity
{
    Debug,
    Info,
    Warning,
    Error
}

public static class ModLoaderExtensions
{
    public static string DisplayName(this ModLoaderType loader) => loader switch
    {
        ModLoaderType.Vanilla => Loc.T("Common.Vanilla"),
        ModLoaderType.Fabric => "Fabric",
        ModLoaderType.Quilt => "Quilt",
        ModLoaderType.Forge => "Forge",
        ModLoaderType.NeoForge => "NeoForge",
        _ => loader.ToString()
    };

    public static string ModrinthName(this ModLoaderType loader) => loader switch
    {
        ModLoaderType.Vanilla => "vanilla",
        ModLoaderType.Fabric => "fabric",
        ModLoaderType.Quilt => "quilt",
        ModLoaderType.Forge => "forge",
        ModLoaderType.NeoForge => "neoforge",
        _ => "vanilla"
    };

    public static bool IsModded(this ModLoaderType loader) => loader != ModLoaderType.Vanilla;
}
