using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using DimoxLauncher.Localization;
using DimoxLauncher.Models.Minecraft;
using DimoxLauncher.Services;
using DimoxLauncher.Utilities;

namespace DimoxLauncher.Services.Minecraft;

/// <summary>
/// Access to the official Mojang version manifest and version JSON files, including loader
/// inheritance resolution, library rules, native classifiers and asset metadata.
/// </summary>
public sealed class MinecraftVersionService
{
    public const string ManifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
    public const string LibrariesRepository = "https://libraries.minecraft.net/";
    public const string ResourcesRepository = "https://resources.download.minecraft.net/";

    private readonly HttpClientService _http;
    private readonly SettingsService _settings;
    private readonly IAppLogger _logger;
    private readonly SemaphoreSlim _manifestGate = new(1, 1);
    private readonly ConcurrentDictionary<string, ParsedVersionDocument> _documents = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, AssetIndexDocument> _assetIndexes = new(StringComparer.OrdinalIgnoreCase);
    private VersionManifest? _manifest;
    private DateTime _manifestFetchedUtc;

    public MinecraftVersionService(HttpClientService http, SettingsService settings, IAppLogger logger)
    {
        _http = http;
        _settings = settings;
        _logger = logger;
    }

    public string MinecraftRoot => _settings.MinecraftDirectory;
    public string VersionsDirectory => Path.Combine(MinecraftRoot, "versions");
    public string LibrariesDirectory => Path.Combine(MinecraftRoot, "libraries");
    public string AssetsDirectory => Path.Combine(MinecraftRoot, "assets");
    public string RuntimeDirectory => Path.Combine(MinecraftRoot, "runtime");
    public string LauncherProfilesPath => Path.Combine(MinecraftRoot, "launcher_profiles.json");

    public string GetVersionDirectory(string versionId) => Path.Combine(VersionsDirectory, SafeName(versionId));
    public string GetVersionJsonPath(string versionId) => Path.Combine(GetVersionDirectory(versionId), SafeName(versionId) + ".json");
    public string GetClientJarPath(string jarId) => Path.Combine(GetVersionDirectory(jarId), SafeName(jarId) + ".jar");
    public string GetNativesDirectory(string versionId) => Path.Combine(GetVersionDirectory(versionId), "natives");
    public string GetLogConfigPath(string fileId) => Path.Combine(AssetsDirectory, "log_configs", SafeName(fileId));
    public string GetAssetIndexPath(string indexId) => Path.Combine(AssetsDirectory, "indexes", SafeName(indexId) + ".json");
    public string GetAssetObjectPath(string hash)
        => Path.Combine(AssetsDirectory, "objects", hash.Length >= 2 ? hash[..2] : "00", hash);
    public string GetVirtualAssetsPath(string indexId) => Path.Combine(AssetsDirectory, "virtual", SafeName(indexId));
    public string GetResourcesAssetsPath() => Path.Combine(MinecraftRoot, "resources");

    public async Task<VersionManifest> GetManifestAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        if (!forceRefresh && _manifest is not null && DateTime.UtcNow - _manifestFetchedUtc < TimeSpan.FromMinutes(10))
            return _manifest;

