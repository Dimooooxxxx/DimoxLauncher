using DimoxLauncher.Models.Minecraft;
using DimoxLauncher.Utilities;

namespace DimoxLauncher.Models.Minecraft;

/// <summary>A fully resolved version, with parents flattened and OS rules applied.</summary>
public sealed class ResolvedMinecraftVersion
{
    public string Id { get; init; } = string.Empty;
    public string JarId { get; init; } = string.Empty;
    public string Type { get; init; } = "release";
    public string MainClass { get; init; } = string.Empty;
    public string AssetsIndexId { get; init; } = "legacy";
    public AssetIndexInfo? AssetIndex { get; init; }
    public DownloadArtifact? ClientDownload { get; init; }
    public JavaVersionRequirement? JavaVersion { get; init; }
    public VersionLogging? Logging { get; init; }
    public List<ResolvedLibrary> ClasspathLibraries { get; init; } = new();
    public List<ResolvedLibrary> NativeLibraries { get; init; } = new();
    public List<MinecraftArgument> GameArguments { get; init; } = new();
    public List<MinecraftArgument> JvmArguments { get; init; } = new();
    public string? LegacyArguments { get; init; }
    public bool UsesModernArguments { get; init; }
    public DateTime? ReleaseTime { get; init; }
    public int MinimumLauncherVersion { get; init; }
    public string? InheritsFrom { get; init; }
    public IReadOnlyList<string> Chain { get; init; } = Array.Empty<string>();

    public IEnumerable<ResolvedLibrary> AllLibraries => ClasspathLibraries.Concat(NativeLibraries);
    public bool IsLoader => !string.IsNullOrWhiteSpace(InheritsFrom);
}

public sealed class ResolvedLibrary
{
    public string Name { get; init; } = string.Empty;
    public MavenCoordinate Coordinate { get; init; } = null!;
    public string RelativePath { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public string? Sha1 { get; init; }
    public long? Size { get; init; }
    public bool IsNativeArchive { get; init; }
    public ExtractRules? Extract { get; init; }

    public string GetPath(string librariesDirectory) => Path.Combine(librariesDirectory, RelativePath.Replace('/', Path.DirectorySeparatorChar));
}
