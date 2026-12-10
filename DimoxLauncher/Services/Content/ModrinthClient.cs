using System.Text.Json;
using System.Text.Json.Serialization;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;

namespace DimoxLauncher.Services.Content;

public sealed record ContentSearchPage(List<ModrinthSearchHit> Hits, int TotalHits);

/// <summary>Official Modrinth v2 API client used by the content managers.</summary>
public sealed class ModrinthClient
{
    private const string BaseUrl = "https://api.modrinth.com/v2";
    private readonly HttpClientService _http;
    private readonly IAppLogger _logger;

    public ModrinthClient(HttpClientService http, IAppLogger logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task<List<ModrinthSearchHit>> SearchAsync(ContentType type, string query, string? minecraftVersion,
        ModLoaderType loader, string sortIndex = "relevance", int offset = 0, int limit = 20,
        CancellationToken cancellationToken = default)
    {
        var page = await SearchPageAsync(type, query, minecraftVersion, loader, sortIndex, offset, limit, cancellationToken)
            .ConfigureAwait(false);
        return page.Hits;
    }

    public async Task<ContentSearchPage> SearchPageAsync(ContentType type, string query, string? minecraftVersion,
        ModLoaderType loader, string sortIndex = "relevance", int offset = 0, int limit = 20,
        CancellationToken cancellationToken = default)
    {
        var facets = new List<List<string>>
        {
            new() { $"project_type:{ProjectType(type)}" }
        };
        if (!string.IsNullOrWhiteSpace(minecraftVersion))
            facets.Add(new List<string> { $"versions:{minecraftVersion}" });
        if (type == ContentType.Mod && loader != ModLoaderType.Vanilla)
        {
            var loaderNames = LoaderNames(loader);
            facets.Add(loaderNames.Select(name => $"categories:{name}").ToList());
        }

        var index = sortIndex is "downloads" or "follows" or "newest" or "updated"
            ? sortIndex
            : "relevance";
        var url = $"{BaseUrl}/search?query={Uri.EscapeDataString(query ?? string.Empty)}" +
                  $"&limit={Math.Clamp(limit, 1, 50)}&offset={Math.Max(0, offset)}" +
                  $"&index={index}&facets={Uri.EscapeDataString(JsonSerializer.Serialize(facets))}";
        var response = await _http.GetJsonAsync<SearchResponse>(url, TimeSpan.FromMinutes(5), cancellationToken)
            .ConfigureAwait(false);
        var hits = response.Hits ?? new List<ModrinthSearchHit>();
        return new ContentSearchPage(hits, Math.Max(response.TotalHits, hits.Count));
    }

    public async Task<List<ModrinthSearchHit>> SearchModpacksAsync(string query, string? minecraftVersion,
        ModLoaderType? loader, string sortIndex = "relevance", int offset = 0, int limit = 20,
        CancellationToken cancellationToken = default)
    {
        var facets = new List<List<string>>
        {
            new() { "project_type:modpack" }
        };
        if (!string.IsNullOrWhiteSpace(minecraftVersion))
            facets.Add(new List<string> { $"versions:{minecraftVersion}" });
        if (loader is { } selected && selected != ModLoaderType.Vanilla)
        {
            var loaderNames = LoaderNames(selected);
            if (loaderNames.Count > 0)
                facets.Add(loaderNames.Select(name => $"categories:{name}").ToList());
        }

        var index = sortIndex is "downloads" or "follows" or "newest" or "updated"
            ? sortIndex
            : "relevance";
        var url = $"{BaseUrl}/search?query={Uri.EscapeDataString(query ?? string.Empty)}" +
                  $"&limit={Math.Clamp(limit, 1, 50)}&offset={Math.Max(0, offset)}" +
                  $"&index={index}&facets={Uri.EscapeDataString(JsonSerializer.Serialize(facets))}";
        var response = await _http.GetJsonAsync<SearchResponse>(url, TimeSpan.FromMinutes(5), cancellationToken)
            .ConfigureAwait(false);
        return response.Hits ?? new List<ModrinthSearchHit>();
    }

    public async Task<List<ModrinthVersion>> GetModpackVersionsAsync(string projectId, string? minecraftVersion,
        ModLoaderType? loader, CancellationToken cancellationToken = default)
    {
        var filters = new List<string>();
        if (!string.IsNullOrWhiteSpace(minecraftVersion))
            filters.Add($"game_versions={Uri.EscapeDataString(JsonSerializer.Serialize(new[] { minecraftVersion }))}");
        if (loader is { } selected && selected != ModLoaderType.Vanilla)
        {
            var loaders = LoaderNames(selected);
            if (loaders.Count > 0)
                filters.Add($"loaders={Uri.EscapeDataString(JsonSerializer.Serialize(loaders))}");
        }

        var url = $"{BaseUrl}/project/{Uri.EscapeDataString(projectId)}/version";
        if (filters.Count > 0) url += "?" + string.Join("&", filters);
        var versions = await _http.GetJsonAsync<List<ModrinthVersion>>(url, TimeSpan.FromMinutes(5), cancellationToken)
            .ConfigureAwait(false) ?? new List<ModrinthVersion>();

        if (versions.Count == 0 && filters.Count > 0)
        {
            url = $"{BaseUrl}/project/{Uri.EscapeDataString(projectId)}/version";
            versions = await _http.GetJsonAsync<List<ModrinthVersion>>(url, TimeSpan.FromMinutes(5), cancellationToken)
                .ConfigureAwait(false) ?? new List<ModrinthVersion>();
        }

        return versions
            .OrderBy(version => VersionTypeRank(version.VersionType))
            .ThenByDescending(version => version.PublishedUtc ?? DateTime.MinValue)
            .ToList();
    }

    public async Task<ModrinthProject> GetProjectAsync(string projectId, CancellationToken cancellationToken = default)
    {
        var url = $"{BaseUrl}/project/{Uri.EscapeDataString(projectId)}";
        return await _http.GetJsonAsync<ModrinthProject>(url, TimeSpan.FromMinutes(30), cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<List<ModrinthVersion>> GetVersionsAsync(string projectId, ContentType type,
        string? minecraftVersion, ModLoaderType loader, CancellationToken cancellationToken = default)
    {
        var filters = new List<string>();
        if (!string.IsNullOrWhiteSpace(minecraftVersion))
            filters.Add($"game_versions={Uri.EscapeDataString(JsonSerializer.Serialize(new[] { minecraftVersion }))}");
        if (type == ContentType.Mod && loader != ModLoaderType.Vanilla)
        {
            var loaders = LoaderNames(loader);
            filters.Add($"loaders={Uri.EscapeDataString(JsonSerializer.Serialize(loaders))}");
        }

        var url = $"{BaseUrl}/project/{Uri.EscapeDataString(projectId)}/version";
        if (filters.Count > 0) url += "?" + string.Join("&", filters);
        var versions = await _http.GetJsonAsync<List<ModrinthVersion>>(url, TimeSpan.FromMinutes(5), cancellationToken)
            .ConfigureAwait(false) ?? new List<ModrinthVersion>();

        if (versions.Count == 0 && filters.Count > 0)
        {
            url = $"{BaseUrl}/project/{Uri.EscapeDataString(projectId)}/version";
            versions = await _http.GetJsonAsync<List<ModrinthVersion>>(url, TimeSpan.FromMinutes(5), cancellationToken)
                .ConfigureAwait(false) ?? new List<ModrinthVersion>();
        }

        return versions
            .OrderBy(version => VersionTypeRank(version.VersionType))
            .ThenByDescending(version => version.PublishedUtc ?? DateTime.MinValue)
            .ToList();
    }

    public async Task<List<ModrinthVersion>> GetVersionsByIdsAsync(IReadOnlyList<string> versionIds,
        CancellationToken cancellationToken = default)
    {
        var ids = versionIds.Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (ids.Count == 0) return new List<ModrinthVersion>();

        var result = new List<ModrinthVersion>(ids.Count);
        foreach (var chunk in ids.Chunk(50))
        {
            var url = $"{BaseUrl}/versions?ids={Uri.EscapeDataString(JsonSerializer.Serialize(chunk))}";
            var batch = await _http.GetJsonAsync<List<ModrinthVersion>>(url, TimeSpan.FromMinutes(10), cancellationToken)
                .ConfigureAwait(false);
            if (batch is not null)
                result.AddRange(batch);
        }

        return result;
    }

    private static int VersionTypeRank(string? versionType) => versionType?.Trim().ToLowerInvariant() switch
    {
        "release" or "" or null => 0,
        "beta" => 1,
        "alpha" => 2,
        _ => 3
    };

    public async Task<byte[]> DownloadAsync(ModrinthFile file, CancellationToken cancellationToken = default)
    {
        if (file.Size > 512L * 1024 * 1024)
            throw new InvalidOperationException(Loc.T("Content.Error.TooLarge"));
        var bytes = await _http.GetBytesAsync(file.Url, cancellationToken).ConfigureAwait(false);
        if (bytes.Length == 0)
            throw new InvalidDataException(Loc.T("Content.Error.EmptyDownload"));
        if (!string.IsNullOrWhiteSpace(file.Sha1))
        {
            var actual = Utilities.Format.Sha1(System.Security.Cryptography.SHA1.HashData(bytes));
            if (!actual.Equals(file.Sha1, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Loc.F("Download.Checksum", file.FileName, file.Sha1, actual));
        }
        _logger.Info($"Downloaded Modrinth file {file.FileName} ({bytes.Length:N0} bytes).", "Modrinth");
        return bytes;
    }

    public static string ProjectType(ContentType type) => type switch
    {        ContentType.Mod => "mod",
        ContentType.ResourcePack => "resourcepack",
        ContentType.ShaderPack => "shader",
        _ => "mod"
    };

    public static List<string> LoaderNames(ModLoaderType loader) => loader switch
    {
        ModLoaderType.Fabric => new List<string> { "fabric" },
        ModLoaderType.Quilt => new List<string> { "quilt", "fabric" },
        ModLoaderType.Forge => new List<string> { "forge" },
        ModLoaderType.NeoForge => new List<string> { "neoforge" },
        _ => new List<string>()
    };

    public static bool IsLoaderCompatible(string? versionLoader, ModLoaderType installationLoader)
    {
        if (string.IsNullOrWhiteSpace(versionLoader)) return true;
        var loader = versionLoader.Trim().ToLowerInvariant();
        return installationLoader switch
        {
            ModLoaderType.Fabric => loader == "fabric",
            ModLoaderType.Quilt => loader is "quilt" or "fabric",
            ModLoaderType.Forge => loader == "forge",
            ModLoaderType.NeoForge => loader == "neoforge",
            _ => false
        };
    }

    private sealed class SearchResponse
    {
        [JsonPropertyName("hits")] public List<ModrinthSearchHit>? Hits { get; set; }
        [JsonPropertyName("total_hits")] public int TotalHits { get; set; }
    }
}
