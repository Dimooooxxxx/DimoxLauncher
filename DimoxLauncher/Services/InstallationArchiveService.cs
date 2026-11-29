using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Utilities;

namespace DimoxLauncher.Services;

public sealed record InstallationArchiveResult(string Path, int FileCount, long TotalBytes);

public sealed record InstallationImportResult(Installation Installation, int FileCount, long TotalBytes);

/// <summary>
/// Packages an installation as a portable .dimox archive (metadata, custom icon, mods,
/// resource packs, shaders, configs and game options), and restores it on any machine.
/// </summary>
public sealed class InstallationArchiveService
{
    private static readonly string[] ContentDirectories = { "mods", "config", "resourcepacks", "shaderpacks" };
    private static readonly string[] ContentFiles = { "options.txt", "optionsof.txt", "servers.dat" };
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly AppPaths _paths;
    private readonly IAppLogger _logger;

    public InstallationArchiveService(AppPaths paths, IAppLogger logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public async Task<InstallationArchiveResult> ExportAsync(Installation installation, string destinationPath,
        CancellationToken cancellationToken = default)
    {
        if (!destinationPath.EndsWith(".dimox", StringComparison.OrdinalIgnoreCase) &&
            !destinationPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            destinationPath += ".dimox";

        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var manifest = InstallationArchiveManifest.FromInstallation(installation);
        var fileCount = 0;
        long totalBytes = 0;

        await Task.Run(async () =>
        {
            await using var output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
            using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);

            var manifestEntry = archive.CreateEntry("installation.json", CompressionLevel.Optimal);
            await using (var stream = manifestEntry.Open())
                await JsonSerializer.SerializeAsync(stream, manifest, JsonOptions, cancellationToken).ConfigureAwait(false);

            var icon = installation.IconPath;
            if (!string.IsNullOrWhiteSpace(icon) && File.Exists(icon))
            {
                var iconEntry = archive.CreateEntry("icon" + Path.GetExtension(icon).ToLowerInvariant(), CompressionLevel.Optimal);
                await using var target = iconEntry.Open();
                await using var source = File.OpenRead(icon);
                await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            }

            foreach (var folder in ContentDirectories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var root = Path.Combine(installation.GameDirectory, folder);
                if (!Directory.Exists(root)) continue;
                foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var relative = Path.GetRelativePath(installation.GameDirectory, file).Replace('\\', '/');
                    var entry = archive.CreateEntry(relative, CompressionLevel.Optimal);
                    var info = new FileInfo(file);
                    await using var target = entry.Open();
                    await using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
                    fileCount++;
                    totalBytes += info.Length;
                }
            }

            foreach (var name in ContentFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var file = Path.Combine(installation.GameDirectory, name);
                if (!File.Exists(file)) continue;
                var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                await using var target = entry.Open();
                await using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
                fileCount++;
                totalBytes += new FileInfo(file).Length;
            }
        }, cancellationToken).ConfigureAwait(false);

        _logger.Info($"Exported '{installation.Name}' to {destinationPath} ({fileCount} files, {Format.Bytes(totalBytes)}).",
            "Archive");
        return new InstallationArchiveResult(destinationPath, fileCount, totalBytes);
    }

