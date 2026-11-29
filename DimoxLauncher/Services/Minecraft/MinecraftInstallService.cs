using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Models.Minecraft;
using DimoxLauncher.Utilities;

namespace DimoxLauncher.Services.Minecraft;

public sealed record MinecraftInstallResult(string VersionId, string JarId, bool AlreadyInstalled, int FileCount, long TotalBytes);

public sealed record LoaderInstallResult(string VersionId, string LoaderVersion, bool AlreadyInstalled, string? Warning = null);

/// <summary>
/// Installs vanilla Minecraft and loader profiles into the shared Minecraft directory.
/// Every official file is checked against its SHA-1, and all downloads flow through the
/// resumable queue rather than blocking the UI.
/// </summary>
public sealed class MinecraftInstallService
{
    private const string ForgeMaven = "https://maven.minecraftforge.net/net/minecraftforge/forge";
    private const string NeoForgeMaven = "https://maven.neoforged.net/releases/net/neoforged/neoforge";
    private readonly MinecraftVersionService _versions;
    private readonly DownloadService _downloads;
    private readonly HttpClientService _http;
    private readonly JavaService _java;
    private readonly SettingsService _settings;
    private readonly IAppLogger _logger;
    private readonly SemaphoreSlim _installGate = new(1, 1);

    public MinecraftInstallService(MinecraftVersionService versions, DownloadService downloads, HttpClientService http,
        JavaService java, SettingsService settings, IAppLogger logger)
    {
        _versions = versions;
        _downloads = downloads;
        _http = http;
        _java = java;
        _settings = settings;
        _logger = logger;
    }

    public async Task<MinecraftInstallResult> InstallVanillaAsync(string versionId, bool force = false,
        IProgress<string>? status = null, CancellationToken cancellationToken = default)
    {
        await _installGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            status?.Report(Loc.T("Install.ReadingMetadata"));
            var document = await _versions.GetVersionDocumentAsync(versionId, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(document.Version.InheritsFrom))
                throw new InvalidOperationException(Loc.F("Install.NotVanilla", versionId));

            if (!force)
            {
                var existing = await _versions.ValidateInstallationAsync(versionId, cancellationToken).ConfigureAwait(false);
                if (existing.IsComplete && File.Exists(_versions.GetVersionJsonPath(versionId)))
                {
                    status?.Report(Loc.T("Install.AlreadyInstalled"));
                    return new MinecraftInstallResult(versionId, versionId, true, 0, 0);
                }
            }

            var resolved = await _versions.ResolveAsync(versionId, cancellationToken: cancellationToken).ConfigureAwait(false);
            var assetDocument = await _versions.GetAssetIndexAsync(resolved.AssetIndex, cancellationToken).ConfigureAwait(false);
            var files = new List<DownloadFileRequest>();

            if (resolved.ClientDownload is not null)
            {
                var jarPath = _versions.GetClientJarPath(resolved.JarId);
                files.Add(new DownloadFileRequest(resolved.ClientDownload.Url, jarPath, resolved.ClientDownload.Sha1,
                    resolved.ClientDownload.Size > 0 ? resolved.ClientDownload.Size : null));
            }

            foreach (var library in resolved.AllLibraries)
            {
                files.Add(new DownloadFileRequest(library.Url, library.GetPath(_versions.LibrariesDirectory), library.Sha1, library.Size));
            }

            if (resolved.AssetIndex is not null)
            {
                files.Add(new DownloadFileRequest(resolved.AssetIndex.Url, _versions.GetAssetIndexPath(resolved.AssetIndex.Id),
                    resolved.AssetIndex.Sha1, resolved.AssetIndex.Size > 0 ? resolved.AssetIndex.Size : null));
            }

            var logFile = resolved.Logging?.Client?.File;
            if (logFile is not null && !string.IsNullOrWhiteSpace(logFile.Url))
            {
                files.Add(new DownloadFileRequest(logFile.Url, _versions.GetLogConfigPath(resolved.Logging!.Client!.FileId),
                    logFile.Sha1, logFile.Size > 0 ? logFile.Size : null));
            }

            foreach (var (_, asset) in assetDocument.Index.Objects)
            {
                if (string.IsNullOrWhiteSpace(asset.Hash) || asset.Hash.Length < 2)
                    continue;
                var url = MinecraftVersionService.ResourcesRepository + asset.Hash[..2] + "/" + asset.Hash;
                files.Add(new DownloadFileRequest(url, _versions.GetAssetObjectPath(asset.Hash), asset.Hash,
                    asset.Size > 0 ? asset.Size : null));
            }

            // Assets share hashes; two names can point at the same object.
            files = files
                .GroupBy(f => f.Destination, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();

            var totalBytes = files.Sum(f => f.Size ?? 0);
            status?.Report(Loc.F("Install.Downloading", files.Count, Format.Bytes(totalBytes)));
            await _downloads.RunBatchAsync($"Minecraft {versionId}", DownloadCategory.Minecraft, files,
                $"minecraft:{versionId}", cancellationToken).ConfigureAwait(false);

            status?.Report(Loc.T("Install.Extracting"));
            await ExtractNativesAsync(resolved, cancellationToken).ConfigureAwait(false);

            status?.Report(Loc.T("Install.Preparing"));
            await PrepareVirtualAssetsAsync(assetDocument.Index, resolved.AssetIndex?.Id, cancellationToken).ConfigureAwait(false);
            await _versions.SaveVersionDocumentAsync(document.Version, document.RawJson, cancellationToken).ConfigureAwait(false);
            await _versions.EnsureLauncherProfilesAsync(cancellationToken).ConfigureAwait(false);

            var validation = await _versions.ValidateInstallationAsync(versionId, cancellationToken).ConfigureAwait(false);
            if (!validation.IsComplete)
            {
                _logger.Warning($"Minecraft {versionId} installed with {validation.Summary}.", "Install");
            }

            _logger.Info($"Minecraft {versionId} installed ({files.Count} files, {Format.Bytes(totalBytes)}).", "Install");
            status?.Report(Loc.T("Install.Ready"));
            return new MinecraftInstallResult(versionId, resolved.JarId, false, files.Count, totalBytes);
        }
        finally
        {
            _installGate.Release();
        }
    }

