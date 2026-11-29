using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;

namespace DimoxLauncher.Services.Minecraft;

public sealed record LoaderVersionOption(string Version, bool IsRecommended, bool IsStable)
{
    public string Display => IsRecommended ? $"{Version}  ·  {Loc.T("Loader.Recommended")}" : Version;
    public override string ToString() => Display;
}

/// <summary>
/// Queries Fabric, Quilt, Forge and NeoForge metadata. Nothing is hardcoded to a particular
/// Minecraft era: Forge versions come from Maven metadata and NeoForge prefixes are derived.
/// </summary>
public sealed class ModLoaderService
{
    private const string FabricLoaderUrl = "https://meta.fabricmc.net/v2/versions/loader";
    private const string FabricGameUrl = "https://meta.fabricmc.net/v2/versions/game";
    private const string QuiltLoaderUrl = "https://meta.quiltmc.org/v3/versions/loader";
    private const string QuiltGameUrl = "https://meta.quiltmc.org/v3/versions/game";
    private const string ForgeMetadataUrl = "https://maven.minecraftforge.net/net/minecraftforge/forge/maven-metadata.xml";
    private const string ForgePromotionsUrl = "https://files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json";
    private const string NeoForgeMetadataUrl = "https://maven.neoforged.net/releases/net/neoforged/neoforge/maven-metadata.xml";

    private readonly HttpClientService _http;
    private readonly IAppLogger _logger;

