using DimoxLauncher.Localization;
using DimoxLauncher.Models;

namespace DimoxLauncher.Services.Content;

/// <summary>Compatibility snapshot for one content file, used by the loader policy.</summary>
public sealed record ContentEvaluation(ContentIndexEntry Entry, IReadOnlyList<ContentIssue> Issues, bool IsCompatible)
{
    public ContentIssue? PrimaryIssue => Issues.FirstOrDefault(issue => issue.IsError) ?? Issues.FirstOrDefault();
    public string? PrimaryReason => PrimaryIssue?.Title;
}

/// <summary>
/// Validates the installed content of an instance against its Minecraft version and mod
/// loader: required dependencies, loader prefixes, game versions and shader prerequisites.
/// The report is read-only; nothing is deleted or changed automatically.
/// </summary>
public sealed class ModCompatibilityService
{
    private readonly ContentIndexService _index;
    private readonly ContentManagerService _content;
    private readonly IAppLogger _logger;

    public ModCompatibilityService(ContentIndexService index, ContentManagerService content, IAppLogger logger)
    {
        _index = index;
        _content = content;
        _logger = logger;
    }

    public async Task<CompatibilityReport> CheckAsync(Installation installation,
        CancellationToken cancellationToken = default)
    {
        var issues = new List<ContentIssue>();
        if (string.IsNullOrWhiteSpace(installation.MinecraftVersion))
        {
            issues.Add(new ContentIssue
            {
                Kind = ContentIssueKind.Error,
                Title = Loc.T("Compatibility.Error.NoVersion.Title"),
                Detail = Loc.T("Compatibility.Error.NoVersion.Detail")
            });
            return new CompatibilityReport(issues);
        }

        List<ContentIndexEntry> entries;
        try
        {
            entries = await _index.LoadAsync(installation, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not read the content index for {installation.Name}: {ex.Message}", "Compatibility");
            issues.Add(new ContentIssue
            {
                Kind = ContentIssueKind.Warning,
                Title = Loc.T("Compatibility.Warning.Index.Title"),
                Detail = Loc.T("Compatibility.Warning.Index.Detail")
            });
            return new CompatibilityReport(issues);
        }

        var mods = entries.Where(entry => entry.Type == ContentType.Mod && entry.Enabled).ToList();
        if (mods.Count > 0 && installation.Loader == ModLoaderType.Vanilla)
        {
            issues.Add(new ContentIssue
            {
                Kind = ContentIssueKind.Error,
                Title = Loc.T("Compatibility.Error.VanillaMods.Title"),
                Detail = Loc.F("Compatibility.Error.VanillaMods.Detail", mods.Count)
            });
        }

        var localMetadata = new Dictionary<string, LocalModMetadata?>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = _index.GetFilePath(installation, mod, true);
            var metadata = await _content.ReadLocalMetadataAsync(path, cancellationToken).ConfigureAwait(false);
            localMetadata[mod.FileName] = metadata;

            if (mod.Source == ContentSource.Modrinth)
            {
                CheckModrinthMod(installation, mod, mods, issues);
                continue;
            }

            CheckLocalMod(installation, mod, metadata, mods, issues);
        }

        CheckModBreaks(mods, localMetadata, issues);
        CheckShaderSupport(installation, entries, issues);
        return new CompatibilityReport(issues);
    }

