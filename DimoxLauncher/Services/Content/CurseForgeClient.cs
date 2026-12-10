using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;

namespace DimoxLauncher.Services.Content;

/// <summary>
/// Client for the official CurseForge Core API v1 (Minecraft gameId = 432).
/// Normalizes search results and files into the launcher's shared content models
/// so Modrinth and CurseForge work seamlessly side-by-side in the tabbed browser.
/// </summary>
public sealed class CurseForgeClient
{
    private const string BaseUrl = "https://api.curseforge.com/v1";
    private const int MinecraftGameId = 432;
    private const int ClassMods = 6;
    private const int ClassResourcePacks = 12;
    private const int ClassShaders = 6552;

    private readonly HttpClientService _http;
    private readonly IAppLogger _logger;
    private readonly string _apiKey;

    public CurseForgeClient(HttpClientService http, LauncherConfig config, IAppLogger logger)
    {
        _http = http;
        _logger = logger;
        _apiKey = !string.IsNullOrWhiteSpace(config.CurseForge.ApiKey)
            ? config.CurseForge.ApiKey.Trim()
            : (Environment.GetEnvironmentVariable("CURSEFORGE_API_KEY") ?? string.Empty).Trim();
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_apiKey);

    public async Task<List<ModrinthSearchHit>> SearchAsync(ContentType type, string query,
        string? minecraftVersion, ModLoaderType loader, string sortIndex = "relevance", int limit = 20,
        CancellationToken cancellationToken = default)
    {
        var page = await SearchPageAsync(type, query, minecraftVersion, loader, sortIndex, 0, limit, cancellationToken)
            .ConfigureAwait(false);
        return page.Hits;
    }

    public async Task<ContentSearchPage> SearchPageAsync(ContentType type, string query,
        string? minecraftVersion, ModLoaderType loader, string sortIndex = "relevance",
        int offset = 0, int limit = 20, CancellationToken cancellationToken = default)
    {
        EnsureConfigured();

        var clampedLimit = Math.Clamp(limit, 1, 50);
        // CurseForge API requires index + pageSize <= 10000.
        var clampedOffset = Math.Clamp(offset, 0, 10000 - clampedLimit);
        var classId = ClassIdFor(type);
        var sortField = SortFieldFor(sortIndex);
        var parameters = new List<string>
        {
            $"gameId={MinecraftGameId}",
            $"classId={classId}",
            $"index={clampedOffset}",
            $"pageSize={clampedLimit}",
            $"sortField={sortField}",
            "sortOrder=desc"
        };

        if (!string.IsNullOrWhiteSpace(query))
            parameters.Add($"searchFilter={Uri.EscapeDataString(query.Trim())}");
        if (!string.IsNullOrWhiteSpace(minecraftVersion))
            parameters.Add($"gameVersion={Uri.EscapeDataString(minecraftVersion.Trim())}");
        if (type == ContentType.Mod && LoaderTypeId(loader) is { } loaderId)
            parameters.Add($"modLoaderType={loaderId}");

        var url = $"{BaseUrl}/mods/search?{string.Join("&", parameters)}";
        var json = await _http.GetStringAsync(url, TimeSpan.FromMinutes(3), cancellationToken,
            ("x-api-key", _apiKey), ("Accept", "application/json")).ConfigureAwait(false);
        var response = JsonSerializer.Deserialize<CfListResponse<CfMod>>(json, _http.JsonOptions);
        if (response?.Data is null)
            return new ContentSearchPage(new List<ModrinthSearchHit>(), 0);

        var projectType = type switch
        {
            ContentType.ResourcePack => "resourcepack",
            ContentType.ShaderPack => "shader",
            _ => "mod"
        };

        var hits = response.Data.Select(mod => new ModrinthSearchHit
        {
            ProjectId = $"cf:{mod.Id}",
            Slug = mod.Slug ?? mod.Id.ToString(CultureInfo.InvariantCulture),
            Title = mod.Name ?? string.Empty,
            Description = mod.Summary ?? string.Empty,
            IconUrl = mod.Logo?.ThumbnailUrl ?? mod.Logo?.Url,
            Author = mod.Authors?.FirstOrDefault()?.Name ?? string.Empty,
            Downloads = mod.DownloadCount,
            ProjectType = projectType,
            Source = ContentSource.CurseForge,
            ContentKind = type,
            WebsiteUrl = mod.Links?.WebsiteUrl
        }).ToList();

        var total = Math.Min(response.Pagination?.TotalCount ?? hits.Count, 10000);
        return new ContentSearchPage(hits, Math.Max(total, hits.Count));
    }

