using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;

namespace DimoxLauncher.Services.Content;

public sealed record ContentInstallResult(IReadOnlyList<ContentIndexEntry> Installed, IReadOnlyList<string> Warnings)
{
    public int InstallCount => Installed.Count;
    public bool HasWarnings => Warnings.Count > 0;
}

public sealed record ContentUpdate(ContentIndexEntry Entry, ModrinthVersion Latest)
{
    public string Name => string.IsNullOrWhiteSpace(Entry.Title) ? Entry.FileName : Entry.Title;
    public string CurrentVersion => Entry.VersionNumber ?? Loc.T("Content.Update.UnknownVersion");
    public string LatestVersion => Latest.VersionNumber;
}

/// <summary>
/// Installs, updates, imports and removes mods, resource packs and shader packs for an
/// installation. Modrinth entries keep their project/version IDs and required dependencies
/// are resolved recursively. Local files are never uploaded or included in .dimox archives.
/// </summary>
public sealed class ContentManagerService
{
    private readonly ModrinthClient _modrinth;
    private readonly CurseForgeClient _curseForge;
    private readonly ContentIndexService _index;
    private readonly IAppLogger _logger;

    public ContentManagerService(ModrinthClient modrinth, CurseForgeClient curseForge,
        ContentIndexService index, IAppLogger logger)
    {
        _modrinth = modrinth;
        _curseForge = curseForge;
        _index = index;
        _logger = logger;
    }

    public async Task<ContentInstallResult> InstallFromModrinthAsync(Installation installation, ContentType type,
        ModrinthProject project, ModrinthVersion version, string? author = null, bool installDependencies = true,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        EnsureTypeAllowed(installation, type);
        var installed = new List<ContentIndexEntry>();
        var warnings = new List<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await InstallVersionCoreAsync(installation, type, project, version, author, installDependencies,
            installed, warnings, visited, progress, cancellationToken).ConfigureAwait(false);
        return new ContentInstallResult(installed, warnings);
    }

    public async Task<ContentInstallResult> InstallFromCurseForgeAsync(Installation installation, ContentType type,
        ModrinthProject project, ModrinthVersion version, string? author = null, bool installDependencies = true,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        EnsureTypeAllowed(installation, type);
        var installed = new List<ContentIndexEntry>();
        var warnings = new List<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await InstallCurseForgeCoreAsync(installation, type, project, version, author, installDependencies,
            installed, warnings, visited, progress, cancellationToken).ConfigureAwait(false);
        return new ContentInstallResult(installed, warnings);
    }

    public async Task<ContentIndexEntry> ImportLocalAsync(Installation installation, ContentType type,
        string sourcePath, CancellationToken cancellationToken = default)
    {
        EnsureTypeAllowed(installation, type);
        if (!File.Exists(sourcePath) && !Directory.Exists(sourcePath))
            throw new FileNotFoundException(Loc.T("Content.Error.SourceMissing"), sourcePath);
        if (type == ContentType.Mod && Directory.Exists(sourcePath))
            throw new InvalidOperationException(Loc.T("Content.Error.ModMustBeJar"));

        var directory = _index.GetContentDirectory(installation, type);
        Directory.CreateDirectory(directory);
        var name = UniqueName(directory, Path.GetFileName(sourcePath));
        var target = Path.Combine(directory, name);

        if (Directory.Exists(sourcePath))
            CopyDirectory(sourcePath, target, cancellationToken);
        else
            await CopyFileAsync(sourcePath, target, cancellationToken).ConfigureAwait(false);

        var metadata = type == ContentType.Mod
            ? await ReadLocalMetadataAsync(target, cancellationToken).ConfigureAwait(false)
            : null;
        var entry = new ContentIndexEntry
        {
            Type = type,
            Source = ContentSource.Local,
            FileName = name,
            Enabled = true,
            Title = metadata is null || string.IsNullOrWhiteSpace(metadata.Name)
                ? Path.GetFileNameWithoutExtension(name)
                : metadata.Name,
            VersionNumber = metadata?.Version,
            Loader = metadata?.Loader,
            GameVersion = installation.MinecraftVersion,
            Description = Loc.T("Content.Source.LocalHint"),
            Dependencies = metadata?.Dependencies ?? new List<string>()
        };
        await _index.AddAsync(installation, entry, cancellationToken).ConfigureAwait(false);
        _logger.Info($"Imported local {type} '{name}' from {sourcePath}.", "Content");
        return entry;
    }

