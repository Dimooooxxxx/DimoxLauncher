using System.Text.Json.Serialization;

namespace DimoxLauncher.Models;

/// <summary>Compact JSON wire format packed inside a DIMOX-... Porthole co-op invite code.</summary>
public sealed class CoopInvitePayload
{
    [JsonPropertyName("v")] public int Version { get; set; } = 1;
    [JsonPropertyName("h")] public string Host { get; set; } = string.Empty;
    [JsonPropertyName("a")] public string Address { get; set; } = string.Empty;
    [JsonPropertyName("n")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("mc")] public string MinecraftVersion { get; set; } = string.Empty;
    [JsonPropertyName("l")] public string Loader { get; set; } = nameof(ModLoaderType.Vanilla);
    [JsonPropertyName("lv")] public string? LoaderVersion { get; set; }
    [JsonPropertyName("m")] public List<string[]>? Mods { get; set; }
    [JsonPropertyName("r")] public List<string[]>? ResourcePacks { get; set; }
    [JsonPropertyName("s")] public List<string[]>? ShaderPacks { get; set; }
}

public sealed record CoopModRef(string ProjectId, string VersionId, ContentType Type);

public sealed class CoopInviteInfo
{
    public string HostName { get; init; } = string.Empty;
    public string Address { get; init; } = string.Empty;
    public string BuildName { get; init; } = string.Empty;
    public string MinecraftVersion { get; init; } = string.Empty;
    public ModLoaderType Loader { get; init; } = ModLoaderType.Vanilla;
    public string? LoaderVersion { get; init; }
    public List<CoopModRef> ContentItems { get; init; } = new();
    public bool IsRawAddress { get; init; }

    public int ModCount => ContentItems.Count(c => c.Type == ContentType.Mod);
    public int PackCount => ContentItems.Count(c => c.Type != ContentType.Mod);
    public int TotalContentCount => ContentItems.Count;
    public bool HasBuildMetadata => !IsRawAddress && !string.IsNullOrWhiteSpace(MinecraftVersion);

    public string VersionSummary
    {
        get
        {
            if (!HasBuildMetadata)
                return string.Empty;
            var loaderText = Loader == ModLoaderType.Vanilla
                ? Loader.DisplayName()
                : string.IsNullOrWhiteSpace(LoaderVersion)
                    ? Loader.DisplayName()
                    : $"{Loader.DisplayName()} {LoaderVersion}";
            return $"{MinecraftVersion} · {loaderText}";
        }
    }
}

public sealed record CoopSyncResult(
    Installation Installation,
    bool CreatedNewBuild,
    int InstalledCount,
    int SkippedCount,
    IReadOnlyList<string> Warnings);