    public async Task<LoaderInstallResult> InstallLoaderAsync(Installation installation, string loaderVersion,
        IProgress<string>? status = null, CancellationToken cancellationToken = default)
    {
        if (installation.Loader == ModLoaderType.Vanilla)
            throw new InvalidOperationException(Loc.T("Install.NoLoader"));

        status?.Report(Loc.F("Install.PreparingMinecraft", installation.MinecraftVersion));
        await InstallVanillaAsync(installation.MinecraftVersion, false, status, cancellationToken).ConfigureAwait(false);

        return installation.Loader switch
        {
            ModLoaderType.Fabric => await InstallMetaLoaderAsync(installation, loaderVersion, "fabric", status, cancellationToken)
                .ConfigureAwait(false),
            ModLoaderType.Quilt => await InstallMetaLoaderAsync(installation, loaderVersion, "quilt", status, cancellationToken)
                .ConfigureAwait(false),
            ModLoaderType.Forge => await InstallForgeAsync(installation, loaderVersion, status, cancellationToken).ConfigureAwait(false),
            ModLoaderType.NeoForge => await InstallNeoForgeAsync(installation, loaderVersion, status, cancellationToken).ConfigureAwait(false),
            _ => throw new NotSupportedException(Loc.F("Install.UnsupportedLoader", installation.Loader))
        };
    }