    public Task ToggleAsync(Installation installation, ContentIndexEntry entry, CancellationToken cancellationToken = default)
        => _index.ToggleAsync(installation, entry, cancellationToken);

    public Task RemoveAsync(Installation installation, ContentIndexEntry entry, CancellationToken cancellationToken = default)
        => _index.RemoveAsync(installation, entry, cancellationToken);

    public async Task<List<ContentUpdate>> CheckUpdatesAsync(Installation installation,
        CancellationToken cancellationToken = default)
    {
        var entries = await _index.LoadAsync(installation, cancellationToken).ConfigureAwait(false);
        var updates = new List<ContentUpdate>();
        foreach (var entry in entries.Where(item => item.Source == ContentSource.Modrinth &&
                                                   !string.IsNullOrWhiteSpace(item.ProjectId)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var versions = await _modrinth.GetVersionsAsync(entry.ProjectId!, entry.Type,
                    installation.MinecraftVersion, installation.Loader, cancellationToken).ConfigureAwait(false);
                var latest = versions.FirstOrDefault();
                if (latest is null) continue;
                if (!string.Equals(latest.Id, entry.VersionId, StringComparison.OrdinalIgnoreCase))
                    updates.Add(new ContentUpdate(entry, latest));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Warning($"Could not check updates for '{entry.Title}': {ex.Message}", "Content");
            }
        }

        return updates;
    }

