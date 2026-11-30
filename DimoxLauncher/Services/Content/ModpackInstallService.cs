using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;

namespace DimoxLauncher.Services.Content;

public sealed record ModpackInstallResult(Installation Installation, int FileCount, long TotalBytes);

/// <summary>
/// Downloads a Modrinth .mrpack archive, resolves its Minecraft version and mod loader,
/// extracts overrides, downloads client files through DownloadService and registers a new
/// isolated Installation.
/// </summary>
public sealed class ModpackInstallService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly ModrinthClient _modrinth;
    private readonly DownloadService _downloads;
    private readonly HttpClientService _http;
    private readonly SettingsService _settings;
    private readonly AppPaths _paths;
    private readonly AppState _appState;
    private readonly IAppLogger _logger;

    public ModpackInstallService(ModrinthClient modrinth, DownloadService downloads, HttpClientService http,
        SettingsService settings, AppPaths paths, AppState appState, IAppLogger logger)
    {
        _modrinth = modrinth;
        _downloads = downloads;
        _http = http;
        _settings = settings;
        _paths = paths;
        _appState = appState;
        _logger = logger;
    }

    public async Task<ModpackInstallResult> InstallFromModrinthAsync(ModrinthProject project, ModrinthVersion version,
        IProgress<string>? status = null, CancellationToken cancellationToken = default)
    {
        var primaryFile = version.PrimaryFile
            ?? throw new InvalidDataException(Loc.T("Content.Error.NoFile"));

        status?.Report(Loc.F("ModpackBrowser.DownloadingPack", project.Title));
        var mrpackBytes = await _modrinth.DownloadAsync(primaryFile, cancellationToken).ConfigureAwait(false);

        using var memory = new MemoryStream(mrpackBytes, writable: false);
        using var archive = new ZipArchive(memory, ZipArchiveMode.Read);

        var indexEntry = archive.GetEntry("modrinth.index.json")
                         ?? throw new InvalidDataException(Loc.T("ModpackBrowser.InvalidMrpack"));

        MrpackIndex index;
        await using (var stream = indexEntry.Open())
        {
            index = await JsonSerializer.DeserializeAsync<MrpackIndex>(stream, JsonOptions, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw new InvalidDataException(Loc.T("ModpackBrowser.InvalidMrpack"));
        }

        if (!index.Dependencies.TryGetValue("minecraft", out var minecraftVersion) ||
            string.IsNullOrWhiteSpace(minecraftVersion))
            throw new InvalidDataException(Loc.T("ModpackBrowser.MissingMinecraftVersion"));

        var (loader, loaderVersion) = ResolveLoader(index.Dependencies);
        var id = Guid.NewGuid().ToString("N");
        var gameDirectory = _paths.GetInstanceDirectory(id);
        Directory.CreateDirectory(gameDirectory);

        var baseName = string.IsNullOrWhiteSpace(project.Title) ? index.Name : project.Title;
        var installation = new Installation
        {
            Id = id,
            Name = UniqueName(string.IsNullOrWhiteSpace(baseName) ? Loc.T("Archive.DefaultName") : baseName),
            IconKey = loader == ModLoaderType.Vanilla ? "grass" : "diamond",
            MinecraftVersion = minecraftVersion.Trim(),
            Loader = loader,
            LoaderVersion = loaderVersion,
            GameDirectory = gameDirectory,
            MinMemoryMb = Math.Clamp(_settings.Settings.DefaultMinRamMb, 256, 65536),
            MaxMemoryMb = Math.Clamp(Math.Max(_settings.Settings.DefaultMaxRamMb, 4096), 512, 65536),
            JvmArguments = _settings.Settings.DefaultJvmArguments,
            GameArguments = _settings.Settings.DefaultGameArguments,
            Notes = string.IsNullOrWhiteSpace(project.Description) ? index.Summary ?? string.Empty : project.Description,
            IsEnabled = true,
            CreatedUtc = DateTime.UtcNow
        };

        await TrySaveProjectIconAsync(installation, project.IconUrl, cancellationToken).ConfigureAwait(false);

        status?.Report(Loc.T("ModpackBrowser.ExtractingOverrides"));
        var overrideCount = ExtractOverrides(archive, gameDirectory, cancellationToken);

        var requests = new List<DownloadFileRequest>();
        var gameRootFull = Path.GetFullPath(gameDirectory);
        foreach (var file in index.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file.Env is not null &&
                string.Equals(file.Env.Client, "unsupported", StringComparison.OrdinalIgnoreCase))
                continue;
            if (string.IsNullOrWhiteSpace(file.Path) || file.Downloads is not { Count: > 0 })
                continue;

            var relative = file.Path.Replace('\\', '/').TrimStart('/');
            var destination = Path.GetFullPath(Path.Combine(gameDirectory, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(gameRootFull, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Loc.T("Archive.UnsafePath"));

            var url = file.Downloads[0];
            string? sha1 = null;
            if (file.Hashes is not null && file.Hashes.TryGetValue("sha1", out var hash) && !string.IsNullOrWhiteSpace(hash))
                sha1 = hash;

            requests.Add(new DownloadFileRequest(url, destination, sha1, file.FileSize > 0 ? file.FileSize : null));
        }

        long totalBytes = 0;
        if (requests.Count > 0)
        {
            status?.Report(Loc.F("ModpackBrowser.DownloadingFiles", requests.Count));
            await _downloads.RunBatchAsync(installation.Name, DownloadCategory.Mod, requests,
                $"modpack:{project.Id}", cancellationToken).ConfigureAwait(false);
            totalBytes = requests.Sum(r => r.Size ?? 0);
        }

        await _appState.AddInstallationAsync(installation, cancellationToken).ConfigureAwait(false);
        _logger.Info(
            $"Imported Modrinth modpack '{installation.Name}' ({installation.MinecraftVersion}, {installation.Loader} {installation.LoaderVersion}), {requests.Count} download(s) + {overrideCount} override(s).",
            "Modpack");

        return new ModpackInstallResult(installation, requests.Count + overrideCount, totalBytes);
    }

    private static (ModLoaderType Loader, string Version) ResolveLoader(Dictionary<string, string> dependencies)
    {
        if (dependencies.TryGetValue("fabric-loader", out var fabric) && !string.IsNullOrWhiteSpace(fabric))
            return (ModLoaderType.Fabric, fabric.Trim());
        if (dependencies.TryGetValue("quilt-loader", out var quilt) && !string.IsNullOrWhiteSpace(quilt))
            return (ModLoaderType.Quilt, quilt.Trim());
        if (dependencies.TryGetValue("neoforge", out var neoforge) && !string.IsNullOrWhiteSpace(neoforge))
            return (ModLoaderType.NeoForge, neoforge.Trim());
        if (dependencies.TryGetValue("forge", out var forge) && !string.IsNullOrWhiteSpace(forge))
            return (ModLoaderType.Forge, forge.Trim());
        return (ModLoaderType.Vanilla, string.Empty);
    }

    private static int ExtractOverrides(ZipArchive archive, string gameDirectory, CancellationToken cancellationToken,
        params string[] prefixes)
    {
        var count = 0;
        var rootFull = Path.GetFullPath(gameDirectory);
        var activePrefixes = prefixes.Length > 0 ? prefixes : new[] { "overrides/", "client-overrides/" };
        foreach (var prefix in activePrefixes.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(entry.Name)) continue;
                var normalized = entry.FullName.Replace('\\', '/');
                if (!normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                var relative = normalized[prefix.Length..].TrimStart('/');
                if (string.IsNullOrWhiteSpace(relative)) continue;

                var destination = Path.GetFullPath(Path.Combine(gameDirectory, relative.Replace('/', Path.DirectorySeparatorChar)));
                if (!destination.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(Loc.T("Archive.UnsafePath"));

                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                entry.ExtractToFile(destination, true);
                count++;
            }
        }
        return count;
    }

    private async Task TrySaveProjectIconAsync(Installation installation, string? iconUrl,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(iconUrl)) return;
        try
        {
            var bytes = await _http.DownloadClient.GetByteArrayAsync(iconUrl, cancellationToken).ConfigureAwait(false);
            if (bytes.Length == 0) return;
            Directory.CreateDirectory(_paths.IconsDirectory);
            var ext = Path.GetExtension(new Uri(iconUrl).AbsolutePath);
            if (string.IsNullOrWhiteSpace(ext) || ext.Length > 5) ext = ".png";
            var iconPath = Path.Combine(_paths.IconsDirectory, installation.Id + ext.ToLowerInvariant());
            await File.WriteAllBytesAsync(iconPath, bytes, cancellationToken).ConfigureAwait(false);
            installation.IconPath = iconPath;
        }
        catch (Exception ex)
        {
            _logger.Debug($"Could not download modpack icon {iconUrl}: {ex.Message}", "Modpack");
        }
    }

    private string UniqueName(string baseName)
    {
        var name = baseName.Trim();
        if (name.Length > 60) name = name[..60].TrimEnd();
        if (_appState.Installations.All(i => !i.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return name;
        for (var i = 2; i < 100; i++)
        {
            var candidate = $"{name} {i}";
            if (_appState.Installations.All(inst => !inst.Name.Equals(candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
        }
        return name + " " + Guid.NewGuid().ToString("N")[..4];
    }

    private sealed class MrpackIndex
    {
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("summary")] public string? Summary { get; set; }
        [JsonPropertyName("dependencies")] public Dictionary<string, string> Dependencies { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        [JsonPropertyName("files")] public List<MrpackFile> Files { get; set; } = new();
    }

    private sealed class MrpackFile
    {
        [JsonPropertyName("path")] public string Path { get; set; } = string.Empty;
        [JsonPropertyName("hashes")] public Dictionary<string, string>? Hashes { get; set; }
        [JsonPropertyName("env")] public MrpackEnv? Env { get; set; }
        [JsonPropertyName("downloads")] public List<string>? Downloads { get; set; }
        [JsonPropertyName("fileSize")] public long FileSize { get; set; }
    }

    private sealed class MrpackEnv
    {
        [JsonPropertyName("client")] public string? Client { get; set; }
        [JsonPropertyName("server")] public string? Server { get; set; }
    }
}