    private async Task<LoaderInstallResult> InstallMetaLoaderAsync(Installation installation, string loaderVersion, string family,
        IProgress<string>? status, CancellationToken cancellationToken)
    {
        var mc = installation.MinecraftVersion;
        var url = family == "fabric"
            ? $"https://meta.fabricmc.net/v2/versions/loader/{Uri.EscapeDataString(mc)}/{Uri.EscapeDataString(loaderVersion)}/profile/json"
            : $"https://meta.quiltmc.org/v3/versions/loader/{Uri.EscapeDataString(mc)}/{Uri.EscapeDataString(loaderVersion)}/profile/json";

        status?.Report(Loc.F("Install.FetchingProfile", installation.Loader.DisplayName()));
        var json = await _http.GetStringAsync(url, TimeSpan.FromDays(1), cancellationToken).ConfigureAwait(false);
        var profile = System.Text.Json.JsonSerializer.Deserialize<MinecraftVersion>(json, _http.JsonOptions)
                      ?? throw new InvalidDataException(Loc.F("Install.ProfileEmpty", installation.Loader.DisplayName()));
        if (string.IsNullOrWhiteSpace(profile.Id))
            throw new InvalidDataException(Loc.F("Install.ProfileNoId", installation.Loader.DisplayName()));
        if (!string.Equals(profile.InheritsFrom, mc, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Loc.F("Install.ProfileWrongBase", installation.Loader.DisplayName(),
                profile.InheritsFrom, mc));

        await _versions.SaveVersionDocumentAsync(profile, json, cancellationToken).ConfigureAwait(false);

        status?.Report(Loc.T("Install.DownloadingLibraries"));
        var resolved = await _versions.ResolveAsync(profile.Id, cancellationToken: cancellationToken).ConfigureAwait(false);
        var files = new List<DownloadFileRequest>();
        foreach (var library in resolved.ClasspathLibraries.Concat(resolved.NativeLibraries))
        {
            var path = library.GetPath(_versions.LibrariesDirectory);
            var info = new FileInfo(path);
            if (info.Exists && (library.Size is null || info.Length == library.Size))
                continue;
            files.Add(new DownloadFileRequest(library.Url, path, library.Sha1, library.Size));
        }

        if (files.Count > 0)
        {
            await _downloads.RunBatchAsync($"{installation.Loader.DisplayName()} {loaderVersion}", DownloadCategory.ModLoader, files,
                $"loader:{profile.Id}", cancellationToken).ConfigureAwait(false);
        }

        await ExtractNativesAsync(resolved, cancellationToken).ConfigureAwait(false);
        var validation = await _versions.ValidateInstallationAsync(profile.Id, cancellationToken).ConfigureAwait(false);
        status?.Report(Loc.T(validation.IsComplete ? "Install.LoaderInstalled" : "Install.LoaderWarnings"));
        _logger.Info($"{installation.Loader.DisplayName()} {loaderVersion} installed as {profile.Id}.", "Install");
        return new LoaderInstallResult(profile.Id, loaderVersion, false,
            validation.IsComplete ? null : validation.Summary);
    }

    private async Task<LoaderInstallResult> InstallForgeAsync(Installation installation, string forgeVersion,
        IProgress<string>? status, CancellationToken cancellationToken)
    {
        var mc = installation.MinecraftVersion;
        var fullVersion = forgeVersion.StartsWith(mc + "-", StringComparison.Ordinal) ? forgeVersion : $"{mc}-{forgeVersion}";
        var url = $"{ForgeMaven}/{Uri.EscapeDataString(fullVersion)}/forge-{Uri.EscapeDataString(fullVersion)}-installer.jar";
        var preferred = await FindInstallerJavaAsync(installation, status, cancellationToken).ConfigureAwait(false);
        var versionId = await RunInstallerAsync(installation.Loader, url, preferred, installation, forceDirectoryName: null,
            status, cancellationToken).ConfigureAwait(false);
        await ExtractNativesForVersionAsync(versionId, status, cancellationToken).ConfigureAwait(false);
        return new LoaderInstallResult(versionId, forgeVersion, false);
    }

    private async Task<LoaderInstallResult> InstallNeoForgeAsync(Installation installation, string neoVersion,
        IProgress<string>? status, CancellationToken cancellationToken)
    {
        var url = $"{NeoForgeMaven}/{Uri.EscapeDataString(neoVersion)}/neoforge-{Uri.EscapeDataString(neoVersion)}-installer.jar";
        var preferred = await FindInstallerJavaAsync(installation, status, cancellationToken).ConfigureAwait(false);
        var versionId = await RunInstallerAsync(installation.Loader, url, preferred, installation,
            forceDirectoryName: $"neoforge-{neoVersion}", status, cancellationToken).ConfigureAwait(false);
        await ExtractNativesForVersionAsync(versionId, status, cancellationToken).ConfigureAwait(false);
        return new LoaderInstallResult(versionId, neoVersion, false);
    }

    private async Task<JavaRuntime?> FindInstallerJavaAsync(Installation installation, IProgress<string>? status,
        CancellationToken cancellationToken)
    {
        status?.Report(Loc.T("Install.LocatingJava"));
        var resolved = await _versions.ResolveAsync(installation.MinecraftVersion, cancellationToken: cancellationToken).ConfigureAwait(false);
        var requirement = _java.GetRequirement(resolved, installation.MinecraftVersion);
        var runtime = await _java.FindCompatibleAsync(requirement.MajorVersion, installation.JavaPath, cancellationToken).ConfigureAwait(false);
        var compatibility = _java.Validate(runtime, requirement);
        if (!compatibility.IsCompatible)
            throw new InvalidOperationException(compatibility.Error);
        return runtime;
    }

    private async Task<string> RunInstallerAsync(ModLoaderType loader, string installerUrl, JavaRuntime? java,
        Installation installation, string? forceDirectoryName, IProgress<string>? status, CancellationToken cancellationToken)
    {
        var installerName = Path.GetFileName(new Uri(installerUrl).AbsolutePath);
        var installerDirectory = Path.Combine(_settings.DownloadDirectory, "installers");
        Directory.CreateDirectory(installerDirectory);
        var installerPath = Path.Combine(installerDirectory, installerName);

        string? sha1 = null;
        try
        {
            var body = await _http.GetStringAsync(installerUrl + ".sha1", TimeSpan.FromDays(30), cancellationToken)
                .ConfigureAwait(false);
            sha1 = body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (sha1 is { Length: > 40 }) sha1 = sha1[..40];
        }
        catch (Exception ex)
        {
            _logger.Warning($"No SHA-1 published for {installerName}: {ex.Message}", "Install");
        }

        var existingDirectory = forceDirectoryName is not null
            ? _versions.GetVersionDirectory(forceDirectoryName)
            : null;
        if (existingDirectory is not null && File.Exists(Path.Combine(existingDirectory, forceDirectoryName + ".json")))
        {
            status?.Report(Loc.T("Install.AlreadyLoader"));
            return forceDirectoryName!;
        }

        status?.Report(Loc.F("Install.DownloadingInstaller", loader.DisplayName()));
        await _downloads.RunBatchAsync($"{loader.DisplayName()} installer", DownloadCategory.ModLoader,
            new[] { new DownloadFileRequest(installerUrl, installerPath, sha1) }, $"installer:{installerName}",
            cancellationToken).ConfigureAwait(false);

        if (java is null)
            throw new InvalidOperationException(Loc.T("Install.JavaRequired"));

        await _versions.EnsureLauncherProfilesAsync(cancellationToken).ConfigureAwait(false);
        var before = SnapshotVersionDirectories();

        var startInfo = new ProcessStartInfo
        {
            FileName = java.ExecutablePath,
            WorkingDirectory = _versions.MinecraftRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        startInfo.ArgumentList.Add("-jar");
        startInfo.ArgumentList.Add(installerPath);
        startInfo.ArgumentList.Add("--installClient");
        startInfo.ArgumentList.Add(_versions.MinecraftRoot);

        status?.Report(Loc.F("Install.InstallerRunning", loader.DisplayName()));
        var output = new StringBuilder();
        var tail = new Queue<string>();
        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => Capture(e.Data);
        process.ErrorDataReceived += (_, e) => Capture(e.Data);

        void Capture(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            lock (tail)
            {
                output.AppendLine(line);
                tail.Enqueue(line);
                while (tail.Count > 14) tail.Dequeue();
            }
            status?.Report(line.Length > 140 ? line[..140] + "…" : line);
        }

        if (!process.Start())
            throw new InvalidOperationException(Loc.T("Install.InstallerStartFailed"));
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(true); } catch { }
            throw;
        }

        if (process.ExitCode != 0)
        {
            var detail = string.Join("\n", tail);
            _logger.Error($"Installer exited with {process.ExitCode}:\n{output}", null, "Install");
            throw new InvalidOperationException(
                Loc.F("Install.InstallerFailed", loader.DisplayName(), process.ExitCode, detail));
        }

        var installed = FindInstalledLoaderVersion(before, installation, loader, forceDirectoryName);
        if (installed is null)
            throw new InvalidOperationException(
                Loc.F("Install.InstallerNoProfile", loader.DisplayName()));

        var validation = await _versions.ValidateInstallationAsync(installed, cancellationToken).ConfigureAwait(false);
        if (!validation.IsComplete)
            _logger.Warning($"{loader.DisplayName()} {installed} has missing files: {validation.Summary}", "Install");

        await _versions.EnsureLauncherProfilesAsync(cancellationToken).ConfigureAwait(false);
        status?.Report(Loc.F("Install.LoaderReady", loader.DisplayName()));
        _logger.Info($"{loader.DisplayName()} installed as {installed}.", "Install");
        return installed;
    }

