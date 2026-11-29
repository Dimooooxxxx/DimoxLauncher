using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Utilities;

namespace DimoxLauncher.Services.Minecraft;

/// <summary>Reads Minecraft world metadata from level.dat without modifying the world.</summary>
public sealed class WorldService
{
    private readonly IAppLogger _logger;

    public WorldService(IAppLogger logger) => _logger = logger;

    public Task<List<WorldInfo>> GetWorldsAsync(Installation installation, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var saves = Path.Combine(installation.GameDirectory, "saves");
            var result = new List<WorldInfo>();
            if (!Directory.Exists(saves)) return result;

            foreach (var directory in Directory.EnumerateDirectories(saves))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var levelDat = Path.Combine(directory, "level.dat");
                if (!File.Exists(levelDat)) continue;

                var name = Path.GetFileName(directory);
                var lastPlayed = Directory.GetLastWriteTimeUtc(directory);
                var version = string.Empty;
                try
                {
                    var root = NbtFile.Read(levelDat);
                    var data = root.GetCompound("Data") ?? root;
                    name = data.GetString("LevelName") ?? name;
                    if (data.GetLong("LastPlayed") is { } played && played > 0)
                    {
                        try { lastPlayed = DateTimeOffset.FromUnixTimeMilliseconds(played).UtcDateTime; }
                        catch { }
                    }

                    var versionCompound = data.GetCompound("Version");
                    version = versionCompound?.GetString("Name") ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(version) && data.GetInt("DataVersion") is { } dataVersion)
                        version = Loc.F("Worlds.DataVersion", dataVersion);
                }
                catch (Exception ex)
                {
                    _logger.Warning($"Could not read level.dat in {directory}: {ex.Message}", "Worlds");
                }

                var icon = Path.Combine(directory, "icon.png");
                result.Add(new WorldInfo
                {
                    FolderPath = directory,
                    Name = name,
                    IconPath = File.Exists(icon) ? icon : null,
                    LastModifiedUtc = lastPlayed,
                    VersionLabel = version,
                    SizeBytes = EstimateSize(directory, cancellationToken)
                });
            }

            return result
                .OrderByDescending(world => world.LastModifiedUtc)
                .ToList();
        }, cancellationToken);
    }

    public Task DeleteAsync(WorldInfo world, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var full = Path.GetFullPath(world.FolderPath);
            if (!Directory.Exists(full))
                throw new DirectoryNotFoundException(Loc.T("Worlds.Error.Missing"));
            Directory.Delete(full, true);
            _logger.Info($"Deleted world '{world.Name}' at {full}.", "Worlds");
        }, cancellationToken);
    }

    private static long EstimateSize(string directory, CancellationToken cancellationToken)
    {
        long total = 0;
        try
        {
            foreach (var path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try { total += new FileInfo(path).Length; } catch { }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
        return total;
    }
}

/// <summary>Lists and removes screenshots from an installation's screenshots folder.</summary>
public sealed class ScreenshotService
{
    private readonly IAppLogger _logger;

    public ScreenshotService(IAppLogger logger) => _logger = logger;

    public Task<List<ScreenshotInfo>> GetScreenshotsAsync(Installation installation, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var directory = Path.Combine(installation.GameDirectory, "screenshots");
            var result = new List<ScreenshotInfo>();
            if (!Directory.Exists(directory)) return result;

            foreach (var path in Directory.EnumerateFiles(directory)
                         .Where(path => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                                        path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                                        path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var info = new FileInfo(path);
                    result.Add(new ScreenshotInfo
                    {
                        Path = path,
                        CreatedUtc = info.LastWriteTimeUtc,
                        SizeBytes = info.Length
                    });
                }
                catch (Exception ex)
                {
                    _logger.Debug($"Could not inspect screenshot {path}: {ex.Message}", "Screenshots");
                }
            }

            return result.OrderByDescending(item => item.CreatedUtc).ToList();
        }, cancellationToken);
    }

    public Task DeleteAsync(ScreenshotInfo screenshot, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            if (!File.Exists(screenshot.Path))
                throw new FileNotFoundException(Loc.T("Screenshots.Error.Missing"), screenshot.Path);
            File.Delete(screenshot.Path);
            _logger.Info($"Deleted screenshot {screenshot.Path}.", "Screenshots");
        }, cancellationToken);
    }
}
