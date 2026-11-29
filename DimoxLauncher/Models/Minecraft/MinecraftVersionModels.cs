using System.Text.Json;
using System.Text.Json.Serialization;
using DimoxLauncher.Localization;

namespace DimoxLauncher.Models.Minecraft;

/// <summary>Official Mojang version manifest (version_manifest_v2.json).</summary>
public sealed class VersionManifest
{
    public LatestVersions? Latest { get; set; }
    public List<MinecraftVersionSummary> Versions { get; set; } = new();
}

public sealed class LatestVersions
{
    public string? Release { get; set; }
    public string? Snapshot { get; set; }
}

public sealed class MinecraftVersionSummary
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = "release";
    public string Url { get; set; } = string.Empty;
    public string? Sha1 { get; set; }
    public DateTime? ReleaseTime { get; set; }
    public DateTime? Time { get; set; }
    public int ComplianceLevel { get; set; }

    public bool IsSnapshot => Type is "snapshot" or "old_beta" or "old_alpha";
    public string TypeLabel => Type switch
    {
        "release" => Loc.T("Editor.Type.Release"),
        "snapshot" => Loc.T("Editor.Type.Snapshot"),
        "old_beta" => Loc.T("Editor.Type.Beta"),
        "old_alpha" => Loc.T("Editor.Type.Alpha"),
        _ => Type
    };
}

/// <summary>A version JSON. Loader profiles extend a vanilla version through InheritsFrom.</summary>
public sealed class MinecraftVersion
{
    public string Id { get; set; } = string.Empty;
    public string? Type { get; set; }
    public string? Time { get; set; }
    public string? ReleaseTime { get; set; }
    public string? InheritsFrom { get; set; }
    public string? Jar { get; set; }
    public string? MainClass { get; set; }
    public string? Assets { get; set; }
    public AssetIndexInfo? AssetIndex { get; set; }
    public VersionDownloads? Downloads { get; set; }
    public List<MinecraftLibrary> Libraries { get; set; } = new();
    public JavaVersionRequirement? JavaVersion { get; set; }
    public VersionArguments? Arguments { get; set; }
    public string? MinecraftArguments { get; set; }
    public VersionLogging? Logging { get; set; }
    public int? ComplianceLevel { get; set; }
    public int? MinimumLauncherVersion { get; set; }
}

public sealed class VersionDownloads
{
    public DownloadArtifact? Client { get; set; }
    public DownloadArtifact? Server { get; set; }
    public DownloadArtifact? ClientMappings { get; set; }
    public DownloadArtifact? ServerMappings { get; set; }
    public DownloadArtifact? WindowsServer { get; set; }
}

public sealed class DownloadArtifact
{
    public string? Path { get; set; }
    public string? Sha1 { get; set; }
    public long Size { get; set; }
    public string Url { get; set; } = string.Empty;
    public string? Id { get; set; }
}

public sealed class AssetIndexInfo
{
    public string Id { get; set; } = string.Empty;
    public string? Sha1 { get; set; }
    public long Size { get; set; }
    public long TotalSize { get; set; }
    public string Url { get; set; } = string.Empty;
}

public sealed class AssetIndex
{
    public Dictionary<string, AssetObject> Objects { get; set; } = new(StringComparer.Ordinal);
    public bool Virtual { get; set; }
    public bool MapToResources { get; set; }
}

public sealed class AssetObject
{
    public string Hash { get; set; } = string.Empty;
    public long Size { get; set; }
}

public sealed class MinecraftLibrary
{
    public string Name { get; set; } = string.Empty;
    public LibraryDownloads? Downloads { get; set; }
    public List<MinecraftRule>? Rules { get; set; }
    public Dictionary<string, string>? Natives { get; set; }
    public ExtractRules? Extract { get; set; }

    /// <summary>Maven repository base used by Fabric/Quilt profile libraries.</summary>
    public string? Url { get; set; }
    public string? Sha1 { get; set; }
    public string? Sha256 { get; set; }
    public long? Size { get; set; }
}

public sealed class LibraryDownloads
{
    public DownloadArtifact? Artifact { get; set; }
    public Dictionary<string, DownloadArtifact>? Classifiers { get; set; }
    public Dictionary<string, DownloadArtifact>? Artifacts { get; set; }
}

public sealed class ExtractRules
{
    public List<string>? Exclude { get; set; }
}

public sealed class JavaVersionRequirement
{
    public string? Component { get; set; }
    public int MajorVersion { get; set; }
}

public sealed class VersionArguments
{
    public List<MinecraftArgument>? Game { get; set; }
    public List<MinecraftArgument>? Jvm { get; set; }
}

/// <summary>A launch argument that can be a plain string or a rule-conditioned object.</summary>
[JsonConverter(typeof(MinecraftArgumentConverter))]
public sealed class MinecraftArgument
{
    public List<MinecraftRule>? Rules { get; set; }
    public List<string> Values { get; set; } = new();
}

public sealed class MinecraftRule
{
    public string Action { get; set; } = "allow";
    public MinecraftRuleOs? Os { get; set; }
    public Dictionary<string, bool>? Features { get; set; }
}

public sealed class MinecraftRuleOs
{
    public string? Name { get; set; }
    public string? Version { get; set; }
    public string? Arch { get; set; }
}

public sealed class VersionLogging
{
    public LoggingClient? Client { get; set; }
}

public sealed class LoggingClient
{
    public string? Argument { get; set; }
    public DownloadArtifact? File { get; set; }
    public string? Type { get; set; }