    public async Task<ContentInstallResult> UpdateAsync(Installation installation, ContentIndexEntry entry,
        CancellationToken cancellationToken = default)
    {
        EnsureTypeAllowed(installation, entry.Type);
        if (string.IsNullOrWhiteSpace(entry.ProjectId))
            throw new InvalidOperationException(Loc.T("Content.Error.NoProjectId"));
        var project = await _modrinth.GetProjectAsync(entry.ProjectId!, cancellationToken).ConfigureAwait(false);
        var versions = await _modrinth.GetVersionsAsync(entry.ProjectId!, entry.Type,
            installation.MinecraftVersion, installation.Loader, cancellationToken).ConfigureAwait(false);
        var latest = versions.FirstOrDefault()
                     ?? throw new InvalidOperationException(Loc.T("Content.Error.NoCompatibleVersion"));

        return await ReplaceWithVersionAsync(installation, entry, project, latest, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<ContentInstallResult> InstallSpecificVersionAsync(Installation installation, ContentIndexEntry entry,
        ModrinthVersion targetVersion, CancellationToken cancellationToken = default)
    {
        EnsureTypeAllowed(installation, entry.Type);
        if (string.IsNullOrWhiteSpace(entry.ProjectId))
            throw new InvalidOperationException(Loc.T("Content.Error.NoProjectId"));
        var project = await _modrinth.GetProjectAsync(entry.ProjectId!, cancellationToken).ConfigureAwait(false);
        return await ReplaceWithVersionAsync(installation, entry, project, targetVersion, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<ContentInstallResult> ReplaceWithVersionAsync(Installation installation, ContentIndexEntry entry,
        ModrinthProject project, ModrinthVersion targetVersion, CancellationToken cancellationToken)
    {
        var oldFile = _index.GetFilePath(installation, entry, true);
        var oldDisabled = oldFile + ".disabled";
        var result = await InstallVersionCoreAsync(installation, entry.Type, project, targetVersion, entry.Author, false,
            new List<ContentIndexEntry>(), new List<string>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            null, cancellationToken, entry).ConfigureAwait(false);

        if (!string.Equals(Path.GetFileName(oldFile), result.FileName, StringComparison.OrdinalIgnoreCase))
        {
            TryDelete(oldFile);
            TryDelete(oldDisabled);
        }

        return new ContentInstallResult(new[] { result }, Array.Empty<string>());
    }

    /// <summary>Reads Fabric, Quilt, Forge or NeoForge metadata from a mod jar.</summary>
    public Task<LocalModMetadata?> ReadLocalMetadataAsync(string jarPath, CancellationToken cancellationToken = default)
    {
        return Task.Run<LocalModMetadata?>(() =>
        {
            try
            {
                if (!File.Exists(jarPath)) return null;
                using var archive = ZipFile.OpenRead(jarPath);
                var entry = FindEntry(archive, "fabric.mod.json");
                if (entry is not null) return ParseFabric(entry, "fabric");
                entry = FindEntry(archive, "quilt.mod.json");
                if (entry is not null) return ParseQuilt(entry);
                entry = FindEntry(archive, "META-INF/neoforge.mods.toml");
                if (entry is not null) return ParseToml(entry, "neoforge");
                entry = FindEntry(archive, "META-INF/mods.toml");
                if (entry is not null) return ParseToml(entry, "forge");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Debug($"Could not read mod metadata from {jarPath}: {ex.Message}", "Content");
            }

            return null;
        }, cancellationToken);
    }

    private async Task<ContentIndexEntry> InstallVersionCoreAsync(Installation installation, ContentType type,
        ModrinthProject project, ModrinthVersion version, string? author, bool installDependencies,
        List<ContentIndexEntry> installed, List<string> warnings, HashSet<string> visited,
        IProgress<string>? progress, CancellationToken cancellationToken, ContentIndexEntry? replaceEntry = null,
        byte[]? preDownloadedBytes = null)
    {
        if (!visited.Add(project.Id))
            return installed.FirstOrDefault(item => string.Equals(item.ProjectId, project.Id, StringComparison.OrdinalIgnoreCase))
                   ?? throw new InvalidOperationException(Loc.T("Content.Error.DependencyLoop"));

        var file = version.PrimaryFile
            ?? throw new InvalidDataException(Loc.T("Content.Error.NoFile"));
        var directory = _index.GetContentDirectory(installation, type);
        Directory.CreateDirectory(directory);

        progress?.Report(Loc.F("Content.Progress.Downloading", project.Title));
        var bytes = preDownloadedBytes ?? await _modrinth.DownloadAsync(file, cancellationToken).ConfigureAwait(false);

        var desiredName = SafeFileName(file.FileName);
        var name = replaceEntry is not null &&
                   string.Equals(Path.GetFileName(desiredName), Path.GetFileName(replaceEntry.FileName),
                       StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileName(replaceEntry.FileName)
            : UniqueName(directory, desiredName);
        var target = Path.Combine(directory, name);
        var temp = target + ".part";
        await File.WriteAllBytesAsync(temp, bytes, cancellationToken).ConfigureAwait(false);
        File.Move(temp, target, true);

        var entry = new ContentIndexEntry
        {
            Id = replaceEntry?.Id ?? Guid.NewGuid().ToString("N"),
            Type = type,
            Source = ContentSource.Modrinth,
            FileName = name,
            Enabled = true,
            Title = project.Title,
            IconUrl = project.IconUrl,
            ProjectId = project.Id,
            VersionId = version.Id,
            VersionNumber = version.VersionNumber,
            Author = author ?? replaceEntry?.Author,
            Description = project.Description,
            Loader = type == ContentType.Mod ? InstallationLoader(installation.Loader) : null,
            GameVersion = version.GameVersions.Any(v => string.Equals(v, installation.MinecraftVersion, StringComparison.OrdinalIgnoreCase))
                ? installation.MinecraftVersion
                : version.GameVersions.FirstOrDefault(),
            Sha1 = file.Sha1,
            Dependencies = version.Dependencies
                .Where(dependency => dependency.IsRequired && !string.IsNullOrWhiteSpace(dependency.ProjectId))
                .Select(dependency => dependency.ProjectId!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList()
        };
        await _index.AddAsync(installation, entry, cancellationToken).ConfigureAwait(false);
        installed.Add(entry);
        _logger.Info($"Installed Modrinth {type} '{project.Title}' ({version.VersionNumber}).", "Content");

        if (!installDependencies || type != ContentType.Mod) return entry;

        var current = await _index.LoadAsync(installation, cancellationToken).ConfigureAwait(false);
        var known = current.Where(item => !string.IsNullOrWhiteSpace(item.ProjectId))
            .Select(item => item.ProjectId!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var dependency in version.Dependencies.Where(dependency => dependency.IsRequired &&
                                                                           !string.IsNullOrWhiteSpace(dependency.ProjectId)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (known.Contains(dependency.ProjectId!)) continue;
            try
            {
                progress?.Report(Loc.F("Content.Progress.Dependency", dependency.ProjectId!));
                var dependencyProject = await _modrinth.GetProjectAsync(dependency.ProjectId!, cancellationToken)
                    .ConfigureAwait(false);
                var dependencyVersions = await _modrinth.GetVersionsAsync(dependency.ProjectId!, ContentType.Mod,
                    installation.MinecraftVersion, installation.Loader, cancellationToken).ConfigureAwait(false);
                var preferred = !string.IsNullOrWhiteSpace(dependency.VersionId)
                    ? dependencyVersions.FirstOrDefault(v => string.Equals(v.Id, dependency.VersionId, StringComparison.OrdinalIgnoreCase))
                    : null;
                var dependencyVersion = preferred ?? dependencyVersions.FirstOrDefault();
                if (dependencyVersion is null)
                {
                    warnings.Add(Loc.F("Content.Warning.DependencyUnavailable", dependencyProject.Title));
                    continue;
                }

                // If the newest dependency version declares a `breaks` conflict with already-installed
                // mods (e.g. a newer Sodium beta breaking Iris), pick the first non-breaking version.
                if (preferred is null && dependencyVersions.Count > 1 &&
                    await PickNonBreakingVersionAsync(installation, dependencyVersions, cancellationToken).ConfigureAwait(false) is { } nonBreaking)
                {
                    dependencyVersion = nonBreaking.Version;
                    await InstallVersionCoreAsync(installation, ContentType.Mod, dependencyProject, dependencyVersion,
                        null, true, installed, warnings, visited, progress, cancellationToken,
                        preDownloadedBytes: nonBreaking.Bytes).ConfigureAwait(false);
                }
                else
                {
                    await InstallVersionCoreAsync(installation, ContentType.Mod, dependencyProject, dependencyVersion,
                        null, true, installed, warnings, visited, progress, cancellationToken).ConfigureAwait(false);
                }
                known.Add(dependency.ProjectId!);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                warnings.Add(Loc.F("Content.Warning.DependencyFailed", dependency.ProjectId!, ex.Message));
                _logger.Warning($"Could not install dependency {dependency.ProjectId}: {ex.Message}", "Content");
            }
        }

        return entry;
    }

    private async Task<ContentIndexEntry> InstallCurseForgeCoreAsync(Installation installation, ContentType type,
        ModrinthProject project, ModrinthVersion version, string? author, bool installDependencies,
        List<ContentIndexEntry> installed, List<string> warnings, HashSet<string> visited,
        IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (!visited.Add(project.Id))
            return installed.FirstOrDefault(item => string.Equals(item.ProjectId, project.Id, StringComparison.OrdinalIgnoreCase))
                   ?? throw new InvalidOperationException(Loc.T("Content.Error.DependencyLoop"));

        var file = version.PrimaryFile
            ?? throw new InvalidDataException(Loc.T("Content.Error.NoFile"));
        var directory = _index.GetContentDirectory(installation, type);
        Directory.CreateDirectory(directory);

        progress?.Report(Loc.F("Content.Progress.Downloading", project.Title));
        var bytes = await _curseForge.DownloadAsync(file, cancellationToken).ConfigureAwait(false);

        var desiredName = SafeFileName(file.FileName);
        var name = UniqueName(directory, desiredName);
        var target = Path.Combine(directory, name);
        var temp = target + ".part";
        await File.WriteAllBytesAsync(temp, bytes, cancellationToken).ConfigureAwait(false);
        File.Move(temp, target, true);

        var entry = new ContentIndexEntry
        {
            Id = Guid.NewGuid().ToString("N"),
            Type = type,
            Source = ContentSource.CurseForge,
            FileName = name,
            Enabled = true,
            Title = project.Title,
            IconUrl = project.IconUrl,
            ProjectId = project.Id,
            VersionId = version.Id,
            VersionNumber = version.VersionNumber,
            Author = author,
            Description = project.Description,
            Loader = type == ContentType.Mod ? InstallationLoader(installation.Loader) : null,
            GameVersion = version.GameVersions.Any(v => string.Equals(v, installation.MinecraftVersion, StringComparison.OrdinalIgnoreCase))
                ? installation.MinecraftVersion
                : version.GameVersions.FirstOrDefault(),
            Sha1 = file.Sha1,
            Dependencies = version.Dependencies
                .Where(dependency => dependency.IsRequired && !string.IsNullOrWhiteSpace(dependency.ProjectId))
                .Select(dependency => dependency.ProjectId!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList()
        };
        await _index.AddAsync(installation, entry, cancellationToken).ConfigureAwait(false);
        installed.Add(entry);
        _logger.Info($"Installed CurseForge {type} '{project.Title}' ({version.VersionNumber}).", "Content");

        if (!installDependencies || type != ContentType.Mod) return entry;

        var current = await _index.LoadAsync(installation, cancellationToken).ConfigureAwait(false);
        var known = current.Where(item => !string.IsNullOrWhiteSpace(item.ProjectId))
            .Select(item => item.ProjectId!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var dependency in version.Dependencies.Where(d => d.IsRequired && !string.IsNullOrWhiteSpace(d.ProjectId)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (known.Contains(dependency.ProjectId!)) continue;
            try
            {
                progress?.Report(Loc.F("Content.Progress.Dependency", dependency.ProjectId!));
                var depProject = await _curseForge.GetProjectAsync(dependency.ProjectId!, cancellationToken).ConfigureAwait(false);
                var depVersions = await _curseForge.GetVersionsAsync(dependency.ProjectId!, ContentType.Mod,
                    installation.MinecraftVersion, installation.Loader, cancellationToken).ConfigureAwait(false);
                var depVersion = depVersions.FirstOrDefault();
                if (depVersion is null)
                {
                    warnings.Add(Loc.F("Content.Warning.DependencyUnavailable", depProject.Title));
                    continue;
                }

                await InstallCurseForgeCoreAsync(installation, ContentType.Mod, depProject, depVersion,
                    null, true, installed, warnings, visited, progress, cancellationToken).ConfigureAwait(false);
                known.Add(dependency.ProjectId!);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                warnings.Add(Loc.F("Content.Warning.DependencyFailed", dependency.ProjectId!, ex.Message));
                _logger.Warning($"Could not install CurseForge dependency {dependency.ProjectId}: {ex.Message}", "Content");
            }
        }

        return entry;
    }

    private async Task<(ModrinthVersion Version, byte[] Bytes)?> PickNonBreakingVersionAsync(
        Installation installation, IReadOnlyList<ModrinthVersion> candidates, CancellationToken cancellationToken)
    {
        var installedEntries = await _index.LoadAsync(installation, cancellationToken).ConfigureAwait(false);
        var installedMeta = new Dictionary<string, LocalModMetadata>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in installedEntries.Where(e => e.Type == ContentType.Mod && e.Enabled))
        {
            var meta = await ReadLocalMetadataAsync(_index.GetFilePath(installation, entry, true), cancellationToken)
                .ConfigureAwait(false);
            if (meta is not null && !string.IsNullOrWhiteSpace(meta.ModId))
                installedMeta[meta.ModId] = meta;
        }

        if (installedMeta.Count == 0)
            return null;

        (ModrinthVersion Version, byte[] Bytes)? firstDownloaded = null;
        foreach (var candidate in candidates.Take(6))
        {
            var file = candidate.PrimaryFile;
            if (file is null) continue;
            byte[] bytes;
            try
            {
                bytes = await _modrinth.DownloadAsync(file, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                continue;
            }

            firstDownloaded ??= (candidate, bytes);
            var candidateMeta = ReadLocalMetadataFromBytes(bytes);
            if (candidateMeta is null || !HasConflictWith(candidateMeta, installedMeta))
                return (candidate, bytes);
        }

        return firstDownloaded;
    }

    private static bool HasConflictWith(LocalModMetadata candidate, IReadOnlyDictionary<string, LocalModMetadata> installed)
    {
        foreach (var (targetId, ranges) in candidate.Breaks)
        {
            if (installed.TryGetValue(targetId, out var existing) &&
                Utilities.FabricSemver.MatchesAny(existing.Version, ranges))
                return true;
        }

        if (!string.IsNullOrWhiteSpace(candidate.ModId))
        {
            foreach (var existing in installed.Values)
            {
                if (existing.Breaks.TryGetValue(candidate.ModId, out var ranges) &&
                    Utilities.FabricSemver.MatchesAny(candidate.Version, ranges))
                    return true;
            }
        }

        return false;
    }

    private static LocalModMetadata? ReadLocalMetadataFromBytes(byte[] jarBytes)
    {
        try
        {
            using var stream = new MemoryStream(jarBytes, writable: false);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            var entry = FindEntry(archive, "fabric.mod.json");
            if (entry is not null) return ParseFabric(entry, "fabric");
            entry = FindEntry(archive, "quilt.mod.json");
            if (entry is not null) return ParseQuilt(entry);
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static ZipArchiveEntry? FindEntry(ZipArchive archive, string name)
        => archive.Entries.FirstOrDefault(entry =>
            entry.FullName.Replace('\\', '/').Equals(name, StringComparison.OrdinalIgnoreCase));

    private static LocalModMetadata ParseFabric(ZipArchiveEntry entry, string loader)
    {
        using var stream = entry.Open();
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        var metadata = new LocalModMetadata
        {
            Loader = loader,
            ModId = ReadString(root, "id"),
            Name = ReadString(root, "name"),
            Version = ReadString(root, "version")
        };
        if (root.TryGetProperty("depends", out var depends) && depends.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in depends.EnumerateObject())
            {
                if (property.Name is "minecraft" or "fabricloader" or "java" or "fabric-api") continue;
                metadata.Dependencies.Add(property.Name);
            }
        }

        ReadBreakMap(root, "breaks", metadata.Breaks);
        ReadBreakMap(root, "conflicts", metadata.Breaks);

        return metadata;
    }

    private static void ReadBreakMap(JsonElement root, string propertyName, Dictionary<string, List<string>> target)
    {
        if (!root.TryGetProperty(propertyName, out var map) || map.ValueKind != JsonValueKind.Object)
            return;

        foreach (var property in map.EnumerateObject())
        {
            var ranges = new List<string>();
            if (property.Value.ValueKind == JsonValueKind.String)
            {
                var value = property.Value.GetString();
                if (!string.IsNullOrWhiteSpace(value)) ranges.Add(value);
            }
            else if (property.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in property.Value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                        ranges.Add(item.GetString()!);
                }
            }

            if (ranges.Count == 0) continue;
            if (!target.TryGetValue(property.Name, out var existing))
            {
                existing = new List<string>();
                target[property.Name] = existing;
            }
            existing.AddRange(ranges);
        }
    }

    private static LocalModMetadata ParseQuilt(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        var quilt = root.TryGetProperty("quilt_loader", out var loaderElement) ? loaderElement : root;
        var metadata = new LocalModMetadata
        {
            Loader = "quilt",
            ModId = ReadString(quilt, "id"),
            Version = ReadString(quilt, "version")
        };
        if (quilt.TryGetProperty("metadata", out var meta) && meta.ValueKind == JsonValueKind.Object)
            metadata.Name = ReadString(meta, "name");
        if (quilt.TryGetProperty("depends", out var depends))
        {
            if (depends.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in depends.EnumerateArray())
                {
                    var id = ReadString(item, "id");
                    if (!string.IsNullOrWhiteSpace(id) && !IsCoreDependency(id))
                        metadata.Dependencies.Add(id);
                }
            }
            else if (depends.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in depends.EnumerateObject())
                    if (!IsCoreDependency(property.Name))
                        metadata.Dependencies.Add(property.Name);
            }
        }

        return metadata;
    }

    private static LocalModMetadata ParseToml(ZipArchiveEntry entry, string loader)
    {
        using var stream = entry.Open();
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();
        var metadata = new LocalModMetadata
        {
            Loader = loader,
            ModId = FirstMatch(text, "^\\s*modId\\s*=\\s*[\"']([^\"']+)[\"']"),
            Name = FirstMatch(text, "^\\s*displayName\\s*=\\s*[\"']([^\"']+)[\"']"),
            Version = FirstMatch(text, "^\\s*version\\s*=\\s*[\"']([^\"']+)[\"']")
        };
        foreach (Match block in Regex.Matches(text, @"\[\[dependencies\.[^\]]+\]\](?<body>[\s\S]*?)(?=\n\s*\[|\z)"))
        {
            var body = block.Groups["body"].Value;
            var id = FirstMatch(body, "^\\s*modId\\s*=\\s*[\"']([^\"']+)[\"']");
            if (string.IsNullOrWhiteSpace(id) || IsCoreDependency(id)) continue;
            var mandatory = FirstMatch(body, "^\\s*mandatory\\s*=\\s*(true|false)");
            if (string.Equals(mandatory, "false", StringComparison.OrdinalIgnoreCase)) continue;
            metadata.Dependencies.Add(id);
        }

        return metadata;
    }

    private static string FirstMatch(string text, string pattern)
    {
        var match = Regex.Match(text, pattern, RegexOptions.Multiline | RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : string.Empty;
    }

    private static bool IsCoreDependency(string id)
        => id.Equals("minecraft", StringComparison.OrdinalIgnoreCase) ||
           id.Equals("forge", StringComparison.OrdinalIgnoreCase) ||
           id.Equals("neoforge", StringComparison.OrdinalIgnoreCase) ||
           id.Equals("fabricloader", StringComparison.OrdinalIgnoreCase) ||
           id.Equals("fabric-api", StringComparison.OrdinalIgnoreCase) ||
           id.Equals("java", StringComparison.OrdinalIgnoreCase);

    private static string ReadString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static async Task CopyFileAsync(string source, string target, CancellationToken cancellationToken)
    {
        var bytes = await File.ReadAllBytesAsync(source, cancellationToken).ConfigureAwait(false);
        await File.WriteAllBytesAsync(target, bytes, cancellationToken).ConfigureAwait(false);
    }

    private static void CopyDirectory(string source, string target, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            cancellationToken.ThrowIfCancellationRequested();
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        }

        foreach (var directory in Directory.EnumerateDirectories(source))
            CopyDirectory(directory, Path.Combine(target, Path.GetFileName(directory)), cancellationToken);
    }

    private static string UniqueName(string directory, string name)
    {
        var safe = SafeFileName(name);
        var path = Path.Combine(directory, safe);
        if (!File.Exists(path) && !Directory.Exists(path)) return safe;

        var baseName = Path.GetFileNameWithoutExtension(safe);
        var extension = Path.GetExtension(safe);
        for (var index = 2; index < 1000; index++)
        {
            var candidate = $"{baseName} ({index}){extension}";
            path = Path.Combine(directory, candidate);
            if (!File.Exists(path) && !Directory.Exists(path)) return candidate;
        }

        return $"{baseName}-{Guid.NewGuid():N}{extension}";
    }

    private static string SafeFileName(string name)
    {
        var candidate = Path.GetFileName(name ?? string.Empty);
        if (string.IsNullOrWhiteSpace(candidate) || candidate is "." or "..")
            candidate = "content.bin";
        foreach (var invalid in Path.GetInvalidFileNameChars())
            candidate = candidate.Replace(invalid, '_');
        return candidate;
    }

    private static string InstallationLoader(ModLoaderType loader) => loader switch
    {
        ModLoaderType.Fabric => "fabric",
        ModLoaderType.Quilt => "quilt",
        ModLoaderType.Forge => "forge",
        ModLoaderType.NeoForge => "neoforge",
        _ => "vanilla"
    };

    private static void EnsureTypeAllowed(Installation installation, ContentType type)
    {
        if (ContentPolicyService.IsBlockedForLoader(installation.Loader, type))
            throw new InvalidOperationException(Loc.T("Content.Error.VanillaBlocked"));
    }

    private void TryDelete(string path)
    {        try
        {
            if (File.Exists(path)) File.Delete(path);
            else if (Directory.Exists(path)) Directory.Delete(path, true);
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not delete old content {path}: {ex.Message}", "Content");
        }
    }
}