        await _manifestGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!forceRefresh && _manifest is not null && DateTime.UtcNow - _manifestFetchedUtc < TimeSpan.FromMinutes(10))
                return _manifest;

            try
            {
                var manifest = await _http.GetJsonAsync<VersionManifest>(ManifestUrl, TimeSpan.FromMinutes(15), cancellationToken)
                    .ConfigureAwait(false);
                if (manifest.Versions.Count == 0)
                    throw new InvalidDataException(Loc.T("Version.EmptyManifest"));
                _manifest = manifest;
                _manifestFetchedUtc = DateTime.UtcNow;
                _logger.Info($"Minecraft version manifest loaded: {manifest.Versions.Count} versions.", "Minecraft");
                return manifest;
            }
            catch (Exception ex) when (_manifest is not null)
            {
                _logger.Warning($"Could not refresh the version manifest; using the cached copy. {ex.Message}", "Minecraft");
                return _manifest;
            }
        }
        finally
        {
            _manifestGate.Release();
        }
    }

    public async Task<MinecraftVersionSummary?> FindVersionAsync(string versionId, CancellationToken cancellationToken = default)
    {
        var manifest = await GetManifestAsync(false, cancellationToken).ConfigureAwait(false);
        return manifest.Versions.FirstOrDefault(v => string.Equals(v.Id, versionId, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<ParsedVersionDocument> GetVersionDocumentAsync(string versionId, CancellationToken cancellationToken = default)
    {
        var localPath = GetVersionJsonPath(versionId);
        if (File.Exists(localPath))
        {
            var stamp = File.GetLastWriteTimeUtc(localPath).Ticks.ToString(CultureInfo.InvariantCulture);
            if (_documents.TryGetValue(versionId, out var cached) && cached.Stamp == stamp)
                return cached;

            try
            {
                var json = await File.ReadAllTextAsync(localPath, cancellationToken).ConfigureAwait(false);
                var parsed = DeserializeDocument(json, localPath, stamp);
                _documents[versionId] = parsed;
                return parsed;
            }
            catch (Exception ex)
            {
                _logger.Warning($"Installed version JSON for {versionId} is unreadable; fetching from Mojang. {ex.Message}", "Minecraft");
            }
        }

        var summary = await FindVersionAsync(versionId, cancellationToken).ConfigureAwait(false)
                      ?? throw new MinecraftVersionNotFoundException(versionId);
        var remoteJson = await _http.GetStringAsync(summary.Url, TimeSpan.FromDays(7), cancellationToken).ConfigureAwait(false);
        var document = DeserializeDocument(remoteJson, null, "remote:" + summary.Sha1);
        _documents[versionId] = document;
        return document;
    }

    public async Task<MinecraftVersion> GetVersionAsync(string versionId, CancellationToken cancellationToken = default)
        => (await GetVersionDocumentAsync(versionId, cancellationToken).ConfigureAwait(false)).Version;

    public async Task<ResolvedMinecraftVersion> ResolveAsync(string versionId, MinecraftFeatures? features = null,
        CancellationToken cancellationToken = default)
    {
        features ??= new MinecraftFeatures();

        var chain = new List<ParsedVersionDocument>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var current = versionId;
        while (!string.IsNullOrWhiteSpace(current))
        {
            if (!seen.Add(current))
                throw new InvalidDataException(Loc.F("Version.CircularInheritance", current));
            if (chain.Count >= 12)
                throw new InvalidDataException(Loc.T("Version.InheritanceTooDeep"));

            var document = await GetVersionDocumentAsync(current, cancellationToken).ConfigureAwait(false);
            chain.Add(document);
            current = document.Version.InheritsFrom;
        }

        var child = chain[0].Version;
        var root = chain[^1].Version;

        var mainClass = chain.Select(d => d.Version.MainClass).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
                        ?? string.Empty;
        var type = chain.Select(d => d.Version.Type).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "release";
        var assetIndex = chain.Select(d => d.Version.AssetIndex).FirstOrDefault(v => v is not null);
        var assets = assetIndex?.Id
                     ?? chain.Select(d => d.Version.Assets).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
                     ?? "legacy";
        var javaVersion = chain.Select(d => d.Version.JavaVersion).FirstOrDefault(v => v is { MajorVersion: > 0 });
        var logging = chain.Select(d => d.Version.Logging).FirstOrDefault(v => v?.Client?.File is not null);
        var clientDownload = chain.Select(d => d.Version.Downloads?.Client).FirstOrDefault(v => v is not null);
        var jarId = chain.Select(d => d.Version.Jar).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
                    ?? root.Id;

        var releaseTime = chain.Select(d => ParseDate(d.Version.ReleaseTime ?? d.Version.Time)).FirstOrDefault(d => d is not null);
        var minimumLauncherVersion = chain.Max(d => d.Version.MinimumLauncherVersion ?? 0);

        var usesModernArguments = chain.Any(d => d.Version.Arguments is { Game.Count: > 0 } or { Jvm.Count: > 0 });
        var legacyArguments = chain.Select(d => d.Version.MinecraftArguments).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

        var gameArguments = new List<MinecraftArgument>();
        var jvmArguments = new List<MinecraftArgument>();
        foreach (var document in chain.AsEnumerable().Reverse())
        {
            if (document.Version.Arguments?.Game is { Count: > 0 } game)
                gameArguments.AddRange(game);
            if (document.Version.Arguments?.Jvm is { Count: > 0 } jvm)
                jvmArguments.AddRange(jvm);
        }

        var classpathLibraries = new List<ResolvedLibrary>();
        var nativeLibraries = new List<ResolvedLibrary>();
        var classpathKeys = new HashSet<string>(StringComparer.Ordinal);
        var nativeKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var document in chain)
        {
            foreach (var library in document.Version.Libraries)
            {
                if (!MinecraftRuleEvaluator.IsAllowed(library.Rules, features))
                    continue;
                if (!MavenCoordinate.TryParse(library.Name, out var coordinate))
                {
                    _logger.Warning($"Skipping unsupported library coordinate '{library.Name}'.", "Minecraft");
                    continue;
                }

                var baseUrl = NormalizeRepository(library.Url ?? LibrariesRepository);
                var isNativeClassifier = IsNativeClassifier(coordinate.Classifier);

                if (isNativeClassifier)
                {
                    var native = CreateLibrary(library, coordinate, baseUrl, isNative: true);
                    if (native is not null)
                    {
                        if (nativeKeys.Add(coordinate.ClassifierKey))
                            nativeLibraries.Add(native);
                        // Modern Minecraft (1.19+) uses `natives-*` Maven classifiers instead of the
                        // legacy `natives` map and expects those JARs on the classpath as well.
                        if (classpathKeys.Add(coordinate.ClassifierKey))
                            classpathLibraries.Add(native);
                    }
                    continue;
                }

                if (!string.IsNullOrEmpty(coordinate.Classifier) &&
                    (coordinate.Classifier.Equals("sources", StringComparison.OrdinalIgnoreCase) ||
                     coordinate.Classifier.Equals("javadoc", StringComparison.OrdinalIgnoreCase)))
                {
                    // Sources and javadoc artifacts are never runtime dependencies on the classpath.
                    continue;
                }

                var classpath = CreateLibrary(library, coordinate, baseUrl, isNative: false);
                var classpathKey = string.IsNullOrEmpty(coordinate.Classifier)
                    ? coordinate.GroupArtifact
                    : coordinate.ClassifierKey;
                if (classpath is not null && classpathKeys.Add(classpathKey))
                    classpathLibraries.Add(classpath);

                if (library.Natives is { Count: > 0 } natives)
                {
                    var osKey = MinecraftRuleEvaluator.OsName();
                    if (natives.TryGetValue(osKey, out var classifierTemplate) ||
                        (osKey == "osx" && natives.TryGetValue("macos", out classifierTemplate)))
                    {
                        var classifier = classifierTemplate
                            .Replace("${arch}", MinecraftRuleEvaluator.NativeArch(), StringComparison.OrdinalIgnoreCase);
                        var nativeArtifact = FindNativeArtifact(library, classifier);
                        var nativeCoordinate = coordinate.WithClassifier(classifier);
                        var native = CreateLibrary(library, nativeCoordinate, baseUrl, isNative: true, artifact: nativeArtifact);
                        if (native is not null)
                        {
                            var key = coordinate.GroupArtifact + ":" + nativeCoordinate.Classifier;
                            if (nativeKeys.Add(key))
                                nativeLibraries.Add(native);
                        }
                    }
                }
            }
        }

        return new ResolvedMinecraftVersion
        {
            Id = child.Id,
            JarId = jarId,
            Type = type,
            MainClass = mainClass,
            AssetsIndexId = assets,
            AssetIndex = assetIndex,
            ClientDownload = clientDownload,
            JavaVersion = javaVersion,
            Logging = logging,
            ClasspathLibraries = classpathLibraries,
            NativeLibraries = nativeLibraries,
            GameArguments = gameArguments,
            JvmArguments = jvmArguments,
            LegacyArguments = legacyArguments,
            UsesModernArguments = usesModernArguments,
            ReleaseTime = releaseTime,
            MinimumLauncherVersion = minimumLauncherVersion,
            InheritsFrom = child.InheritsFrom,
            Chain = chain.Select(d => d.Version.Id).ToList()
        };
    }

    public async Task<AssetIndexDocument> GetAssetIndexAsync(AssetIndexInfo? info, CancellationToken cancellationToken = default)
    {
        if (info is null || string.IsNullOrWhiteSpace(info.Url))
            return new AssetIndexDocument(new AssetIndex(), string.Empty, "missing", null);

        var localPath = GetAssetIndexPath(info.Id);
        var stamp = File.Exists(localPath) ? File.GetLastWriteTimeUtc(localPath).Ticks.ToString(CultureInfo.InvariantCulture) : "0";
        var cacheKey = info.Id + ":" + stamp;
        if (_assetIndexes.TryGetValue(cacheKey, out var cached))
            return cached;

        try
        {
            if (File.Exists(localPath))
            {
                var localJson = await File.ReadAllTextAsync(localPath, cancellationToken).ConfigureAwait(false);
                var localIndex = JsonSerializer.Deserialize<AssetIndex>(localJson, _http.JsonOptions)
                                 ?? throw new InvalidDataException(Loc.T("Version.EmptyAssetIndex"));
                var document = new AssetIndexDocument(localIndex, localJson, "local", localPath);
                _assetIndexes[cacheKey] = document;
                return document;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not read local asset index {info.Id}: {ex.Message}", "Minecraft");
        }

        var json = await _http.GetStringAsync(info.Url, TimeSpan.FromDays(30), cancellationToken).ConfigureAwait(false);
        var index = JsonSerializer.Deserialize<AssetIndex>(json, _http.JsonOptions)
                    ?? throw new InvalidDataException(Loc.T("Version.EmptyAssetIndexResponse"));
        var result = new AssetIndexDocument(index, json, "remote", localPath);
        _assetIndexes[cacheKey] = result;
        return result;
    }

    /// <summary>Writes an official version JSON (or loader profile) into the shared versions folder.</summary>
    public async Task SaveVersionDocumentAsync(MinecraftVersion document, string rawJson, CancellationToken cancellationToken = default)
    {
        var directory = GetVersionDirectory(document.Id);
        Directory.CreateDirectory(directory);
        var path = GetVersionJsonPath(document.Id);
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, rawJson, cancellationToken).ConfigureAwait(false);
        File.Move(temp, path, true);
        _documents[document.Id] = DeserializeDocument(rawJson, path, File.GetLastWriteTimeUtc(path).Ticks.ToString(CultureInfo.InvariantCulture));
        _logger.Info($"Version profile written: {path}", "Minecraft");
    }

    public async Task<VersionValidation> ValidateInstallationAsync(string versionId, CancellationToken cancellationToken = default)
    {
        var missing = new List<string>();
        ResolvedMinecraftVersion resolved;
        try
        {
            resolved = await ResolveAsync(versionId, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new VersionValidation(false, new List<string> { ex.Message }, 0, 0);
        }

        if (!File.Exists(GetVersionJsonPath(versionId)))
            missing.Add(GetVersionJsonPath(versionId));

        var jarPath = GetClientJarPath(resolved.JarId);
        if (resolved.ClientDownload is not null && !File.Exists(jarPath))
            missing.Add(jarPath);

        foreach (var library in resolved.ClasspathLibraries)
        {
            var path = library.GetPath(LibrariesDirectory);
            if (!File.Exists(path))
                missing.Add(path);
        }

        var assetCount = 0;
        var missingAssets = 0;
        if (resolved.AssetIndex is not null)
        {
            var indexPath = GetAssetIndexPath(resolved.AssetIndex.Id);
            if (!File.Exists(indexPath))
            {
                missing.Add(indexPath);
            }
            else
            {
                try
                {
                    var document = await GetAssetIndexAsync(resolved.AssetIndex, cancellationToken).ConfigureAwait(false);
                    foreach (var (name, value) in document.Index.Objects)
                    {
                        assetCount++;
                        var objectPath = GetAssetObjectPath(value.Hash);
                        if (!File.Exists(objectPath))
                        {
                            missingAssets++;
                            if (missing.Count < 200)
                                missing.Add(objectPath);
                        }
                        else if (document.Index.Virtual)
                        {
                            var virtualPath = Path.Combine(GetVirtualAssetsPath(resolved.AssetIndex.Id),
                                name.Replace('/', Path.DirectorySeparatorChar));
                            if (!File.Exists(virtualPath))
                                missing.Add(virtualPath);
                        }
                    }
                }
                catch (Exception ex)
                {
                    missing.Add($"Asset index {resolved.AssetIndex.Id}: {ex.Message}");
                }
            }
        }

        return new VersionValidation(missing.Count == 0, missing, assetCount, missingAssets);
    }

    public async Task<IReadOnlyList<MinecraftVersionSummary>> GetInstalledVersionsAsync(CancellationToken cancellationToken = default)
    {
        var result = new List<MinecraftVersionSummary>();
        if (!Directory.Exists(VersionsDirectory))
            return result;

        foreach (var directory in Directory.EnumerateDirectories(VersionsDirectory))
        {
            var id = Path.GetFileName(directory);
            var jsonPath = Path.Combine(directory, id + ".json");
            if (!File.Exists(jsonPath))
                continue;

            try
            {
                var json = await File.ReadAllTextAsync(jsonPath, cancellationToken).ConfigureAwait(false);
                var version = JsonSerializer.Deserialize<MinecraftVersion>(json, _http.JsonOptions);
                if (version is null || string.IsNullOrWhiteSpace(version.Id))
                    continue;
                result.Add(new MinecraftVersionSummary
                {
                    Id = version.Id,
                    Type = version.Type ?? "release",
                    ReleaseTime = ParseDate(version.ReleaseTime ?? version.Time),
                    Url = jsonPath
                });
            }
            catch
            {
                // A broken local file must not hide the other installed versions.
            }
        }

        return result.OrderByDescending(v => v.ReleaseTime ?? DateTime.MinValue).ToList();
    }

    public async Task EnsureLauncherProfilesAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(MinecraftRoot);
        if (File.Exists(LauncherProfilesPath))
            return;

        const string json = """
            {
              "profiles": {},
              "settings": {
                "enableSnapshots": false,
                "keepLauncherOpen": false,
                "showGameLog": false,
                "soundOn": false
              },
              "version": 3
            }
            """;
        await File.WriteAllTextAsync(LauncherProfilesPath, json, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Resolves all placeholders that are known before the process starts.</summary>
    public Dictionary<string, string> CreateBaseSubstitutions(ResolvedMinecraftVersion version, string gameDirectory,
        string? playerName, string? playerUuid, string? accessToken, string? xuid, int width, int height)
    {
        var uuid = (playerUuid ?? string.Empty).Replace("-", string.Empty);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["${auth_player_name}"] = playerName ?? string.Empty,
            ["${auth_uuid}"] = uuid,
            ["${auth_access_token}"] = accessToken ?? string.Empty,
            ["${auth_session}"] = accessToken is null ? string.Empty : $"token:{accessToken}:{uuid}",
            ["${auth_xuid}"] = xuid ?? string.Empty,
            ["${user_type}"] = "msa",
            ["${user_properties}"] = "{}",
            ["${clientid}"] = _settings.Settings.MicrosoftClientId,
            ["${version_name}"] = version.Id,
            ["${version_type}"] = version.Type,
            ["${game_directory}"] = gameDirectory,
            ["${assets_root}"] = AssetsDirectory,
            ["${game_assets}"] = Path.Combine(GetVirtualAssetsPath(version.AssetsIndexId)),
            ["${assets_index_name}"] = version.AssetsIndexId,
            ["${natives_directory}"] = GetNativesDirectory(version.Id),
            ["${library_directory}"] = LibrariesDirectory,
            ["${classpath_separator}"] = Path.PathSeparator.ToString(),
            ["${launcher_name}"] = "DimoxLauncher",
            ["${launcher_version}"] = "1.2.0",
            ["${resolution_width}"] = width.ToString(CultureInfo.InvariantCulture),
            ["${resolution_height}"] = height.ToString(CultureInfo.InvariantCulture),
            ["${quickPlayPath}"] = string.Empty
        };
    }

    public static string SafeName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(value.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "unknown" : cleaned;
    }

    private ParsedVersionDocument DeserializeDocument(string json, string? path, string stamp)
    {
        var version = JsonSerializer.Deserialize<MinecraftVersion>(json, _http.JsonOptions)
                      ?? throw new InvalidDataException(Loc.T("Version.EmptyJson"));
        if (string.IsNullOrWhiteSpace(version.Id))
            throw new InvalidDataException(Loc.T("Version.NoId"));
        var normalized = JsonSerializer.Serialize(version, _http.JsonOptions);
        return new ParsedVersionDocument(version, json, normalized, path, stamp);
    }

    private static ResolvedLibrary? CreateLibrary(MinecraftLibrary library, MavenCoordinate coordinate, string baseUrl,
        bool isNative, DownloadArtifact? artifact = null)
    {
        var download = artifact ?? library.Downloads?.Artifact;
        if (download is null && library.Downloads?.Artifacts is { Count: > 0 } artifacts && !string.IsNullOrEmpty(coordinate.Classifier))
        {
            if (artifacts.TryGetValue(coordinate.Classifier, out var byClassifier))
                download = byClassifier;
        }

        var relativePath = download?.Path;
        if (string.IsNullOrWhiteSpace(relativePath))
            relativePath = coordinate.RelativePath;
        relativePath = relativePath.Replace('\\', '/');

        var url = download?.Url;
        if (string.IsNullOrWhiteSpace(url))
            url = baseUrl + relativePath;

        return new ResolvedLibrary
        {
            Name = library.Name,
            Coordinate = coordinate,
            RelativePath = relativePath,
            Url = url,
            Sha1 = download?.Sha1 ?? library.Sha1,
            Size = download is { Size: > 0 } ? download.Size : library.Size,
            IsNativeArchive = isNative,
            Extract = library.Extract
        };
    }

    private static DownloadArtifact? FindNativeArtifact(MinecraftLibrary library, string classifier)
    {
        if (library.Downloads?.Classifiers is { Count: > 0 } classifiers)
        {
            if (classifiers.TryGetValue(classifier, out var exact))
                return exact;
            var alternate = classifier.EndsWith("-32", StringComparison.Ordinal) ? classifier[..^3]
                : classifier.EndsWith("-64", StringComparison.Ordinal) ? classifier[..^3]
                : classifier.EndsWith("-arm64", StringComparison.Ordinal) ? classifier[..^6]
                : null;
            if (alternate is not null && classifiers.TryGetValue(alternate, out var fallback))
                return fallback;
        }

        if (library.Downloads?.Artifacts is { Count: > 0 } artifacts && artifacts.TryGetValue(classifier, out var artifact))
            return artifact;
        return null;
    }

    private static bool IsNativeClassifier(string? classifier)
        => !string.IsNullOrWhiteSpace(classifier) &&
           (classifier.StartsWith("natives-", StringComparison.OrdinalIgnoreCase) ||
            classifier.Contains("-natives-", StringComparison.OrdinalIgnoreCase));

    private static string NormalizeRepository(string url)
        => url.EndsWith('/') ? url : url + "/";

    private static DateTime? ParseDate(string? value)
        => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var result)
            ? result
            : null;
}

public sealed record ParsedVersionDocument(MinecraftVersion Version, string RawJson, string NormalizedJson, string? LocalPath, string Stamp);

public sealed record AssetIndexDocument(AssetIndex Index, string RawJson, string Source, string? LocalPath);

public sealed record VersionValidation(bool IsComplete, IReadOnlyList<string> MissingFiles, int AssetCount, int MissingAssets)
{
    public string Summary => IsComplete
        ? Loc.T("Version.AllVerified")
        : MissingAssets > 0
            ? Loc.F("Version.MissingAssets", MissingAssets, Math.Max(0, MissingFiles.Count - MissingAssets))
            : Loc.F("Version.MissingFiles", MissingFiles.Count);
}

public sealed class MinecraftVersionNotFoundException : Exception
{
    public MinecraftVersionNotFoundException(string versionId)
        : base(Loc.F("Version.NotFound", versionId))
    {
        VersionId = versionId;
    }

    public string VersionId { get; }
}
