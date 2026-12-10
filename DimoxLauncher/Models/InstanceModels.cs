using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using DimoxLauncher.Localization;

namespace DimoxLauncher.Models;

public sealed class WorldInfo
{
    public string FolderPath { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? IconPath { get; init; }
    public DateTime LastModifiedUtc { get; init; }
    public string VersionLabel { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public string FolderName => Path.GetFileName(FolderPath);
    public string LastModifiedLabel => Loc.F("Worlds.Modified", LastModifiedUtc.ToLocalTime().ToString("g", Loc.Culture));
    public string SizeLabel => Utilities.Format.Bytes(SizeBytes);
}

public sealed class ScreenshotInfo
{
    public string Path { get; init; } = string.Empty;
    public string FileName => System.IO.Path.GetFileName(Path);
    public DateTime CreatedUtc { get; init; }
    public long SizeBytes { get; init; }
    public string CreatedLabel => CreatedUtc.ToLocalTime().ToString("g", Loc.Culture);
    public string SizeLabel => Utilities.Format.Bytes(SizeBytes);
}

public sealed class ServerEntry
{
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? IconBase64 { get; set; }
    public bool IsExisting { get; set; }
    public Utilities.NbtCompound? Original { get; set; }

    public string Host
    {
        get
        {
            var address = Address.Trim();
            var colon = address.LastIndexOf(':');
            if (colon > 0 && address.Count(c => c == ':') == 1 &&
                int.TryParse(address[(colon + 1)..], out _))
                return address[..colon];
            return address;
        }
    }

    public int Port
    {
        get
        {
            var address = Address.Trim();
            var colon = address.LastIndexOf(':');
            if (colon > 0 && address.Count(c => c == ':') == 1 &&
                int.TryParse(address[(colon + 1)..], out var port))
                return Math.Clamp(port, 1, 65535);
            return 25565;
        }
    }

    public string AddressLabel => Port == 25565 ? Host : $"{Host}:{Port}";
}

/// <summary>Result of validating a server address entered by the user.</summary>
public sealed record ServerAddressValidation(bool IsValid, string NormalizedAddress, string? ErrorKey);

public enum ContentSource
{
    Local,
    Modrinth,
    CurseForge
}

public sealed class ContentIndexEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public ContentType Type { get; set; }
    public ContentSource Source { get; set; }
    /// <summary>File name relative to the content folder, without the .disabled suffix.</summary>
    public string FileName { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public string Title { get; set; } = string.Empty;
    public string? IconUrl { get; set; }
    public string? ProjectId { get; set; }
    public string? VersionId { get; set; }
    public string? VersionNumber { get; set; }
    public string? Author { get; set; }
    public string? Description { get; set; }
    public string? Loader { get; set; }
    public string? GameVersion { get; set; }
    public string? Sha1 { get; set; }
    public List<string> Dependencies { get; set; } = new();
}

public sealed class ContentIndexDocument
{
    public int FormatVersion { get; set; } = 1;
    public List<ContentIndexEntry> Items { get; set; } = new();
}

public sealed class ContentItemViewModel : ObservableObject
{
    public ContentItemViewModel(ContentIndexEntry entry) => Entry = entry;
    public ContentIndexEntry Entry { get; }
    public string Title => string.IsNullOrWhiteSpace(Entry.Title) ? Entry.FileName : Entry.Title;
    public string Subtitle => Entry.Source switch
    {
        ContentSource.Modrinth => $"{Entry.VersionNumber ?? string.Empty} · {Entry.Loader ?? string.Empty}".Trim(' ', '·'),
        ContentSource.CurseForge => $"CurseForge · {Entry.VersionNumber ?? string.Empty}".Trim(' ', '·'),
        _ => Loc.T("Content.Source.Local")
    };
    public string FileName => Entry.FileName;
    public bool Enabled => Entry.Enabled;
    public bool IsModrinth => Entry.Source == ContentSource.Modrinth;
    public bool IsCurseForge => Entry.Source == ContentSource.CurseForge;
    public bool IsLocal => Entry.Source == ContentSource.Local;
    public string SourceLabel => Entry.Source switch
    {
        ContentSource.Modrinth => "Modrinth",
        ContentSource.CurseForge => "CurseForge",
        _ => Loc.T("Content.Source.Local")
    };
    public string ToggleLabel => Enabled ? Loc.T("Content.Disable") : Loc.T("Content.Enable");
    public string? ProjectId => Entry.ProjectId;
    public string? VersionId => Entry.VersionId;
}

public sealed class ContentIssue
{
    public ContentIssueKind Kind { get; init; } = ContentIssueKind.Error;
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public string? ProjectId { get; init; }
    public bool IsError => Kind == ContentIssueKind.Error;
    public string Label => IsError ? Loc.T("Compatibility.Severity.Error") : Loc.T("Compatibility.Severity.Warning");
}

public enum ContentIssueKind
{
    Error,
    Warning
}

public sealed class CompatibilityReport
{
    public CompatibilityReport(IReadOnlyList<ContentIssue> issues) => Issues = issues;
    public IReadOnlyList<ContentIssue> Issues { get; }
    public bool HasErrors => Issues.Any(issue => issue.IsError);
    public bool HasIssues => Issues.Count > 0;
    public int ErrorCount => Issues.Count(issue => issue.IsError);
    public int WarningCount => Issues.Count(issue => !issue.IsError);

    public string Summary => !HasIssues
        ? Loc.T("Compatibility.Clean")
        : Loc.F("Compatibility.Summary", ErrorCount, WarningCount);

    public string Details => string.Join("\n\n", Issues.Select(issue =>
        $"[{issue.Label}] {issue.Title}\n{issue.Detail}"));
}

public sealed class ModrinthSearchHit
{
    [JsonPropertyName("project_id")] public string ProjectId { get; set; } = string.Empty;
    [JsonPropertyName("slug")] public string Slug { get; set; } = string.Empty;
    [JsonPropertyName("title")] public string Title { get; set; } = string.Empty;
    [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;
    [JsonPropertyName("icon_url")] public string? IconUrl { get; set; }
    [JsonPropertyName("author")] public string Author { get; set; } = string.Empty;
    [JsonPropertyName("downloads")] public long Downloads { get; set; }
    [JsonPropertyName("project_type")] public string ProjectType { get; set; } = string.Empty;
    [JsonPropertyName("versions")] public List<string> Versions { get; set; } = new();
    [JsonPropertyName("categories")] public List<string> Categories { get; set; } = new();
    [JsonPropertyName("client_side")] public string? ClientSide { get; set; }
    [JsonPropertyName("server_side")] public string? ServerSide { get; set; }
    [JsonIgnore] public ContentSource Source { get; set; } = ContentSource.Modrinth;
    [JsonIgnore] public ContentType ContentKind { get; set; } = ContentType.Mod;
    [JsonIgnore] public string? WebsiteUrl { get; set; }
    [JsonIgnore] public string SourceBadge => Source == ContentSource.CurseForge ? "CurseForge" : "Modrinth";
    [JsonIgnore] public string DownloadsLabel => Utilities.Format.CompactNumber(Downloads);
    [JsonIgnore] public string AuthorLabel => string.IsNullOrWhiteSpace(Author)
        ? Loc.T("Content.UnknownAuthor")
        : Loc.F("Content.ByAuthor", Author);
    [JsonIgnore] public string TypeLabel => Loc.T($"Content.Type.{ProjectType}");
}

public sealed class ModrinthProject
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("slug")] public string Slug { get; set; } = string.Empty;
    [JsonPropertyName("title")] public string Title { get; set; } = string.Empty;
    [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;
    [JsonPropertyName("icon_url")] public string? IconUrl { get; set; }
    [JsonPropertyName("project_type")] public string ProjectType { get; set; } = string.Empty;
    [JsonPropertyName("game_versions")] public List<string> GameVersions { get; set; } = new();
    [JsonPropertyName("loaders")] public List<string> Loaders { get; set; } = new();
}

public sealed class ModrinthVersion
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("project_id")] public string ProjectId { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("version_number")] public string VersionNumber { get; set; } = string.Empty;
    [JsonPropertyName("version_type")] public string VersionType { get; set; } = string.Empty;
    [JsonPropertyName("date_published")] public DateTime? PublishedUtc { get; set; }
    [JsonPropertyName("game_versions")] public List<string> GameVersions { get; set; } = new();
    [JsonPropertyName("loaders")] public List<string> Loaders { get; set; } = new();
    [JsonPropertyName("files")] public List<ModrinthFile> Files { get; set; } = new();
    [JsonPropertyName("dependencies")] public List<ModrinthDependency> Dependencies { get; set; } = new();