    [JsonIgnore]
    public string FileId => File?.Id ?? System.IO.Path.GetFileNameWithoutExtension(new Uri(File?.Url ?? "log.xml").AbsolutePath);
}

public sealed class MinecraftArgumentConverter : JsonConverter<MinecraftArgument>
{
    public override MinecraftArgument Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return new MinecraftArgument { Values = { reader.GetString() ?? string.Empty } };
        }

        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        var argument = new MinecraftArgument();

        if (root.TryGetProperty("rules", out var rules) && rules.ValueKind == JsonValueKind.Array)
        {
            var parsed = JsonSerializer.Deserialize<List<MinecraftRule>>(rules.GetRawText(), options);
            argument.Rules = parsed;
        }

        if (root.TryGetProperty("value", out var value))
        {
            if (value.ValueKind == JsonValueKind.String)
                argument.Values.Add(value.GetString() ?? string.Empty);
            else if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                        argument.Values.Add(item.GetString() ?? string.Empty);
                }
            }
        }

        return argument;
    }

    public override void Write(Utf8JsonWriter writer, MinecraftArgument value, JsonSerializerOptions options)
    {
        if (value.Rules is null or { Count: 0 } && value.Values.Count == 1)
        {
            writer.WriteStringValue(value.Values[0]);
            return;
        }

        writer.WriteStartObject();
        if (value.Rules is { Count: > 0 })
        {
            writer.WritePropertyName("rules");
            JsonSerializer.Serialize(writer, value.Rules, options);
        }
        writer.WritePropertyName("value");
        if (value.Values.Count == 1)
            writer.WriteStringValue(value.Values[0]);
        else
            JsonSerializer.Serialize(writer, value.Values, options);
        writer.WriteEndObject();
    }
}

/// <summary>Features used while evaluating conditional arguments.</summary>
public sealed class MinecraftFeatures
{
    public bool IsDemoUser { get; set; }
    public bool HasCustomResolution { get; set; }
    public int ResolutionWidth { get; set; } = 1280;
    public int ResolutionHeight { get; set; } = 720;
    public bool HasQuickPlaysSupport { get; set; }
    public bool IsQuickPlaySingleplayer { get; set; }
    public bool IsQuickPlayMultiplayer { get; set; }
    public bool IsQuickPlayRealms { get; set; }
    public string? QuickPlayPath { get; set; }
    public string? QuickPlaySingleplayer { get; set; }
    public string? QuickPlayMultiplayer { get; set; }
    public string? QuickPlayRealms { get; set; }

    public bool IsEnabled(string feature) => feature switch
    {
        "is_demo_user" => IsDemoUser,
        "has_custom_resolution" => HasCustomResolution,
        "has_quick_plays_support" => HasQuickPlaysSupport,
        "is_quick_play_singleplayer" => IsQuickPlaySingleplayer,
        "is_quick_play_multiplayer" => IsQuickPlayMultiplayer,
        "is_quick_play_realms" => IsQuickPlayRealms,
        _ => false
    };
}

public static class MinecraftRuleEvaluator
{
    public static bool IsAllowed(IReadOnlyList<MinecraftRule>? rules, MinecraftFeatures features)
    {
        if (rules is null || rules.Count == 0)
            return true;

        var allowed = false;
        foreach (var rule in rules)
        {
            if (!Matches(rule, features))
                continue;
            allowed = string.Equals(rule.Action, "allow", StringComparison.OrdinalIgnoreCase);
        }
        return allowed;
    }

    public static bool Matches(MinecraftRule rule, MinecraftFeatures features)
    {
        if (rule.Os is not null && !MatchesOs(rule.Os))
            return false;
        if (rule.Features is not null)
        {
            foreach (var (name, expected) in rule.Features)
            {
                if (features.IsEnabled(name) != expected)
                    return false;
            }
        }
        return true;
    }

    public static bool MatchesOs(MinecraftRuleOs os)
    {
        if (!string.IsNullOrWhiteSpace(os.Name))
        {
            var current = OsName();
            if (!string.Equals(os.Name, current, StringComparison.OrdinalIgnoreCase))
            {
                // Mojang uses "osx" for macOS and "linux" for all unix-like systems.
                if (!(os.Name == "linux" && current is "freebsd"))
                    return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(os.Arch))
        {
            var arch = OsArch();
            if (!string.Equals(os.Arch, arch, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        if (!string.IsNullOrWhiteSpace(os.Version))
        {
            try
            {
                var version = Environment.OSVersion.Version.ToString();
                if (!System.Text.RegularExpressions.Regex.IsMatch(version, os.Version))
                    return false;
            }
            catch
            {
                // A bad regular expression in a version file must not crash the launcher.
            }
        }

        return true;
    }

    public static string OsName()
    {
        if (OperatingSystem.IsWindows()) return "windows";
        if (OperatingSystem.IsMacOS()) return "osx";
        if (OperatingSystem.IsLinux()) return "linux";
        if (OperatingSystem.IsFreeBSD()) return "linux";
        return "linux";
    }

    public static string OsArch() => System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture switch
    {
        System.Runtime.InteropServices.Architecture.X86 => "x86",
        System.Runtime.InteropServices.Architecture.X64 => "x86_64",
        System.Runtime.InteropServices.Architecture.Arm64 => "arm64",
        System.Runtime.InteropServices.Architecture.Arm => "arm32",
        _ => "x86_64"
    };

    public static string NativeArch() => OsArch() switch
    {
        "x86_64" => "64",
        "x86" => "32",
        "arm64" => "arm64",
        _ => "64"
    };
}
