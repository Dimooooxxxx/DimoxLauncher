using DimoxLauncher.Localization;
using DimoxLauncher.Models;

namespace DimoxLauncher.Services.Content;

/// <summary>One disabled file that could be restored after a loader change.</summary>
public sealed record ContentPolicyItem(ContentIndexEntry Entry, bool IsCompatible, string Reason)
{
    public string Title => string.IsNullOrWhiteSpace(Entry.Title) ? Entry.FileName : Entry.Title;
    public string KindLabel => Entry.Type == ContentType.ShaderPack
        ? Loc.T("Editor.Tabs.Shaders")
        : Loc.T("Editor.Tabs.Mods");
    public string StateLabel => IsCompatible
        ? Loc.T("Content.Policy.Compatible")
        : Loc.T("Content.Policy.Incompatible");
}

/// <summary>Outcome of applying a mod loader to an instance's installed content.</summary>
public sealed record LoaderPolicyResult(
    ModLoaderType Loader,
    int DisabledMods,
    int DisabledShaders,
    IReadOnlyList<ContentPolicyItem> Restorable,
    IReadOnlyList<ContentPolicyItem> Blocked)
{
    public bool IsVanilla => Loader == ModLoaderType.Vanilla;
    public int DisabledTotal => DisabledMods + DisabledShaders;
    public bool DisabledAnything => DisabledTotal > 0;
    public bool HasRestorable => Restorable.Count > 0;
    public bool HasBlocked => Blocked.Count > 0;
    public bool HasReport => HasRestorable || HasBlocked;
}

/// <summary>
/// Enforces the rule that Vanilla instances never load mods or shader packs. Files are
/// disabled by renaming them to *.disabled; nothing is deleted and the metadata index is
/// kept intact. Switching back to a mod loader only reports which files are compatible -
/// it never re-enables anything automatically.
/// </summary>
public sealed class ContentPolicyService
{
    private readonly ContentIndexService _index;
    private readonly ModCompatibilityService _compatibility;
    private readonly IAppLogger _logger;

    public ContentPolicyService(ContentIndexService index, ModCompatibilityService compatibility, IAppLogger logger)
    {
        _index = index;
        _compatibility = compatibility;
        _logger = logger;
    }

    /// <summary>Mods and shaders must never be active while the instance runs Vanilla.</summary>
    public static bool IsBlockedForLoader(ModLoaderType loader, ContentType type)
        => loader == ModLoaderType.Vanilla && type is ContentType.Mod or ContentType.ShaderPack;

    public async Task<LoaderPolicyResult> ApplyLoaderAsync(Installation installation, ModLoaderType loader,
        CancellationToken cancellationToken = default)
    {
        var entries = await _index.LoadAsync(installation, cancellationToken).ConfigureAwait(false);
        var blockedTypes = new[] { ContentType.Mod, ContentType.ShaderPack };

        if (loader == ModLoaderType.Vanilla)
        {
            var disabledMods = 0;
            var disabledShaders = 0;
            foreach (var entry in entries.Where(item => item.Enabled && blockedTypes.Contains(item.Type)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                await _index.ToggleAsync(installation, entry, cancellationToken).ConfigureAwait(false);
                if (entry.Type == ContentType.Mod) disabledMods++;
                else disabledShaders++;
            }

            if (disabledMods + disabledShaders > 0)
            {
                _logger.Info(
                    $"Vanilla policy disabled {disabledMods} mod(s) and {disabledShaders} shader pack(s) for '{installation.Name}'.",
                    "Content");
            }

            return new LoaderPolicyResult(loader, disabledMods, disabledShaders,
                Array.Empty<ContentPolicyItem>(), Array.Empty<ContentPolicyItem>());
        }

        // Switching away from Vanilla: evaluate every disabled mod and shader pack,
        // but never enable anything automatically.
        var restorable = new List<ContentPolicyItem>();
        var incompatible = new List<ContentPolicyItem>();
        foreach (var entry in entries.Where(item =>
                     !item.Enabled && (item.Type == ContentType.Mod || item.Type == ContentType.ShaderPack)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var evaluation = await _compatibility.EvaluateAsync(installation, entry, entries, cancellationToken)
                .ConfigureAwait(false);
            var reason = evaluation.PrimaryReason
                         ?? (evaluation.IsCompatible
                             ? Loc.T("Content.Policy.Ready")
                             : Loc.T("Content.Policy.IncompatibleReason"));
            var item = new ContentPolicyItem(entry, evaluation.IsCompatible, reason);
            if (evaluation.IsCompatible) restorable.Add(item);
            else incompatible.Add(item);
        }

        return new LoaderPolicyResult(loader, 0, 0, restorable, incompatible);
    }

    /// <summary>Enables the compatible subset after the user confirmed the loader switch.</summary>
    public async Task<int> EnableCompatibleAsync(Installation installation, IEnumerable<ContentPolicyItem> items,
        CancellationToken cancellationToken = default)
    {
        var enabled = 0;
        foreach (var item in items.Where(item => item.IsCompatible && !item.Entry.Enabled))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsBlockedForLoader(installation.Loader, item.Entry.Type)) continue;
            await _index.ToggleAsync(installation, item.Entry, cancellationToken).ConfigureAwait(false);
            enabled++;
        }

        if (enabled > 0)
            _logger.Info($"Re-enabled {enabled} compatible content file(s) for '{installation.Name}'.", "Content");
        return enabled;
    }
}