    [JsonIgnore] public ModrinthFile? PrimaryFile =>
        Files.FirstOrDefault(file => file.Primary) ?? Files.FirstOrDefault();

    [JsonIgnore] public string DisplayLabel =>
        string.IsNullOrWhiteSpace(VersionType) || VersionType.Equals("release", StringComparison.OrdinalIgnoreCase)
            ? VersionNumber
            : $"{VersionNumber} ({VersionType})";

    public override string ToString() => DisplayLabel;
}

public sealed class ModrinthFile
{
    [JsonPropertyName("url")] public string Url { get; set; } = string.Empty;
    [JsonPropertyName("filename")] public string FileName { get; set; } = string.Empty;
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("primary")] public bool Primary { get; set; }
    [JsonPropertyName("hashes")] public ModrinthHashes? Hashes { get; set; }
    [JsonIgnore] public string? Sha1 => Hashes?.Sha1;
}

public sealed class ModrinthHashes
{
    [JsonPropertyName("sha1")] public string? Sha1 { get; set; }
    [JsonPropertyName("sha512")] public string? Sha512 { get; set; }
}

public sealed class ModrinthDependency
{
    [JsonPropertyName("project_id")] public string? ProjectId { get; set; }
    [JsonPropertyName("version_id")] public string? VersionId { get; set; }
    [JsonPropertyName("dependency_type")] public string? DependencyType { get; set; }
    [JsonIgnore] public bool IsRequired => string.Equals(DependencyType, "required", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Metadata read from a local mod jar (fabric.mod.json, quilt.mod.json or mods.toml).</summary>
public sealed class LocalModMetadata
{
    public string ModId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Loader { get; set; } = string.Empty;
    public List<string> Dependencies { get; set; } = new();
    public Dictionary<string, List<string>> Breaks { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class CapesResponse
{
    public List<MinecraftCape> Capes { get; set; } = new();
}

public sealed class MinecraftCape
{
    public string Id { get; set; } = string.Empty;
    public string? Alias { get; set; }
    public string? Url { get; set; }
    public bool IsActive { get; set; }
    public string DisplayName => string.IsNullOrWhiteSpace(Alias) ? Id : Alias!;
}
