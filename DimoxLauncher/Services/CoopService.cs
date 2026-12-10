using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Services.Content;
using DimoxLauncher.Services.Minecraft;

namespace DimoxLauncher.Services;

/// <summary>
/// Porthole-style co-op coordinator built directly into DimoxLauncher (no Minecraft mods needed):
/// 1. Watches Minecraft output to catch the local "Open to LAN" port automatically.
/// 2. Shares any local TCP port via PortTunnelService (bore TCP relay, UPnP router mapping, or LAN).
/// 3. Packs tunnel endpoint + build version + Modrinth content refs into a DIMOX-... share code.
/// 4. On the friend's PC, binds a local 127.0.0.1:&lt;port&gt; bridge (plus LAN beacon), syncs missing
///    Modrinth mods and launches Minecraft directly into 127.0.0.1:&lt;port&gt;.
/// </summary>
public sealed class CoopService
{
    public const string InvitePrefix = "DIMOX-";

    private static readonly JsonSerializerOptions CompactJson = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true
    };

    private static readonly Regex AnsiRegex = new(@"\x1B\[[0-9;]*[mK]", RegexOptions.Compiled);
    private static readonly Regex LanPortRegex = new(
        @"(?:Local game hosted on port|Локальный сервер запущен на порту|Started serving on)\s+(\d{2,5})\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PlayerJoinedRegex = new(
        @":\s+([A-Za-z0-9_]{3,16})\s+joined the game\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PlayerLeftRegex = new(
        @":\s+([A-Za-z0-9_]{3,16})\s+left the game\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RawHostPortRegex = new(
        @"^[a-zA-Z0-9.-]+(?::\d{1,5})?$",
        RegexOptions.Compiled);

    private readonly AppState _appState;
    private readonly AppPaths _paths;
    private readonly PortTunnelService _tunnel;
    private readonly HttpClientService _http;
    private readonly SkinService _skins;
    private readonly ModrinthClient _modrinth;
    private readonly ContentIndexService _contentIndex;
    private readonly ContentManagerService _contentManager;
    private readonly NotificationService _notifications;
    private readonly IAppLogger _logger;
    private readonly object _gate = new();
    private readonly List<string> _connectedPlayers = new();

    private Installation? _runningInstallation;
    private int? _detectedLanPort;
    private bool _autoOpenOnLan = true;

    public CoopService(
        AppState appState,
        AppPaths paths,
        LaunchService launchService,
        PortTunnelService tunnel,
        HttpClientService http,
        SkinService skins,
        ModrinthClient modrinth,
        ContentIndexService contentIndex,
        ContentManagerService contentManager,
        NotificationService notifications,
        IAppLogger logger)
    {
        _appState = appState;
        _paths = paths;
        _tunnel = tunnel;
        _http = http;
        _skins = skins;
        _modrinth = modrinth;
        _contentIndex = contentIndex;
        _contentManager = contentManager;
        _notifications = notifications;
        _logger = logger;

        launchService.GameSessionStarted += OnGameStarted;
        launchService.GameOutputLine += OnGameOutputLine;
        launchService.GameSessionEnded += OnGameEnded;
        _tunnel.StateChanged += () => LiveSessionChanged?.Invoke();
    }

    public event Action? LiveSessionChanged;

    public Installation? RunningInstallation { get { lock (_gate) return _runningInstallation; } }
    public int? DetectedLanPort { get { lock (_gate) return _detectedLanPort; } }
    public TunnelStatusSnapshot HostTunnel => _tunnel.GetHostSnapshot();
    public ClientBridgeSnapshot ClientBridge => _tunnel.GetClientSnapshot();
    public IReadOnlyList<string> ConnectedPlayers { get { lock (_gate) return _connectedPlayers.ToList(); } }

    public bool IsOwnPort(string? address, int? clientPreferredPort = null)
    {
        int? lanPort;
        lock (_gate) lanPort = _detectedLanPort;
        return _tunnel.IsOwnHostedPort(address, lanPort, clientPreferredPort);
    }

    public async Task<(byte[] Bytes, SkinModel Model)> FetchPlayerSkinAsync(string username,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var profileJson = await _http.GetStringAsync(
                    $"https://api.mojang.com/users/profiles/minecraft/{Uri.EscapeDataString(username.Trim())}",
                    TimeSpan.FromMinutes(30),
                    cancellationToken)
                .ConfigureAwait(false);

            using var profileDoc = JsonDocument.Parse(profileJson);
            if (profileDoc.RootElement.TryGetProperty("id", out var idProp) && idProp.GetString() is { Length: > 0 } rawId)
            {
                var sessionJson = await _http.GetStringAsync(
                        $"https://sessionserver.mojang.com/session/minecraft/profile/{rawId}",
                        TimeSpan.FromMinutes(30),
                        cancellationToken)
                    .ConfigureAwait(false);

                using var sessionDoc = JsonDocument.Parse(sessionJson);
                if (sessionDoc.RootElement.TryGetProperty("properties", out var props) &&
                    props.ValueKind == JsonValueKind.Array)
                {
                    foreach (var prop in props.EnumerateArray())
                    {
                        if (prop.TryGetProperty("name", out var nameProp) &&
                            string.Equals(nameProp.GetString(), "textures", StringComparison.OrdinalIgnoreCase) &&
                            prop.TryGetProperty("value", out var valProp) &&
                            valProp.GetString() is { Length: > 0 } b64)
                        {
                            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                            using var texDoc = JsonDocument.Parse(decoded);
                            if (texDoc.RootElement.TryGetProperty("textures", out var textures) &&
                                textures.TryGetProperty("SKIN", out var skinNode) &&
                                skinNode.TryGetProperty("url", out var urlProp) &&
                                urlProp.GetString() is { Length: > 0 } skinUrl)
                            {
                                var isSlim = skinNode.TryGetProperty("metadata", out var meta) &&
                                             meta.TryGetProperty("model", out var modelProp) &&
                                             string.Equals(modelProp.GetString(), "slim", StringComparison.OrdinalIgnoreCase);
                                var bytes = await _http.GetBytesAsync(skinUrl, cancellationToken).ConfigureAwait(false);
                                if (bytes.Length > 0)
                                    return (bytes, isSlim ? SkinModel.Slim : SkinModel.Classic);
                            }
                        }
                    }
                }
            }
        }
        catch
        {
            // Fall back to default skin for offline/LAN nicknames or offline mode.
        }

        var fallback = await _skins.GetDefaultSkinAsync(SkinModel.Classic, cancellationToken).ConfigureAwait(false);
        return (fallback, SkinModel.Classic);
    }

    public bool AutoOpenOnLan
    {
        get { lock (_gate) return _autoOpenOnLan; }
        set { lock (_gate) _autoOpenOnLan = value; }
    }

    public Task<TunnelStatusSnapshot> OpenHostPortAsync(int localPort)
        => _tunnel.StartHostShareAsync(localPort);

    public Task StopHostPortAsync() => _tunnel.StopHostShareAsync();

    public Task<ClientBridgeSnapshot> StartClientBridgeAsync(
        CoopInviteInfo invite, int preferredLocalPort = 25565)
    {
        if (IsOwnPort(invite.Address, preferredLocalPort))
            throw new InvalidOperationException(Loc.T("Coop.Error.CannotJoinOwnPort"));

        var motd = string.IsNullOrWhiteSpace(invite.HostName)
            ? $"Dimox Co-op ({invite.Address})"
            : $"{Loc.T("Coop.BuildPrefix")} · {invite.HostName}";
        int? lanPort;
        lock (_gate) lanPort = _detectedLanPort;
        return _tunnel.StartClientBridgeAsync(invite.Address, preferredLocalPort, motd, lanPort);
    }

    public Task StopClientBridgeAsync() => _tunnel.StopClientBridgeAsync();

    public async Task<string> CreateInviteCodeAsync(string address, string? hostName,
        Installation? installation = null, CancellationToken cancellationToken = default)
    {
        var cleanAddress = address.Trim();
        if (string.IsNullOrWhiteSpace(cleanAddress))
            throw new ArgumentException(Loc.T("Coop.Error.EmptyAddress"), nameof(address));

        var mods = new List<string[]>();
        var resourcePacks = new List<string[]>();
        var shaderPacks = new List<string[]>();

        if (installation is not null)
        {
            var entries = await _contentIndex.LoadAsync(installation, cancellationToken).ConfigureAwait(false);
            foreach (var entry in entries)
            {
                if (!entry.Enabled ||
                    entry.Source != ContentSource.Modrinth ||
                    string.IsNullOrWhiteSpace(entry.ProjectId) ||
                    string.IsNullOrWhiteSpace(entry.VersionId))
                {
                    continue;
                }

                var pair = new[] { entry.ProjectId!, entry.VersionId! };
                switch (entry.Type)
                {
                    case ContentType.Mod: mods.Add(pair); break;
                    case ContentType.ResourcePack: resourcePacks.Add(pair); break;
                    case ContentType.ShaderPack: shaderPacks.Add(pair); break;
                }
            }
        }

        var payload = new CoopInvitePayload
        {
            Version = 1,
            Host = string.IsNullOrWhiteSpace(hostName) ? "Player" : hostName.Trim(),
            Address = cleanAddress,
            Name = installation?.Name.Trim() ?? string.Empty,
            MinecraftVersion = installation?.MinecraftVersion.Trim() ?? string.Empty,
            Loader = installation is null ? nameof(ModLoaderType.Vanilla) : installation.Loader.ToString(),
            LoaderVersion = string.IsNullOrWhiteSpace(installation?.LoaderVersion) ? null : installation!.LoaderVersion.Trim(),
            Mods = mods.Count > 0 ? mods : null,
            ResourcePacks = resourcePacks.Count > 0 ? resourcePacks : null,
            ShaderPacks = shaderPacks.Count > 0 ? shaderPacks : null
        };

        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(payload, CompactJson);
        using var ms = new MemoryStream();
        using (var gzip = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(jsonBytes, 0, jsonBytes.Length);
        var encoded = Base64UrlEncode(ms.ToArray());
        return InvitePrefix + encoded;
    }

    public bool TryParseInvite(string? rawInput, out CoopInviteInfo? invite, out string? error)
    {
        invite = null;
        error = null;
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            error = Loc.T("Coop.Error.EmptyCode");
            return false;
        }

        var trimmed = rawInput.Trim();
        if (trimmed.StartsWith("dimox://join/", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["dimox://join/".Length..].Trim();

        if (trimmed.StartsWith(InvitePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var token = string.Concat(trimmed[InvitePrefix.Length..].Where(c => !char.IsWhiteSpace(c)));
            try
            {
                var compressed = Base64UrlDecode(token);
                using var input = new MemoryStream(compressed);
                using var gzip = new GZipStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                gzip.CopyTo(output);
                var payload = JsonSerializer.Deserialize<CoopInvitePayload>(output.ToArray(), CompactJson);
                if (payload is null || string.IsNullOrWhiteSpace(payload.Address))
                {
                    error = Loc.T("Coop.Error.InvalidCode");
                    return false;
                }

                var loader = Enum.TryParse<ModLoaderType>(payload.Loader, ignoreCase: true, out var parsedLoader)
                    ? parsedLoader
                    : ModLoaderType.Vanilla;

                var items = new List<CoopModRef>();
                AppendRefs(items, payload.Mods, ContentType.Mod);
                AppendRefs(items, payload.ResourcePacks, ContentType.ResourcePack);
                AppendRefs(items, payload.ShaderPacks, ContentType.ShaderPack);

                invite = new CoopInviteInfo
                {
                    HostName = string.IsNullOrWhiteSpace(payload.Host) ? "Player" : payload.Host.Trim(),
                    Address = payload.Address.Trim(),
                    BuildName = string.IsNullOrWhiteSpace(payload.Name)
                        ? (string.IsNullOrWhiteSpace(payload.MinecraftVersion) ? payload.Address.Trim() : $"Minecraft {payload.MinecraftVersion}")
                        : payload.Name.Trim(),
                    MinecraftVersion = payload.MinecraftVersion?.Trim() ?? string.Empty,
                    Loader = loader,
                    LoaderVersion = payload.LoaderVersion,
                    ContentItems = items,
                    IsRawAddress = false
                };
                return true;
            }
            catch
            {
                error = Loc.T("Coop.Error.InvalidCode");
                return false;
            }
        }

        if (RawHostPortRegex.IsMatch(trimmed) && (trimmed.Contains('.') || trimmed.Contains(':')))
        {
            invite = new CoopInviteInfo
            {
                HostName = string.Empty,
                Address = trimmed,
                BuildName = string.Empty,
                MinecraftVersion = string.Empty,
                Loader = ModLoaderType.Vanilla,
                IsRawAddress = true
            };
            return true;
        }

        error = Loc.T("Coop.Error.InvalidCode");
        return false;
    }

    public Installation? FindMatchingInstallation(CoopInviteInfo invite)
    {
        if (!invite.HasBuildMetadata)
            return _appState.SelectedInstallation ?? _appState.Installations.FirstOrDefault();

        var coopName = BuildCoopInstallationName(invite.BuildName);
        var byCoopName = _appState.Installations.FirstOrDefault(i =>
            string.Equals(i.Name, coopName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(i.MinecraftVersion, invite.MinecraftVersion, StringComparison.OrdinalIgnoreCase) &&
            i.Loader == invite.Loader);
        if (byCoopName is not null)
            return byCoopName;

        var byExactName = _appState.Installations.FirstOrDefault(i =>
            string.Equals(i.Name, invite.BuildName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(i.MinecraftVersion, invite.MinecraftVersion, StringComparison.OrdinalIgnoreCase) &&
            i.Loader == invite.Loader);
        if (byExactName is not null)
            return byExactName;

        return null;
    }

    public async Task<CoopSyncResult> PrepareAndSyncForInviteAsync(
        CoopInviteInfo invite, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var installation = FindMatchingInstallation(invite);
        var createdNew = false;

        if (installation is null)
        {
            if (!invite.HasBuildMetadata)
                throw new InvalidOperationException(Loc.T("Coop.Error.NoLocalBuild"));

            var id = Guid.NewGuid().ToString("N");
            installation = new Installation
            {
                Id = id,
                Name = BuildCoopInstallationName(invite.BuildName),
                MinecraftVersion = invite.MinecraftVersion,
                Loader = invite.Loader,
                LoaderVersion = invite.LoaderVersion ?? string.Empty,
                VersionId = invite.Loader == ModLoaderType.Vanilla ? invite.MinecraftVersion : string.Empty,
                IconKey = "grass",
                GameDirectory = _paths.GetInstanceDirectory(id),
                MinMemoryMb = 1024,
                MaxMemoryMb = 4096,
                CreatedUtc = DateTime.UtcNow
            };
            Directory.CreateDirectory(installation.GameDirectory);
            await _appState.AddInstallationAsync(installation, cancellationToken).ConfigureAwait(false);
            createdNew = true;
        }

        var installedCount = 0;
        var skippedCount = 0;
        var warnings = new List<string>();

        if (!invite.IsRawAddress && invite.ContentItems.Count > 0)
        {
            var existingEntries = await _contentIndex.LoadAsync(installation, cancellationToken).ConfigureAwait(false);
            var existingVersionIds = existingEntries
                .Where(e => e.Enabled && !string.IsNullOrWhiteSpace(e.VersionId))
                .Select(e => e.VersionId!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var missing = invite.ContentItems
                .Where(item => !existingVersionIds.Contains(item.VersionId))
                .ToList();
            skippedCount = invite.ContentItems.Count - missing.Count;

            if (missing.Count > 0)
            {
                progress?.Report(Loc.F("Coop.Progress.FetchingMetadata", missing.Count));
                var versions = await _modrinth.GetVersionsByIdsAsync(
                    missing.Select(m => m.VersionId).ToList(), cancellationToken).ConfigureAwait(false);
                var versionMap = versions.ToDictionary(v => v.Id, StringComparer.OrdinalIgnoreCase);

                var index = 0;
                foreach (var item in missing)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    index++;

                    if (!versionMap.TryGetValue(item.VersionId, out var modVersion))
                    {
                        warnings.Add($"Modrinth version '{item.VersionId}' not found.");
                        continue;
                    }

                    try
                    {
                        var project = await _modrinth.GetProjectAsync(item.ProjectId, cancellationToken).ConfigureAwait(false);
                        progress?.Report(Loc.F("Coop.Progress.SyncingMod", index, missing.Count, project.Title));
                        await _contentManager.InstallFromModrinthAsync(
                            installation, item.Type, project, modVersion,
                            installDependencies: false, progress: null, cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                        installedCount++;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        _logger.Warning($"Could not sync Modrinth item {item.ProjectId}/{item.VersionId}: {ex.Message}", "Coop");
                        warnings.Add($"{item.ProjectId}: {ex.Message}");
                    }
                }
            }
        }

        return new CoopSyncResult(installation, createdNew, installedCount, skippedCount, warnings);
    }

    private void OnGameStarted(Installation installation)
    {
        lock (_gate)
        {
            _runningInstallation = installation;
            _detectedLanPort = null;
            _connectedPlayers.Clear();
        }
        LiveSessionChanged?.Invoke();
    }

    private void OnGameEnded(Installation installation)
    {
        var shouldStopTunnel = false;
        lock (_gate)
        {
            if (_runningInstallation?.Id == installation.Id)
            {
                _runningInstallation = null;
                if (_detectedLanPort is { } lanPort && _tunnel.GetHostSnapshot().LocalPort == lanPort)
                    shouldStopTunnel = true;
                _detectedLanPort = null;
                _connectedPlayers.Clear();
            }
        }
        if (shouldStopTunnel)
            _ = _tunnel.StopHostShareAsync();
        LiveSessionChanged?.Invoke();
    }

    private void OnGameOutputLine(Installation installation, string rawLine)
    {
        if (string.IsNullOrWhiteSpace(rawLine)) return;
        var line = AnsiRegex.Replace(rawLine, string.Empty);

        var joinedMatch = PlayerJoinedRegex.Match(line);
        if (joinedMatch.Success)
        {
            var player = joinedMatch.Groups[1].Value;
            var hostName = _appState.ActiveAccount?.Username;
            if (!string.Equals(player, hostName, StringComparison.OrdinalIgnoreCase))
            {
                var changed = false;
                lock (_gate)
                {
                    if (!_connectedPlayers.Any(p => string.Equals(p, player, StringComparison.OrdinalIgnoreCase)))
                    {
                        _connectedPlayers.Add(player);
                        changed = true;
                    }
                }
                if (changed)
                    LiveSessionChanged?.Invoke();
            }
            return;
        }

        var leftMatch = PlayerLeftRegex.Match(line);
        if (leftMatch.Success)
        {
            var player = leftMatch.Groups[1].Value;
            var changed = false;
            lock (_gate)
            {
                changed = _connectedPlayers.RemoveAll(p => string.Equals(p, player, StringComparison.OrdinalIgnoreCase)) > 0;
            }
            if (changed)
                LiveSessionChanged?.Invoke();
            return;
        }

        var lanMatch = LanPortRegex.Match(line);
        if (!lanMatch.Success || !int.TryParse(lanMatch.Groups[1].Value, out var port) || port is <= 0 or > 65535)
            return;

        bool shouldAutoShare;
        lock (_gate)
        {
            if (_detectedLanPort == port) return;
            _runningInstallation = installation;
            _detectedLanPort = port;
            shouldAutoShare = _autoOpenOnLan;
        }

        _logger.Info($"Detected Minecraft Open-to-LAN port: {port}", "Coop");
        LiveSessionChanged?.Invoke();

        if (shouldAutoShare)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    var snapshot = await _tunnel.StartHostShareAsync(port).ConfigureAwait(false);
                    if (snapshot.IsActive && !string.IsNullOrWhiteSpace(snapshot.PublicEndpoint))
                    {
                        _notifications.Success(
                            Loc.T("Coop.TunnelOpened.Title"),
                            Loc.F("Coop.TunnelOpened.Body", port, snapshot.PublicEndpoint));
                    }
                }
                catch (Exception ex)
                {
                    _logger.Warning($"Auto-sharing LAN port {port} failed: {ex.Message}", "Coop");
                    _notifications.Warning(Loc.T("Coop.TunnelFailed.Title"), ex.Message);
                }
            });
        }
    }

    private static string BuildCoopInstallationName(string buildName)
    {
        var clean = buildName.Trim();
        if (clean.StartsWith("Co-op · ", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("Кооп · ", StringComparison.OrdinalIgnoreCase))
            return clean;
        return $"{Loc.T("Coop.BuildPrefix")} · {clean}";
    }

    private static void AppendRefs(List<CoopModRef> target, List<string[]>? source, ContentType type)
    {
        if (source is null) return;
        foreach (var pair in source)
        {
            if (pair.Length >= 2 && !string.IsNullOrWhiteSpace(pair[0]) && !string.IsNullOrWhiteSpace(pair[1]))
                target.Add(new CoopModRef(pair[0], pair[1], type));
        }
    }

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }
        return Convert.FromBase64String(padded);
    }
}