    public ModLoaderService(HttpClientService http, IAppLogger logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task<IReadOnlyList<LoaderVersionOption>> GetVersionsAsync(ModLoaderType loader, string minecraftVersion,
        CancellationToken cancellationToken = default)
    {
        if (loader == ModLoaderType.Vanilla || string.IsNullOrWhiteSpace(minecraftVersion))
            return Array.Empty<LoaderVersionOption>();

        try
        {
            return loader switch
            {
                ModLoaderType.Fabric => await GetFabricVersionsAsync(minecraftVersion, cancellationToken).ConfigureAwait(false),
                ModLoaderType.Quilt => await GetQuiltVersionsAsync(minecraftVersion, cancellationToken).ConfigureAwait(false),
                ModLoaderType.Forge => await GetForgeVersionsAsync(minecraftVersion, cancellationToken).ConfigureAwait(false),
                ModLoaderType.NeoForge => await GetNeoForgeVersionsAsync(minecraftVersion, cancellationToken).ConfigureAwait(false),
                _ => Array.Empty<LoaderVersionOption>()
            };
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not load {loader.DisplayName()} versions for {minecraftVersion}: {ex.Message}", "Loaders");
            throw new InvalidOperationException(
                Loc.F("Loader.LoadFailed", loader.DisplayName(), minecraftVersion), ex);
        }
    }

    public async Task<LoaderVersionOption?> GetRecommendedAsync(ModLoaderType loader, string minecraftVersion,
        CancellationToken cancellationToken = default)
    {
        var versions = await GetVersionsAsync(loader, minecraftVersion, cancellationToken).ConfigureAwait(false);
        return versions.FirstOrDefault(v => v.IsRecommended) ?? versions.FirstOrDefault();
    }

    public async Task<IReadOnlyList<string>> GetSupportedGameVersionsAsync(ModLoaderType loader, CancellationToken cancellationToken = default)
    {
        try
        {
            switch (loader)
            {
                case ModLoaderType.Fabric:
                {
                    var entries = await _http.GetJsonAsync<List<FabricGameEntry>>(FabricGameUrl, TimeSpan.FromHours(1), cancellationToken)
                        .ConfigureAwait(false);
                    return entries.Where(e => !string.IsNullOrWhiteSpace(e.Version))
                        .OrderByDescending(e => ParseMinecraftVersion(e.Version))
                        .Select(e => e.Version).ToList();
                }
                case ModLoaderType.Quilt:
                {
                    var entries = await _http.GetJsonAsync<List<FabricGameEntry>>(QuiltGameUrl, TimeSpan.FromHours(1), cancellationToken)
                        .ConfigureAwait(false);
                    return entries.Where(e => !string.IsNullOrWhiteSpace(e.Version))
                        .OrderByDescending(e => ParseMinecraftVersion(e.Version))
                        .Select(e => e.Version).ToList();
                }
                case ModLoaderType.Forge:
                {
                    var versions = await GetMavenVersionsAsync(ForgeMetadataUrl, cancellationToken).ConfigureAwait(false);
                    return versions
                        .Where(v => v.Contains('-'))
                        .Select(v => v[..v.IndexOf('-')])
                        .Where(v => v.StartsWith("1.", StringComparison.Ordinal) || v.Count(c => c == '.') == 1)
                        .Distinct(StringComparer.Ordinal)
                        .OrderByDescending(ParseMinecraftVersion)
                        .ToList();
                }
                case ModLoaderType.NeoForge:
                {
                    var versions = await GetMavenVersionsAsync(NeoForgeMetadataUrl, cancellationToken).ConfigureAwait(false);
                    return versions.Select(NeoForgeGameVersion)
                        .Where(v => v is not null)
                        .Select(v => v!)
                        .Distinct(StringComparer.Ordinal)
                        .OrderByDescending(ParseMinecraftVersion)
                        .ToList();
                }
                default:
                    return Array.Empty<string>();
            }
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not load supported {loader.DisplayName()} game versions: {ex.Message}", "Loaders");
            return Array.Empty<string>();
        }
    }

    private async Task<IReadOnlyList<LoaderVersionOption>> GetFabricVersionsAsync(string minecraftVersion, CancellationToken cancellationToken)
    {
        var url = $"{FabricLoaderUrl}/{Uri.EscapeDataString(minecraftVersion)}";
        var entries = await _http.GetJsonAsync<List<FabricLoaderEntry>>(url, TimeSpan.FromMinutes(30), cancellationToken)
            .ConfigureAwait(false);
        var versions = entries
            .Select(e => e.Loader?.Version)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(v => v, LoaderVersionComparer.Instance)
            .ToList();
        var firstStable = versions.FirstOrDefault(IsStable);
        return versions.Select(v => new LoaderVersionOption(v,
            string.Equals(v, firstStable, StringComparison.Ordinal), IsStable(v))).ToList();
    }

    private async Task<IReadOnlyList<LoaderVersionOption>> GetQuiltVersionsAsync(string minecraftVersion, CancellationToken cancellationToken)
    {
        var url = $"{QuiltLoaderUrl}/{Uri.EscapeDataString(minecraftVersion)}";
        var entries = await _http.GetJsonAsync<List<FabricLoaderEntry>>(url, TimeSpan.FromMinutes(30), cancellationToken)
            .ConfigureAwait(false);
        var versions = entries
            .Select(e => e.Loader?.Version)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(v => v, LoaderVersionComparer.Instance)
            .ToList();
        var firstStable = versions.FirstOrDefault(IsStable);
        return versions.Select(v => new LoaderVersionOption(v,
            string.Equals(v, firstStable, StringComparison.Ordinal), IsStable(v))).ToList();
    }

    private async Task<IReadOnlyList<LoaderVersionOption>> GetForgeVersionsAsync(string minecraftVersion, CancellationToken cancellationToken)
    {
        var all = await GetMavenVersionsAsync(ForgeMetadataUrl, cancellationToken).ConfigureAwait(false);
        var prefix = minecraftVersion + "-";
        var versions = all.Where(v => v.StartsWith(prefix, StringComparison.Ordinal))
            .Select(v => v[prefix.Length..])
            .Where(v => v.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(v => v, LoaderVersionComparer.Instance)
            .ToList();
        if (versions.Count == 0)
            return Array.Empty<LoaderVersionOption>();

        var recommended = await GetForgePromotionAsync(minecraftVersion, "recommended", cancellationToken).ConfigureAwait(false);
        var latest = await GetForgePromotionAsync(minecraftVersion, "latest", cancellationToken).ConfigureAwait(false);
        if (recommended is null || !versions.Contains(recommended, StringComparer.Ordinal))
            recommended = latest is not null && versions.Contains(latest, StringComparer.Ordinal)
                ? latest
                : versions.FirstOrDefault(IsStable) ?? versions[0];

        return versions.Select(v => new LoaderVersionOption(v,
            string.Equals(v, recommended, StringComparison.Ordinal), IsStable(v))).ToList();
    }

    private async Task<IReadOnlyList<LoaderVersionOption>> GetNeoForgeVersionsAsync(string minecraftVersion, CancellationToken cancellationToken)
    {
        var prefix = NeoForgePrefix(minecraftVersion);
        if (prefix is null)
            return Array.Empty<LoaderVersionOption>();

        var all = await GetMavenVersionsAsync(NeoForgeMetadataUrl, cancellationToken).ConfigureAwait(false);
        var versions = all.Where(v => v.StartsWith(prefix + ".", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(v => v, LoaderVersionComparer.Instance)
            .ToList();
        if (versions.Count == 0)
            return Array.Empty<LoaderVersionOption>();

        var recommended = versions.FirstOrDefault(IsStable) ?? versions[0];
        return versions.Select(v => new LoaderVersionOption(v,
            string.Equals(v, recommended, StringComparison.Ordinal), IsStable(v))).ToList();
    }

    private async Task<string?> GetForgePromotionAsync(string minecraftVersion, string channel, CancellationToken cancellationToken)
    {
        try
        {
            var promotions = await _http.GetJsonAsync<ForgePromotions>(ForgePromotionsUrl, TimeSpan.FromMinutes(30), cancellationToken)
                .ConfigureAwait(false);
            return promotions.Promos.TryGetValue($"{minecraftVersion}-{channel}", out var value) ? value : null;
        }
        catch
        {
            return null;
        }
    }

    private async Task<List<string>> GetMavenVersionsAsync(string url, CancellationToken cancellationToken)
    {
        var xml = await _http.GetStringAsync(url, TimeSpan.FromMinutes(30), cancellationToken).ConfigureAwait(false);
        var document = XDocument.Parse(xml);
        return document.Descendants("version")
            .Select(e => e.Value.Trim())
            .Where(v => v.Length > 0)
            .ToList();
    }

    private static bool IsStable(string version)
        => !version.Contains('-') && !version.Contains("alpha", StringComparison.OrdinalIgnoreCase) &&
           !version.Contains("beta", StringComparison.OrdinalIgnoreCase) &&
           !version.Contains("rc", StringComparison.OrdinalIgnoreCase);

    private static string? NeoForgePrefix(string minecraftVersion)
    {
        if (!minecraftVersion.StartsWith("1.", StringComparison.Ordinal))
        {
            // Year-based Minecraft versions (26.3) map directly to NeoForge 26.3.x.
            var parts = minecraftVersion.Split('.');
            return parts.Length >= 2 ? parts[0] + "." + parts[1] : null;
        }

        var rest = minecraftVersion[2..];
        var segments = rest.Split('.');
        if (segments.Length == 0) return null;
        return segments.Length == 1 ? segments[0] + ".0" : segments[0] + "." + segments[1];
    }

    private static string? NeoForgeGameVersion(string neoForgeVersion)
    {
        var parts = neoForgeVersion.Split('.');
        if (parts.Length < 2 || !int.TryParse(parts[0], out var major) || !int.TryParse(parts[1], out var minor))
            return null;
        return major >= 26 ? $"{major}.{minor}" : minor == 0 ? $"1.{major}" : $"1.{major}.{minor}";
    }

    private static Version ParseMinecraftVersion(string value)
    {
        var parts = value.Split('.');
        var major = int.TryParse(parts.ElementAtOrDefault(0), out var a) ? a : 0;
        var minor = int.TryParse(parts.ElementAtOrDefault(1), out var b) ? b : 0;
        var patch = parts.Length > 2 && int.TryParse(new string(parts[2].TakeWhile(char.IsDigit).ToArray()), out var c) ? c : 0;
        return new Version(major, minor, patch);
    }

    private sealed class FabricLoaderEntry
    {
        public FabricLoaderInfo? Loader { get; set; }
    }

    private sealed class FabricLoaderInfo
    {
        public string? Version { get; set; }
    }

    private sealed class FabricGameEntry
    {
        public string Version { get; set; } = string.Empty;
        public bool Stable { get; set; }
    }

    private sealed class ForgePromotions
    {
        public Dictionary<string, string> Promos { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>Compares loader versions numerically, keeping pre-releases below their final release.</summary>
public sealed class LoaderVersionComparer : IComparer<string>
{
    public static readonly LoaderVersionComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        var xCore = x.Split('-', '+')[0];
        var yCore = y.Split('-', '+')[0];
        var xParts = xCore.Split('.');
        var yParts = yCore.Split('.');
        var count = Math.Max(xParts.Length, yParts.Length);
        for (var i = 0; i < count; i++)
        {
            var xPart = xParts.ElementAtOrDefault(i) ?? "0";
            var yPart = yParts.ElementAtOrDefault(i) ?? "0";
            var xNumeric = long.TryParse(xPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out var xn);
            var yNumeric = long.TryParse(yPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out var yn);
            int comparison;
            if (xNumeric && yNumeric) comparison = xn.CompareTo(yn);
            else if (xNumeric) comparison = 1;
            else if (yNumeric) comparison = -1;
            else comparison = string.Compare(xPart, yPart, StringComparison.OrdinalIgnoreCase);
            if (comparison != 0) return comparison;
        }

        var xPre = x.Contains('-');
        var yPre = y.Contains('-');
        if (xPre != yPre) return xPre ? -1 : 1;
        return string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
    }
}
