using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DimoxLauncher.Localization;

namespace DimoxLauncher.Services;

public sealed record AppUpdateInfo(
    bool HasUpdate,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseUrl,
    string? Notes,
    string? AssetName,
    string? DownloadUrl,
    long? AssetSize);

public sealed record AppUpdateApplyResult(bool LaunchedInstaller, string? FilePath, string? FallbackUrl);

/// <summary>
/// Checks GitHub Releases for newer DimoxLauncher versions and downloads the matching
/// platform installer/package when the user confirms an update.
/// </summary>
public sealed class AppUpdateService
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/Dimooooxxxx/DimoxLauncher/releases/latest";
    private const string ReleasesPageUrl = "https://github.com/Dimooooxxxx/DimoxLauncher/releases";

    private readonly HttpClientService _http;
    private readonly AppPaths _paths;
    private readonly IAppLogger _logger;

    public AppUpdateService(HttpClientService http, AppPaths paths, IAppLogger logger)
    {
        _http = http;
        _paths = paths;
        _logger = logger;
        CurrentVersion = ResolveCurrentVersion();
    }

    public Version CurrentVersion { get; }
    public string CurrentVersionDisplay => $"v{CurrentVersion.Major}.{CurrentVersion.Minor}.{Math.Max(0, CurrentVersion.Build)}";

    public async Task<AppUpdateInfo> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var json = await _http.GetStringAsync(
                    LatestReleaseApiUrl,
                    null,
                    cancellationToken,
                    ("Accept", "application/vnd.github+json"),
                    ("X-GitHub-Api-Version", "2022-11-28"))
                .ConfigureAwait(false);

            var release = JsonSerializer.Deserialize<GitHubReleaseDto>(json, _http.JsonOptions);
            if (release is null)
                return NoUpdate();

            var latestParsed = ResolveReleaseVersion(release);
            var hasUpdate = latestParsed is not null && latestParsed > CurrentVersion;
            var latestDisplay = latestParsed is not null
                ? $"v{latestParsed.Major}.{latestParsed.Minor}.{Math.Max(0, latestParsed.Build)}"
                : (!string.IsNullOrWhiteSpace(release.Name) ? release.Name.Trim() : release.TagName.Trim());

            var asset = hasUpdate ? SelectPlatformAsset(release.Assets) : null;
            return new AppUpdateInfo(
                hasUpdate,
                CurrentVersionDisplay,
                latestDisplay,
                string.IsNullOrWhiteSpace(release.HtmlUrl) ? ReleasesPageUrl : release.HtmlUrl!,
                TrimNotes(release.Body),
                asset?.Name,
                asset?.BrowserDownloadUrl,
                asset?.Size);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            _logger.Debug("GitHub repository has no published releases yet.", "Updater");
            return NoUpdate();
        }
    }

    public async Task<AppUpdateApplyResult> DownloadAndApplyAsync(AppUpdateInfo update,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(update.DownloadUrl) || string.IsNullOrWhiteSpace(update.AssetName))
        {
            OpenUrl(update.ReleaseUrl);
            return new AppUpdateApplyResult(false, null, update.ReleaseUrl);
        }

        var updatesDir = Path.Combine(_paths.DataDirectory, "updates");
        Directory.CreateDirectory(updatesDir);
        var safeName = Path.GetFileName(update.AssetName);
        var targetPath = Path.Combine(updatesDir, safeName);
        var tempPath = targetPath + ".part";

        using (var request = new HttpRequestMessage(HttpMethod.Get, update.DownloadUrl))
        using (var response = await _http.DownloadClient
                   .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                   .ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            var totalBytes = response.Content.Headers.ContentLength ?? update.AssetSize ?? -1L;
            await using var remoteStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

            var buffer = new byte[81920];
            long downloaded = 0;
            int lastPercent = -1;
            int read;
            while ((read = await remoteStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                downloaded += read;
                if (totalBytes > 0 && progress is not null)
                {
                    var pct = (int)Math.Clamp(downloaded * 100L / totalBytes, 0, 100);
                    if (pct != lastPercent)
                    {
                        lastPercent = pct;
                        progress.Report(pct / 100.0);
                    }
                }
            }
            await fileStream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        File.Move(tempPath, targetPath, overwrite: true);
        _logger.Info($"Downloaded app update '{safeName}' to {targetPath}.", "Updater");

        if (OperatingSystem.IsWindows() && safeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = targetPath,
                UseShellExecute = true
            });
            return new AppUpdateApplyResult(true, targetPath, null);
        }

        if (OperatingSystem.IsMacOS() && safeName.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "open",
                Arguments = $"\"{targetPath}\"",
                UseShellExecute = true
            });
            return new AppUpdateApplyResult(false, targetPath, null);
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = AppPaths.OpenFolderCommand(),
            Arguments = updatesDir,
            UseShellExecute = true
        });
        return new AppUpdateApplyResult(false, targetPath, null);
    }

    public void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not open release URL {url}: {ex.Message}", "Updater");
        }
    }

    private AppUpdateInfo NoUpdate()
        => new(false, CurrentVersionDisplay, CurrentVersionDisplay, ReleasesPageUrl, null, null, null, null);

    private static GitHubAssetDto? SelectPlatformAsset(List<GitHubAssetDto>? assets)
    {
        if (assets is null || assets.Count == 0) return null;

        if (OperatingSystem.IsWindows())
        {
            return assets.FirstOrDefault(a => a.Name.EndsWith("-setup.exe", StringComparison.OrdinalIgnoreCase))
                   ?? assets.FirstOrDefault(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                   ?? assets.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        }

        if (OperatingSystem.IsMacOS())
        {
            var archToken = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";
            return assets.FirstOrDefault(a =>
                       a.Name.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase) &&
                       a.Name.Contains(archToken, StringComparison.OrdinalIgnoreCase))
                   ?? assets.FirstOrDefault(a => a.Name.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase));
        }

        return assets.FirstOrDefault(a => a.Name.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase))
               ?? assets.FirstOrDefault(a => a.Name.EndsWith(".deb", StringComparison.OrdinalIgnoreCase))
               ?? assets.FirstOrDefault(a => a.Name.EndsWith(".rpm", StringComparison.OrdinalIgnoreCase));
    }

    private static Version ResolveCurrentVersion()
    {
        var assembly = typeof(AppUpdateService).Assembly;
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (ParseVersion(info) is { } parsedInfo)
            return parsedInfo;

        var v = assembly.GetName().Version;
        return v is not null ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(1, 0, 0);
    }

    private static readonly Regex SemVerExtractRegex = new(@"\bv?(\d+\.\d+(?:\.\d+)?)\b", RegexOptions.Compiled);

    private static Version? ResolveReleaseVersion(GitHubReleaseDto release)
    {
        if (ParseVersion(release.TagName) is { } fromTag)
            return fromTag;

        if (ExtractVersionFromText(release.Name) is { } fromName)
            return fromName;

        if (release.Assets is { Count: > 0 })
        {
            foreach (var asset in release.Assets)
            {
                if (ExtractVersionFromText(asset.Name) is { } fromAsset)
                    return fromAsset;
            }
        }

        return null;
    }

    private static Version? ExtractVersionFromText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var match = SemVerExtractRegex.Match(text);
        return match.Success ? ParseVersion(match.Groups[1].Value) : null;
    }

    private static Version? ParseVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var clean = raw.Trim().TrimStart('v', 'V');
        var plus = clean.IndexOf('+');
        if (plus >= 0) clean = clean[..plus];
        var dash = clean.IndexOf('-');
        if (dash >= 0) clean = clean[..dash];
        if (!Version.TryParse(clean, out var parsed)) return null;
        return new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build));
    }

    private static string? TrimNotes(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        var trimmed = body.Trim();
        return trimmed.Length <= 420 ? trimmed : trimmed[..420].TrimEnd() + "…";
    }

    private sealed class GitHubReleaseDto
    {
        [JsonPropertyName("tag_name")] public string TagName { get; set; } = string.Empty;
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("html_url")] public string? HtmlUrl { get; set; }
        [JsonPropertyName("body")] public string? Body { get; set; }
        [JsonPropertyName("assets")] public List<GitHubAssetDto>? Assets { get; set; }
    }

    private sealed class GitHubAssetDto
    {
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("browser_download_url")] public string BrowserDownloadUrl { get; set; } = string.Empty;
        [JsonPropertyName("size")] public long Size { get; set; }
    }
}