    /// <summary>
    /// Evaluates a single entry without changing it. Used when deciding which disabled
    /// files may be re-enabled after switching away from Vanilla.
    /// </summary>
    public async Task<ContentEvaluation> EvaluateAsync(Installation installation, ContentIndexEntry entry,
        IReadOnlyList<ContentIndexEntry>? allEntries = null, CancellationToken cancellationToken = default)
    {
        var issues = new List<ContentIssue>();
        if (installation.Loader == ModLoaderType.Vanilla)
        {
            if (entry.Type == ContentType.Mod)
            {
                issues.Add(new ContentIssue
                {
                    Kind = ContentIssueKind.Error,
                    Title = Loc.T("Compatibility.Error.VanillaMods.Title"),
                    Detail = Loc.T("Compatibility.Error.VanillaMods.SingleDetail")
                });
                return new ContentEvaluation(entry, issues, false);
            }

            if (entry.Type == ContentType.ShaderPack)
            {
                issues.Add(new ContentIssue
                {
                    Kind = ContentIssueKind.Error,
                    Title = Loc.T("Compatibility.Error.VanillaShaders.Title"),
                    Detail = Loc.T("Compatibility.Error.VanillaShaders.Detail")
                });
                return new ContentEvaluation(entry, issues, false);
            }
        }

        var entries = allEntries ?? await _index.LoadAsync(installation, cancellationToken).ConfigureAwait(false);
        var mods = entries.Where(item => item.Type == ContentType.Mod).ToList();
        var shaderDependencyMissing = false;

        switch (entry.Type)
        {
            case ContentType.Mod when entry.Source == ContentSource.Modrinth:
                CheckModrinthMod(installation, entry, mods, issues);
                break;
            case ContentType.Mod:
            {
                var path = _index.GetFilePath(installation, entry, entry.Enabled);
                var metadata = await _content.ReadLocalMetadataAsync(path, cancellationToken).ConfigureAwait(false);
                if (metadata is null)
                {
                    issues.Add(new ContentIssue
                    {
                        Kind = ContentIssueKind.Warning,
                        Title = Loc.F("Compatibility.Warning.LocalUnreadable.Title", ModTitle(entry)),
                        Detail = Loc.T("Compatibility.Warning.LocalUnreadable.Detail")
                    });
                    return new ContentEvaluation(entry, issues, false);
                }

                CheckLocalMod(installation, entry, metadata, mods, issues);
                break;
            }
            case ContentType.ShaderPack:
            {
                var hasShaderMod = entries.Any(item => item.Type == ContentType.Mod && item.Enabled &&
                    (Contains(item.Title, "iris") || Contains(item.FileName, "iris") ||
                     Contains(item.Title, "oculus") || Contains(item.FileName, "oculus")));
                if (!hasShaderMod)
                {
                    shaderDependencyMissing = true;
                    issues.Add(new ContentIssue
                    {
                        Kind = ContentIssueKind.Warning,
                        Title = Loc.T("Compatibility.Warning.ShaderMissing.Title"),
                        Detail = Loc.T(installation.Loader == ModLoaderType.Forge
                            ? "Compatibility.Warning.ShaderMissing.Forge"
                            : "Compatibility.Warning.ShaderMissing.Fabric")
                    });
                }

                break;
            }
        }

        var compatible = entry.Type switch
        {
            ContentType.Mod => !issues.Any(issue => issue.IsError),
            ContentType.ShaderPack => !issues.Any(issue => issue.IsError) && !shaderDependencyMissing,
            _ => true
        };
        return new ContentEvaluation(entry, issues, compatible);
    }

    private static void CheckModrinthMod(Installation installation, ContentIndexEntry mod,
        IReadOnlyList<ContentIndexEntry> mods, List<ContentIssue> issues)
    {
        if (!string.IsNullOrWhiteSpace(mod.Loader) &&
            !ModrinthClient.IsLoaderCompatible(mod.Loader, installation.Loader))
        {
            issues.Add(new ContentIssue
            {
                Kind = ContentIssueKind.Error,
                Title = Loc.F("Compatibility.Error.LoaderMismatch.Title", ModTitle(mod)),
                Detail = Loc.F("Compatibility.Error.LoaderMismatch.Detail",
                    ModTitle(mod), mod.Loader, installation.Loader.DisplayName()),
                ProjectId = mod.ProjectId
            });
        }

        if (!string.IsNullOrWhiteSpace(mod.GameVersion) &&
            !mod.GameVersion.Equals(installation.MinecraftVersion, StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new ContentIssue
            {
                Kind = ContentIssueKind.Warning,
                Title = Loc.F("Compatibility.Warning.VersionMismatch.Title", ModTitle(mod)),
                Detail = Loc.F("Compatibility.Warning.VersionMismatch.Detail",
                    ModTitle(mod), mod.GameVersion, installation.MinecraftVersion),
                ProjectId = mod.ProjectId
            });
        }

        foreach (var dependency in mod.Dependencies)
        {
            if (mods.Any(item => string.Equals(item.ProjectId, dependency, StringComparison.OrdinalIgnoreCase)))
                continue;
            issues.Add(new ContentIssue
            {
                Kind = ContentIssueKind.Warning,
                Title = Loc.F("Compatibility.Warning.MissingDependency.Title", ModTitle(mod)),
                Detail = Loc.F("Compatibility.Warning.MissingDependency.Detail", ModTitle(mod), dependency),
                ProjectId = dependency
            });
        }
    }