    public async Task<ModrinthProject> GetProjectAsync(string projectId, CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        var modId = ParseNumericId(projectId);
        var url = $"{BaseUrl}/mods/{modId}";
        var json = await _http.GetStringAsync(url, TimeSpan.FromMinutes(20), cancellationToken,
            ("x-api-key", _apiKey), ("Accept", "application/json")).ConfigureAwait(false);
        var response = JsonSerializer.Deserialize<CfItemResponse<CfMod>>(json, _http.JsonOptions);
        var mod = response?.Data ?? throw new InvalidOperationException(Loc.T("Content.Error.NoCompatibleVersion"));

        return new ModrinthProject
        {
            Id = $"cf:{mod.Id}",
            Slug = mod.Slug ?? mod.Id.ToString(CultureInfo.InvariantCulture),
            Title = mod.Name ?? string.Empty,
            Description = mod.Summary ?? string.Empty,
            IconUrl = mod.Logo?.ThumbnailUrl ?? mod.Logo?.Url,
            ProjectType = mod.ClassId switch
            {
                ClassResourcePacks => "resourcepack",
                ClassShaders => "shader",
                _ => "mod"
            }
        };
    }

    public async Task<List<ModrinthVersion>> GetVersionsAsync(string projectId, ContentType type,
        string? minecraftVersion, ModLoaderType loader, CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        var modId = ParseNumericId(projectId);

        var files = await FetchFilesAsync(modId, minecraftVersion,
            type == ContentType.Mod ? LoaderTypeId(loader) : null, cancellationToken).ConfigureAwait(false);

        if (files.Count == 0 && !string.IsNullOrWhiteSpace(minecraftVersion))
        {
            files = await FetchFilesAsync(modId, null,
                type == ContentType.Mod ? LoaderTypeId(loader) : null, cancellationToken).ConfigureAwait(false);
        }

        if (files.Count == 0)
            files = await FetchFilesAsync(modId, null, null, cancellationToken).ConfigureAwait(false);

        return files
            .OrderBy(f => f.ReleaseType) // 1=release, 2=beta, 3=alpha
            .ThenByDescending(f => f.FileDate ?? DateTime.MinValue)
            .Select(file => ToVersion(modId, file))
            .ToList();
    }

    public async Task<byte[]> DownloadAsync(ModrinthFile file, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(file.Url))
            throw new InvalidOperationException(Loc.T("CurseForge.Error.ThirdPartyDisabled"));

        try
        {
            return await _http.GetBytesAsync(file.Url, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            _logger.Warning($"CurseForge file download failed for {file.FileName}: {ex.Message}", "Content");
            throw new InvalidOperationException(Loc.T("CurseForge.Error.DownloadBlocked"), ex);
        }
    }

    private async Task<List<CfFile>> FetchFilesAsync(int modId, string? minecraftVersion, int? loaderId,
        CancellationToken cancellationToken)
    {
        var query = new List<string> { "pageSize=30" };
        if (!string.IsNullOrWhiteSpace(minecraftVersion))
            query.Add($"gameVersion={Uri.EscapeDataString(minecraftVersion.Trim())}");
        if (loaderId is { } id)
            query.Add($"modLoaderType={id}");

        var url = $"{BaseUrl}/mods/{modId}/files?{string.Join("&", query)}";
        var json = await _http.GetStringAsync(url, TimeSpan.FromMinutes(5), cancellationToken,
            ("x-api-key", _apiKey), ("Accept", "application/json")).ConfigureAwait(false);
        var response = JsonSerializer.Deserialize<CfListResponse<CfFile>>(json, _http.JsonOptions);
        return response?.Data ?? new List<CfFile>();
    }

    private static ModrinthVersion ToVersion(int modId, CfFile file)
    {
        var releaseType = file.ReleaseType switch
        {
            1 => "release",
            2 => "beta",
            _ => "alpha"
        };

        var downloadUrl = !string.IsNullOrWhiteSpace(file.DownloadUrl)
            ? file.DownloadUrl!
            : BuildCdnFallbackUrl(file.Id, file.FileName);

        var sha1 = file.Hashes?.FirstOrDefault(h => h.Algo == 1)?.Value;
        var deps = (file.Dependencies ?? new List<CfDependency>())
            .Where(d => d.RelationType == 3 && d.ModId > 0) // 3 = RequiredDependency
            .Select(d => new ModrinthDependency
            {
                ProjectId = $"cf:{d.ModId}",
                DependencyType = "required"
            })
            .ToList();

        return new ModrinthVersion
        {
            Id = $"cf:{file.Id}",
            ProjectId = $"cf:{modId}",
            Name = file.DisplayName ?? file.FileName ?? file.Id.ToString(CultureInfo.InvariantCulture),
            VersionNumber = !string.IsNullOrWhiteSpace(file.DisplayName) ? file.DisplayName! : (file.FileName ?? string.Empty),
            VersionType = releaseType,
            PublishedUtc = file.FileDate,
            GameVersions = file.GameVersions ?? new List<string>(),
            Files = new List<ModrinthFile>
            {
                new()
                {
                    Url = downloadUrl,
                    FileName = file.FileName ?? $"{file.Id}.jar",
                    Size = file.FileLength,
                    Primary = true,
                    Hashes = string.IsNullOrWhiteSpace(sha1) ? null : new ModrinthHashes { Sha1 = sha1 }
                }
            },
            Dependencies = deps
        };
    }