    public async Task<InstallationImportResult> ImportAsync(string archivePath, IEnumerable<string> existingNames,
        CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(archivePath);
        InstallationArchiveManifest manifest;
        string? iconSource = null;
        string? extractionRoot = null;

        if (extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            var json = await File.ReadAllTextAsync(archivePath, cancellationToken).ConfigureAwait(false);
            manifest = JsonSerializer.Deserialize<InstallationArchiveManifest>(json, JsonOptions)
                       ?? throw new InvalidDataException(Loc.T("Archive.EmptyOrInvalid"));
        }
        else
        {
            extractionRoot = Path.Combine(_paths.CacheDirectory, "imports", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(extractionRoot);

            using var archive = ZipFile.OpenRead(archivePath);
            var manifestEntry = archive.GetEntry("installation.json")
                                ?? throw new InvalidDataException(Loc.T("Archive.MissingManifest"));
            await using (var stream = manifestEntry.Open())
            {
                manifest = await JsonSerializer.DeserializeAsync<InstallationArchiveManifest>(stream, JsonOptions,
                                 cancellationToken).ConfigureAwait(false)
                           ?? throw new InvalidDataException(Loc.T("Archive.InvalidMetadata"));
            }

            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(entry.Name)) continue;
                if (entry.FullName.Equals("installation.json", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (entry.FullName.StartsWith("icon.", StringComparison.OrdinalIgnoreCase) && entry.FullName.IndexOf('/') < 0)
                {
                    var iconPath = Path.Combine(extractionRoot, "icon" + Path.GetExtension(entry.FullName));
                    entry.ExtractToFile(iconPath, true);
                    iconSource = iconPath;
                    continue;
                }

                var destination = Path.GetFullPath(Path.Combine(extractionRoot, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                if (!destination.StartsWith(Path.GetFullPath(extractionRoot), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(Loc.T("Archive.UnsafePath"));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                entry.ExtractToFile(destination, true);
            }
        }

        if (string.IsNullOrWhiteSpace(manifest.MinecraftVersion))
            throw new InvalidDataException(Loc.T("Archive.NoVersion"));

        var installation = manifest.ToInstallation();
        var conflict = existingNames.Any(name => name.Equals(installation.Name, StringComparison.OrdinalIgnoreCase));
        if (conflict)
            installation.Name += $" ({Loc.T("Archive.ImportedSuffix")})";

        installation.Id = Guid.NewGuid().ToString("N");
        installation.GameDirectory = _paths.GetInstanceDirectory(installation.Id);
        installation.CreatedUtc = DateTime.UtcNow;
        installation.LastPlayedUtc = null;
        installation.VersionId = string.Empty;

        Directory.CreateDirectory(installation.GameDirectory);
        var fileCount = 0;
        long totalBytes = 0;

        if (extractionRoot is not null)
        {
            foreach (var folder in ContentDirectories)
            {
                var source = Path.Combine(extractionRoot, folder);
                if (!Directory.Exists(source)) continue;
                var stats = await CopyDirectoryAsync(source, Path.Combine(installation.GameDirectory, folder),
                    cancellationToken).ConfigureAwait(false);
                fileCount += stats.Files;
                totalBytes += stats.Bytes;
            }

            foreach (var name in ContentFiles)
            {
                var source = Path.Combine(extractionRoot, name);
                if (!File.Exists(source)) continue;
                var destination = Path.Combine(installation.GameDirectory, name);
                await CopyFileAsync(source, destination, cancellationToken).ConfigureAwait(false);
                fileCount++;
                totalBytes += new FileInfo(destination).Length;
            }

            if (iconSource is not null)
            {
                var iconDestination = Path.Combine(_paths.IconsDirectory, installation.Id + Path.GetExtension(iconSource));
                await CopyFileAsync(iconSource, iconDestination, cancellationToken).ConfigureAwait(false);
                installation.IconPath = iconDestination;
            }

            try { Directory.Delete(extractionRoot, true); }
            catch (Exception ex) { _logger.Debug($"Import scratch cleanup failed: {ex.Message}", "Archive"); }
        }

        _logger.Info($"Imported '{installation.Name}' ({fileCount} files, {Format.Bytes(totalBytes)}).", "Archive");
        return new InstallationImportResult(installation, fileCount, totalBytes);
    }

    /// <summary>Copies the user content of one installation into another (used by Duplicate).</summary>
    public async Task<(int Files, long Bytes)> CopyContentAsync(string sourceDirectory, string targetDirectory,
        CancellationToken cancellationToken = default)
    {
        var files = 0;
        long bytes = 0;
        await Task.Run(async () =>
        {
            foreach (var folder in ContentDirectories)
            {
                var source = Path.Combine(sourceDirectory, folder);
                if (!Directory.Exists(source)) continue;
                var stats = await CopyDirectoryAsync(source, Path.Combine(targetDirectory, folder), cancellationToken)
                    .ConfigureAwait(false);
                files += stats.Files;
                bytes += stats.Bytes;
            }

            foreach (var name in ContentFiles)
            {
                var source = Path.Combine(sourceDirectory, name);
                if (!File.Exists(source)) continue;
                var destination = Path.Combine(targetDirectory, name);
                await CopyFileAsync(source, destination, cancellationToken).ConfigureAwait(false);
                files++;
                bytes += new FileInfo(destination).Length;
            }
        }, cancellationToken).ConfigureAwait(false);
        return (files, bytes);
    }

    private static async Task<(int Files, long Bytes)> CopyDirectoryAsync(string source, string target,
        CancellationToken cancellationToken)
    {
        var files = 0;
        long bytes = 0;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(source, file);
            var destination = Path.Combine(target, relative);
            await CopyFileAsync(file, destination, cancellationToken).ConfigureAwait(false);
            files++;
            bytes += new FileInfo(destination).Length;
        }
        return (files, bytes);
    }

    private static async Task CopyFileAsync(string source, string destination, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
        await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
    }
}

public sealed class InstallationArchiveManifest
{
    public int FormatVersion { get; set; } = 1;
    public string Name { get; set; } = "Imported installation";
    public string IconKey { get; set; } = "grass";
    public string MinecraftVersion { get; set; } = string.Empty;
    public ModLoaderType Loader { get; set; }
    public string LoaderVersion { get; set; } = string.Empty;
    public string VersionId { get; set; } = string.Empty;
    public int MinMemoryMb { get; set; } = 1024;
    public int MaxMemoryMb { get; set; } = 4096;
    public string JvmArguments { get; set; } = string.Empty;
    public string GameArguments { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;

    public static InstallationArchiveManifest FromInstallation(Installation installation) => new()
    {
        Name = installation.Name,
        IconKey = installation.IconKey,
        MinecraftVersion = installation.MinecraftVersion,
        Loader = installation.Loader,
        LoaderVersion = installation.LoaderVersion,
        VersionId = installation.VersionId,
        MinMemoryMb = installation.MinMemoryMb,
        MaxMemoryMb = installation.MaxMemoryMb,
        JvmArguments = installation.JvmArguments,
        GameArguments = installation.GameArguments,
        Notes = installation.Notes,
        IsEnabled = installation.IsEnabled
    };

    public Installation ToInstallation() => new()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? Loc.T("Archive.DefaultName") : Name.Trim(),
        IconKey = IconService.NormalizeKey(IconKey),
        MinecraftVersion = MinecraftVersion.Trim(),
        Loader = Loader,
        LoaderVersion = LoaderVersion?.Trim() ?? string.Empty,
        VersionId = VersionId ?? string.Empty,
        MinMemoryMb = Math.Clamp(MinMemoryMb, 256, 65536),
        MaxMemoryMb = Math.Clamp(MaxMemoryMb, Math.Clamp(MinMemoryMb, 256, 65536), 65536),
        JvmArguments = JvmArguments ?? string.Empty,
        GameArguments = GameArguments ?? string.Empty,
        Notes = Notes ?? string.Empty,
        IsEnabled = IsEnabled
    };
}