    private static void CheckLocalMod(Installation installation, ContentIndexEntry mod, LocalModMetadata? metadata,
        IReadOnlyList<ContentIndexEntry> mods, List<ContentIssue> issues)
    {
        if (metadata is null)
        {
            issues.Add(new ContentIssue
            {
                Kind = ContentIssueKind.Warning,
                Title = Loc.F("Compatibility.Warning.LocalUnreadable.Title", ModTitle(mod)),
                Detail = Loc.T("Compatibility.Warning.LocalUnreadable.Detail")
            });
            return;
        }

        if (installation.Loader != ModLoaderType.Vanilla &&
            !string.IsNullOrWhiteSpace(metadata.Loader) &&
            !ModrinthClient.IsLoaderCompatible(metadata.Loader, installation.Loader))
        {
            issues.Add(new ContentIssue
            {
                Kind = ContentIssueKind.Error,
                Title = Loc.F("Compatibility.Error.LoaderMismatch.Title", ModTitle(mod)),
                Detail = Loc.F("Compatibility.Error.LoaderMismatch.LocalDetail",
                    ModTitle(mod), metadata.Loader, installation.Loader.DisplayName())
            });
        }

        foreach (var dependency in metadata.Dependencies)
        {
            if (mods.Any(item => item.FileName.Equals(dependency, StringComparison.OrdinalIgnoreCase)) ||
                mods.Any(item => !string.IsNullOrWhiteSpace(item.Title) &&
                                 item.Title.Contains(dependency, StringComparison.OrdinalIgnoreCase)) ||
                mods.Any(item => !string.IsNullOrWhiteSpace(item.ProjectId) &&
                                 item.ProjectId.Contains(dependency, StringComparison.OrdinalIgnoreCase)))
                continue;
            issues.Add(new ContentIssue
            {
                Kind = ContentIssueKind.Warning,
                Title = Loc.F("Compatibility.Warning.DependencyModId.Title", ModTitle(mod)),
                Detail = Loc.F("Compatibility.Warning.DependencyModId.Detail", ModTitle(mod), dependency)
            });
        }
    }

    private static void CheckModBreaks(IReadOnlyList<ContentIndexEntry> mods,
        IReadOnlyDictionary<string, LocalModMetadata?> metadataMap, List<ContentIssue> issues)
    {
        var byModId = new Dictionary<string, (ContentIndexEntry Entry, LocalModMetadata Meta)>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods)
        {
            if (metadataMap.TryGetValue(mod.FileName, out var meta) &&
                meta is not null &&
                !string.IsNullOrWhiteSpace(meta.ModId))
            {
                byModId[meta.ModId] = (mod, meta);
            }
        }

        foreach (var (_, source) in byModId)
        {
            foreach (var (targetId, ranges) in source.Meta.Breaks)
            {
                if (!byModId.TryGetValue(targetId, out var target)) continue;
                if (!Utilities.FabricSemver.MatchesAny(target.Meta.Version, ranges)) continue;

                issues.Add(new ContentIssue
                {
                    Kind = ContentIssueKind.Error,
                    Title = Loc.F("Compatibility.Error.ModBreaks.Title", ModTitle(source.Entry), ModTitle(target.Entry)),
                    Detail = Loc.F("Compatibility.Error.ModBreaks.Detail",
                        ModTitle(source.Entry), source.Meta.Version,
                        ModTitle(target.Entry), target.Meta.Version),
                    ProjectId = source.Entry.ProjectId
                });
            }
        }
    }

    private static void CheckShaderSupport(Installation installation, IReadOnlyList<ContentIndexEntry> entries,
        List<ContentIssue> issues)
    {
        var shaders = entries.Where(entry => entry.Type == ContentType.ShaderPack && entry.Enabled).ToList();
        if (shaders.Count == 0) return;

        if (installation.Loader == ModLoaderType.Vanilla)
        {
            issues.Add(new ContentIssue
            {
                Kind = ContentIssueKind.Warning,
                Title = Loc.T("Compatibility.Warning.ShaderVanilla.Title"),
                Detail = Loc.T("Compatibility.Warning.ShaderVanilla.Detail")
            });
            return;
        }

        var hasShaderMod = entries.Any(entry => entry.Type == ContentType.Mod && entry.Enabled &&
            (Contains(entry.Title, "iris") || Contains(entry.FileName, "iris") ||
             Contains(entry.Title, "oculus") || Contains(entry.FileName, "oculus")));
        if (!hasShaderMod)
        {
            issues.Add(new ContentIssue
            {
                Kind = ContentIssueKind.Warning,
                Title = Loc.T("Compatibility.Warning.ShaderMissing.Title"),
                Detail = Loc.T(installation.Loader == ModLoaderType.Forge
                    ? "Compatibility.Warning.ShaderMissing.Forge"
                    : "Compatibility.Warning.ShaderMissing.Fabric")
            });
        }
    }

    private static bool Contains(string? value, string term)
        => !string.IsNullOrWhiteSpace(value) &&
           value.Contains(term, StringComparison.OrdinalIgnoreCase);

    private static string ModTitle(ContentIndexEntry entry)
        => string.IsNullOrWhiteSpace(entry.Title) ? entry.FileName : entry.Title;
}