    private Dictionary<string, DateTime> SnapshotVersionDirectories()
    {
        var result = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(_versions.VersionsDirectory))
            return result;
        foreach (var directory in Directory.EnumerateDirectories(_versions.VersionsDirectory))
        {
            var name = Path.GetFileName(directory);
            var json = Path.Combine(directory, name + ".json");
            if (File.Exists(json))
                result[name] = File.GetLastWriteTimeUtc(json);
        }
        return result;
    }

    private string? FindInstalledLoaderVersion(Dictionary<string, DateTime> before, Installation installation,
        ModLoaderType loader, string? forceDirectoryName)
    {
        if (forceDirectoryName is not null)
        {
            var forcedPath = Path.Combine(_versions.GetVersionDirectory(forceDirectoryName), forceDirectoryName + ".json");
            if (File.Exists(forcedPath)) return forceDirectoryName;
        }

        var candidates = new List<string>();
        foreach (var directory in Directory.EnumerateDirectories(_versions.VersionsDirectory))
        {
            var id = Path.GetFileName(directory);
            var jsonPath = Path.Combine(directory, id + ".json");
            if (!File.Exists(jsonPath)) continue;
            if (before.TryGetValue(id, out var stamp) && stamp == File.GetLastWriteTimeUtc(jsonPath))
                continue;
            candidates.Add(id);
        }

        if (candidates.Count == 0)
        {
            foreach (var directory in Directory.EnumerateDirectories(_versions.VersionsDirectory))
            {
                var id = Path.GetFileName(directory);
                var jsonPath = Path.Combine(directory, id + ".json");
                if (!File.Exists(jsonPath)) continue;
                try
                {
                    var raw = File.ReadAllText(jsonPath);
                    if (raw.Contains("\"inheritsFrom\"", StringComparison.OrdinalIgnoreCase) &&
                        raw.Contains(installation.MinecraftVersion, StringComparison.OrdinalIgnoreCase) &&
                        id.Contains(loader == ModLoaderType.NeoForge ? "neoforge" : "forge", StringComparison.OrdinalIgnoreCase))
                        candidates.Add(id);
                }
                catch { }
            }
        }

        var loaderWord = loader == ModLoaderType.NeoForge ? "neoforge" : "forge";
        return candidates
            .OrderByDescending(id => id.Contains(loaderWord, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(id => File.GetLastWriteTimeUtc(Path.Combine(_versions.VersionsDirectory, id, id + ".json")))
            .FirstOrDefault();
    }

    private async Task ExtractNativesForVersionAsync(string versionId, IProgress<string>? status, CancellationToken cancellationToken)
    {
        status?.Report("Extracting native libraries…");
        var resolved = await _versions.ResolveAsync(versionId, cancellationToken: cancellationToken).ConfigureAwait(false);
        await ExtractNativesAsync(resolved, cancellationToken).ConfigureAwait(false);
    }

    private async Task ExtractNativesAsync(ResolvedMinecraftVersion version, CancellationToken cancellationToken)
    {
        ExtractNativesToDirectory(version, _versions.LibrariesDirectory, _versions.GetNativesDirectory(version.Id), _logger, cancellationToken);
        await Task.CompletedTask;
    }

    internal static void ExtractNativesToDirectory(ResolvedMinecraftVersion version, string librariesDirectory,
        string nativesDirectory, IAppLogger? logger = null, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(nativesDirectory);
        if (version.NativeLibraries.Count == 0)
            return;

        foreach (var library in version.NativeLibraries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var archive = library.GetPath(librariesDirectory);
            if (!File.Exists(archive))
            {
                logger?.Warning($"Native archive is missing: {archive}", "Install");
                continue;
            }

            try
            {
                using var zip = ZipFile.OpenRead(archive);
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var normalized = entry.FullName.Replace('\\', '/');
                    var relative = normalized.Replace('/', Path.DirectorySeparatorChar);
                    if (relative.StartsWith("META-INF" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                        (relative.StartsWith("META-INF", StringComparison.OrdinalIgnoreCase) && relative.Length == 8))
                        continue;
                    if (library.Extract?.Exclude is { } excludes &&
                        excludes.Any(prefix => relative.StartsWith(prefix.Replace('/', Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)))
                        continue;

                    var destination = Path.GetFullPath(Path.Combine(nativesDirectory, relative));
                    if (!destination.StartsWith(Path.GetFullPath(nativesDirectory), StringComparison.OrdinalIgnoreCase))
                        continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    entry.ExtractToFile(destination, true);

                    // LWJGL 3.3+ packages DLLs/SOs under `<os>/<arch>/org/lwjgl/...`; flatten
                    // binaries matching the host OS/architecture so `-Djava.library.path` finds them.
                    if (IsMatchingFlatNativeBinary(normalized, out var flatName))
                    {
                        var flatDestination = Path.GetFullPath(Path.Combine(nativesDirectory, flatName));
                        if (flatDestination.StartsWith(Path.GetFullPath(nativesDirectory), StringComparison.OrdinalIgnoreCase))
                            entry.ExtractToFile(flatDestination, true);
                    }
                }
            }
            catch (Exception ex)
            {
                logger?.Warning($"Could not extract natives from {archive}: {ex.Message}", "Install");
            }
        }
    }

    private static bool IsMatchingFlatNativeBinary(string normalizedEntryPath, out string flatName)
    {
        flatName = string.Empty;
        var extension = Path.GetExtension(normalizedEntryPath);
        if (!extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".so", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".dylib", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".jnilib", StringComparison.OrdinalIgnoreCase))
            return false;

        var osPrefix = OperatingSystem.IsWindows() ? "windows/"
            : OperatingSystem.IsMacOS() ? "macos/"
            : "linux/";
        var archPrefix = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture switch
        {
            System.Runtime.InteropServices.Architecture.Arm64 => "arm64/",
            System.Runtime.InteropServices.Architecture.X86 => "x86/",
            _ => "x64/"
        };

        var hasOsPrefix = normalizedEntryPath.StartsWith("windows/", StringComparison.OrdinalIgnoreCase) ||
                          normalizedEntryPath.StartsWith("linux/", StringComparison.OrdinalIgnoreCase) ||
                          normalizedEntryPath.StartsWith("macos/", StringComparison.OrdinalIgnoreCase);
        if (hasOsPrefix && !normalizedEntryPath.StartsWith(osPrefix + archPrefix, StringComparison.OrdinalIgnoreCase))
            return false;

        flatName = Path.GetFileName(normalizedEntryPath);
        return !string.IsNullOrWhiteSpace(flatName);
    }

    private async Task PrepareVirtualAssetsAsync(AssetIndex index, string? indexId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(indexId) || (!index.Virtual && !index.MapToResources))
            return;

        var virtualRoot = index.MapToResources
            ? _versions.GetResourcesAssetsPath()
            : _versions.GetVirtualAssetsPath(indexId);
        Directory.CreateDirectory(virtualRoot);

        foreach (var (name, asset) in index.Objects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = _versions.GetAssetObjectPath(asset.Hash);
            if (!File.Exists(source)) continue;
            var destination = Path.GetFullPath(Path.Combine(virtualRoot, name.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(Path.GetFullPath(virtualRoot), StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                var info = new FileInfo(source);
                if (File.Exists(destination) && new FileInfo(destination).Length == info.Length)
                    continue;
                File.Copy(source, destination, true);
            }
            catch (Exception ex)
            {
                _logger.Warning($"Could not map legacy asset {name}: {ex.Message}", "Install");
            }
        }

        await Task.CompletedTask;
    }
}