    private static string BuildCdnFallbackUrl(int fileId, string? fileName)
    {
        if (fileId <= 0 || string.IsNullOrWhiteSpace(fileName))
            return string.Empty;
        var part1 = fileId / 1000;
        var part2 = fileId % 1000;
        return $"https://edge.forgecdn.net/files/{part1}/{part2}/{Uri.EscapeDataString(fileName)}";
    }

    private void EnsureConfigured()
    {
        if (!IsConfigured)
            throw new InvalidOperationException(Loc.T("CurseForge.Error.NotConfigured"));
    }

    private static int ParseNumericId(string projectId)
    {
        var clean = projectId.Trim();
        if (clean.StartsWith("cf:", StringComparison.OrdinalIgnoreCase))
            clean = clean[3..];
        if (!int.TryParse(clean, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id <= 0)
            throw new InvalidOperationException($"Invalid CurseForge project id '{projectId}'.");
        return id;
    }

    private static int ClassIdFor(ContentType type) => type switch
    {
        ContentType.ResourcePack => ClassResourcePacks,
        ContentType.ShaderPack => ClassShaders,
        _ => ClassMods
    };

    private static int? LoaderTypeId(ModLoaderType loader) => loader switch
    {
        ModLoaderType.Forge => 1,
        ModLoaderType.Fabric => 4,
        ModLoaderType.Quilt => 5,
        ModLoaderType.NeoForge => 6,
        _ => null
    };

    private static int SortFieldFor(string sortIndex) => sortIndex switch
    {
        "downloads" => 6, // TotalDownloads
        "newest" => 11,   // ReleasedDate
        "updated" => 3,   // LastUpdated
        _ => 2            // Popularity
    };

    private sealed class CfListResponse<T>
    {
        [JsonPropertyName("data")] public List<T>? Data { get; set; }
        [JsonPropertyName("pagination")] public CfPagination? Pagination { get; set; }
    }

    private sealed class CfPagination
    {
        [JsonPropertyName("index")] public int Index { get; set; }
        [JsonPropertyName("pageSize")] public int PageSize { get; set; }
        [JsonPropertyName("resultCount")] public int ResultCount { get; set; }
        [JsonPropertyName("totalCount")] public int TotalCount { get; set; }
    }

    private sealed class CfItemResponse<T>
    {
        [JsonPropertyName("data")] public T? Data { get; set; }
    }

    private sealed class CfMod
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("classId")] public int ClassId { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("slug")] public string? Slug { get; set; }
        [JsonPropertyName("summary")] public string? Summary { get; set; }
        [JsonPropertyName("downloadCount")] public long DownloadCount { get; set; }
        [JsonPropertyName("logo")] public CfLogo? Logo { get; set; }
        [JsonPropertyName("authors")] public List<CfAuthor>? Authors { get; set; }
        [JsonPropertyName("links")] public CfLinks? Links { get; set; }
    }

    private sealed class CfLogo
    {
        [JsonPropertyName("thumbnailUrl")] public string? ThumbnailUrl { get; set; }
        [JsonPropertyName("url")] public string? Url { get; set; }
    }

    private sealed class CfAuthor
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
    }

    private sealed class CfLinks
    {
        [JsonPropertyName("websiteUrl")] public string? WebsiteUrl { get; set; }
    }

    private sealed class CfFile
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("displayName")] public string? DisplayName { get; set; }
        [JsonPropertyName("fileName")] public string? FileName { get; set; }
        [JsonPropertyName("releaseType")] public int ReleaseType { get; set; }
        [JsonPropertyName("fileDate")] public DateTime? FileDate { get; set; }
        [JsonPropertyName("fileLength")] public long FileLength { get; set; }
        [JsonPropertyName("downloadUrl")] public string? DownloadUrl { get; set; }
        [JsonPropertyName("gameVersions")] public List<string>? GameVersions { get; set; }
        [JsonPropertyName("hashes")] public List<CfHash>? Hashes { get; set; }
        [JsonPropertyName("dependencies")] public List<CfDependency>? Dependencies { get; set; }
    }

    private sealed class CfHash
    {
        [JsonPropertyName("value")] public string? Value { get; set; }
        [JsonPropertyName("algo")] public int Algo { get; set; }
    }

    private sealed class CfDependency
    {
        [JsonPropertyName("modId")] public int ModId { get; set; }
        [JsonPropertyName("relationType")] public int RelationType { get; set; }
    }
}
