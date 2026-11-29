using System.Text.Json;
using System.Text.Json.Serialization;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;

namespace DimoxLauncher.Services.Content;

/// <summary>
/// Persistent metadata for one installation's mods, resource packs and shader packs.
/// All files live in the instance folder; Modrinth entries retain project/version IDs so
/// they can be re-installed and exported in .dimox archives.
/// </summary>
public sealed class ContentIndexService
{
    public const string IndexFileName = "dimox-content.json";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IAppLogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ContentIndexService(IAppLogger logger) => _logger = logger;

    public static string FolderFor(ContentType type) => type switch
    {
        ContentType.Mod => "mods",
        ContentType.ResourcePack => "resourcepacks",
        ContentType.ShaderPack => "shaderpacks",
        _ => "mods"
    };

    public static string ExtensionFor(ContentType type) => type == ContentType.Mod ? ".jar" : ".zip";

    public string GetIndexPath(Installation installation) =>
        Path.Combine(installation.GameDirectory, IndexFileName);

    public string GetContentDirectory(Installation installation, ContentType type) =>
        Path.Combine(installation.GameDirectory, FolderFor(type));

    public async Task<List<ContentIndexEntry>> LoadAsync(Installation installation, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await LoadCoreAsync(installation, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(Installation installation, IEnumerable<ContentIndexEntry> entries,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SaveCoreAsync(installation, entries, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task SaveCoreAsync(Installation installation, IEnumerable<ContentIndexEntry> entries,
        CancellationToken cancellationToken)
    {
        var document = new ContentIndexDocument { Items = entries.ToList() };
        await WriteDocumentAsync(installation, document, cancellationToken).ConfigureAwait(false);
    }

    public async Task AddAsync(Installation installation, ContentIndexEntry entry, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var document = await ReadDocumentAsync(installation, cancellationToken).ConfigureAwait(false);
            var existing = document.Items.FirstOrDefault(item => item.Id == entry.Id);
            if (existing is not null)
                document.Items.Remove(existing);
            document.Items.Add(entry);
            await WriteDocumentAsync(installation, document, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ToggleAsync(Installation installation, ContentIndexEntry entry, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var document = await ReconcileCoreAsync(installation, cancellationToken).ConfigureAwait(false);
            var target = document.Items.FirstOrDefault(item => item.Id == entry.Id);
            if (target is null)
                throw new InvalidOperationException(Loc.T("Content.Error.MissingEntry"));

            if (!target.Enabled && ContentPolicyService.IsBlockedForLoader(installation.Loader, target.Type))
                throw new InvalidOperationException(Loc.T("Content.Error.VanillaBlocked"));

            // Always resolve the base file name; the disabled copy is the same path with
            // the .disabled suffix. Using target.Enabled here produced .disabled.disabled
            // when re-enabling a file.
            var active = GetFilePath(installation, target, true);
            var inactive = active + ".disabled";
            if (target.Enabled)
            {
                if (!File.Exists(active) && !Directory.Exists(active))
                    throw new FileNotFoundException(Loc.T("Content.Error.MissingFile"), active);
                if (File.Exists(active)) File.Move(active, inactive, true);
                else Directory.Move(active, inactive);
                target.Enabled = false;
            }
            else
            {
                if (!File.Exists(inactive) && !Directory.Exists(inactive))
                    throw new FileNotFoundException(Loc.T("Content.Error.MissingFile"), inactive);
                if (File.Exists(inactive)) File.Move(inactive, active, true);
                else Directory.Move(inactive, active);
                target.Enabled = true;
            }

            entry.Enabled = target.Enabled;
            await WriteDocumentAsync(installation, document, cancellationToken).ConfigureAwait(false);
            _logger.Info($"Content '{target.FileName}' is now {(target.Enabled ? "enabled" : "disabled")}.", "Content");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RemoveAsync(Installation installation, ContentIndexEntry entry, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var document = await ReconcileCoreAsync(installation, cancellationToken).ConfigureAwait(false);
            var target = document.Items.FirstOrDefault(item => item.Id == entry.Id);
            var active = GetFilePath(installation, entry, true);
            var inactive = active + ".disabled";
            TryDelete(active);
            TryDelete(inactive);
            if (target is not null)
                document.Items.Remove(target);
            await WriteDocumentAsync(installation, document, cancellationToken).ConfigureAwait(false);
            _logger.Info($"Removed content '{entry.FileName}'.", "Content");
        }
        finally
        {
            _gate.Release();
        }
    }

    public string GetFilePath(Installation installation, ContentIndexEntry entry, bool active)
    {
        var path = Path.Combine(GetContentDirectory(installation, entry.Type), entry.FileName);
        return active ? path : path + ".disabled";
    }

    /// <summary>Returns Modrinth entries and local-only names for archive manifests.</summary>
    public async Task<(List<ContentIndexEntry> Modrinth, List<string> Local)> GetExportContentAsync(
        Installation installation, CancellationToken cancellationToken = default)
    {
        var entries = await LoadAsync(installation, cancellationToken).ConfigureAwait(false);
        var modrinth = entries.Where(entry => entry.Source == ContentSource.Modrinth).ToList();
        var local = entries.Where(entry => entry.Source == ContentSource.Local)
            .Select(entry => $"{FolderFor(entry.Type)}/{entry.FileName}").ToList();
        return (modrinth, local);
    }

    private async Task<List<ContentIndexEntry>> LoadCoreAsync(Installation installation, CancellationToken cancellationToken)
    {
        var document = await ReconcileCoreAsync(installation, cancellationToken).ConfigureAwait(false);
        return document.Items;
    }

    private async Task<ContentIndexDocument> ReconcileCoreAsync(Installation installation,
        CancellationToken cancellationToken)
    {
        var document = await ReadDocumentAsync(installation, cancellationToken).ConfigureAwait(false);
        var changed = false;
        foreach (var type in Enum.GetValues<ContentType>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = GetContentDirectory(installation, type);
            var actual = ScanFiles(directory);
            foreach (var entry in document.Items.Where(item => item.Type == type).ToList())
            {
                entry.FileName = Path.GetFileName(entry.FileName);
                if (actual.TryGetValue(entry.FileName, out var enabled))
                {
                    if (entry.Enabled != enabled)
                    {
                        entry.Enabled = enabled;
                        changed = true;
                    }
                    continue;
                }

                document.Items.Remove(entry);
                changed = true;
            }

            foreach (var (fileName, enabled) in actual)
            {
                if (document.Items.Any(item => item.Type == type &&
                                               item.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase)))
                    continue;
                document.Items.Add(new ContentIndexEntry
                {
                    Type = type,
                    Source = ContentSource.Local,
                    FileName = fileName,
                    Enabled = enabled,
                    Title = Path.GetFileNameWithoutExtension(fileName)
                });
                changed = true;
            }
        }

        if (changed)
            await WriteDocumentAsync(installation, document, cancellationToken).ConfigureAwait(false);
        return document;
    }

    private static Dictionary<string, bool> ScanFiles(string directory)
    {
        var result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(directory)) return result;

        foreach (var path in Directory.EnumerateFileSystemEntries(directory))
        {
            var name = Path.GetFileName(path);
            if (name.StartsWith('.')) continue;
            var disabled = name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
            var baseName = disabled ? name[..^".disabled".Length] : name;
            if (!IsSupportedContentFile(baseName)) continue;
            result[baseName] = !disabled;
        }
        return result;
    }

    private static bool IsSupportedContentFile(string name)
    {
        var extension = Path.GetExtension(name);
        return extension.Equals(".jar", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".zip", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<ContentIndexDocument> ReadDocumentAsync(Installation installation, CancellationToken cancellationToken)
    {
        var path = GetIndexPath(installation);
        try
        {
            if (!File.Exists(path)) return new ContentIndexDocument();
            var json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize<ContentIndexDocument>(json, JsonOptions) ?? new ContentIndexDocument();
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not read {path}: {ex.Message}", "Content");
            return new ContentIndexDocument();
        }
    }

    private async Task WriteDocumentAsync(Installation installation, ContentIndexDocument document,
        CancellationToken cancellationToken)
    {
        try
        {
            Directory.CreateDirectory(installation.GameDirectory);
            var json = JsonSerializer.Serialize(document, JsonOptions);
            await File.WriteAllTextAsync(GetIndexPath(installation), json, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error("Could not save the content index.", ex, "Content");
            throw;
        }
    }

    private void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            else if (Directory.Exists(path)) Directory.Delete(path, true);
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not delete {path}: {ex.Message}", "Content");
            throw;
        }
    }
}
