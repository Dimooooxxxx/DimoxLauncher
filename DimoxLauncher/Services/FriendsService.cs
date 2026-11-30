using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DimoxLauncher.Database;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using SkiaSharp;

namespace DimoxLauncher.Services;

/// <summary>
/// Manages local Minecraft UUID friends backed by SQLite, resolves official Mojang profiles
/// (UUID, username and skin avatar), and listens for Minecraft LAN world announcements.
/// </summary>
public sealed class FriendsService
{
    private const string MojangProfileByNameUrl = "https://api.mojang.com/users/profiles/minecraft/";
    private const string MojangSessionProfileUrl = "https://sessionserver.mojang.com/session/minecraft/profile/";
    private static readonly Regex Hex32Regex = new("^[0-9a-fA-F]{32}$", RegexOptions.Compiled);
    private static readonly Regex MotdRegex = new(@"\[MOTD\](.*?)\[/MOTD\]", RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly Regex PortRegex = new(@"\[AD\](\d+)\[/AD\]", RegexOptions.Compiled);

    private readonly FriendRepository _repository;
    private readonly HttpClientService _http;
    private readonly AppPaths _paths;
    private readonly IAppLogger _logger;

    public FriendsService(FriendRepository repository, HttpClientService http, AppPaths paths, IAppLogger logger)
    {
        _repository = repository;
        _http = http;
        _paths = paths;
        _logger = logger;
    }

    public Task<List<FriendProfile>> GetAllAsync(CancellationToken cancellationToken = default)
        => _repository.GetAllAsync(cancellationToken);

    public async Task<FriendProfile> AddByNameOrUuidAsync(string query, string? note, string? serverAddress,
        CancellationToken cancellationToken = default)
    {
        var input = (query ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(input))
            throw new InvalidOperationException(Loc.T("Friends.Error.EmptyInput"));

        var rawHex = input.Replace("-", string.Empty);
        string rawId;
        string username;
        string? skinUrl = null;

        if (Hex32Regex.IsMatch(rawHex))
        {
            var profile = await FetchSessionProfileAsync(rawHex.ToLowerInvariant(), cancellationToken)
                              .ConfigureAwait(false)
                          ?? throw new InvalidOperationException(Loc.T("Friends.Error.UuidNotFound"));
            rawId = profile.Id;
            username = profile.Name;
            skinUrl = ExtractSkinUrl(profile);
        }
        else
        {
            var lookup = await FetchProfileByNameAsync(input, cancellationToken).ConfigureAwait(false)
                         ?? throw new InvalidOperationException(Loc.F("Friends.Error.PlayerNotFound", input));
            rawId = lookup.Id;
            username = lookup.Name;
            try
            {
                var session = await FetchSessionProfileAsync(rawId, cancellationToken).ConfigureAwait(false);
                if (session is not null)
                {
                    username = session.Name;
                    skinUrl = ExtractSkinUrl(session);
                }
            }
            catch (Exception ex)
            {
                _logger.Debug($"Could not fetch skin metadata for {username}: {ex.Message}", "Friends");
            }
        }

        var friend = new FriendProfile
        {
            MinecraftUuid = FormatUuid(rawId),
            Username = username,
            Note = note?.Trim() ?? string.Empty,
            SkinUrl = skinUrl,
            PreferredServer = string.IsNullOrWhiteSpace(serverAddress) ? null : serverAddress.Trim(),
            AddedUtc = DateTime.UtcNow,
            LastSeenUtc = DateTime.UtcNow
        };

        await _repository.SaveAsync(friend, cancellationToken).ConfigureAwait(false);
        _logger.Info($"Saved friend '{friend.Username}' ({friend.MinecraftUuid}).", "Friends");
        return friend;
    }

    public async Task<FriendProfile> RefreshProfileAsync(FriendProfile friend, CancellationToken cancellationToken = default)
    {
        var rawHex = friend.MinecraftUuid.Replace("-", string.Empty);
        if (!Hex32Regex.IsMatch(rawHex))
            return friend;

        var session = await FetchSessionProfileAsync(rawHex.ToLowerInvariant(), cancellationToken).ConfigureAwait(false);
        if (session is null)
            return friend;

        friend.Username = session.Name;
        friend.SkinUrl = ExtractSkinUrl(session) ?? friend.SkinUrl;
        friend.LastSeenUtc = DateTime.UtcNow;
        await _repository.SaveAsync(friend, cancellationToken).ConfigureAwait(false);
        return friend;
    }

    public Task RemoveAsync(string minecraftUuid, CancellationToken cancellationToken = default)
        => _repository.DeleteAsync(minecraftUuid, cancellationToken);

    public async Task<byte[]?> GetAvatarPngAsync(FriendProfile friend, CancellationToken cancellationToken = default)
    {
        var cacheDir = Path.Combine(_paths.SkinsDirectory, "avatars");
        Directory.CreateDirectory(cacheDir);
        var cachePath = Path.Combine(cacheDir, $"{friend.MinecraftUuid}.png");

        if (string.IsNullOrWhiteSpace(friend.SkinUrl))
            return File.Exists(cachePath) ? await File.ReadAllBytesAsync(cachePath, cancellationToken).ConfigureAwait(false) : null;

        if (File.Exists(cachePath) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cachePath) < TimeSpan.FromHours(12))
        {
            var cached = await File.ReadAllBytesAsync(cachePath, cancellationToken).ConfigureAwait(false);
            if (cached.Length > 0) return cached;
        }

        try
        {
            var skinBytes = await _http.GetBytesAsync(friend.SkinUrl, cancellationToken).ConfigureAwait(false);
            var avatar = RenderHeadAvatar(skinBytes);
            if (avatar is { Length: > 0 })
            {
                await File.WriteAllBytesAsync(cachePath, avatar, cancellationToken).ConfigureAwait(false);
                return avatar;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Debug($"Could not render friend avatar for {friend.Username}: {ex.Message}", "Friends");
        }

        return File.Exists(cachePath) ? await File.ReadAllBytesAsync(cachePath, cancellationToken).ConfigureAwait(false) : null;
    }

    /// <summary>
    /// Listens briefly on Minecraft's LAN multicast group (224.0.2.60:4445) for open worlds
    /// on the local network or virtual LAN (Radmin/ZeroTier/Hamachi).
    /// </summary>
    public async Task<List<DiscoveredLanWorld>> ScanLanWorldsAsync(TimeSpan duration,
        CancellationToken cancellationToken = default)
    {
        var found = new Dictionary<string, DiscoveredLanWorld>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, 4445));
            udp.JoinMulticastGroup(IPAddress.Parse("224.0.2.60"));

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(duration);

            while (!timeout.IsCancellationRequested)
            {
                try
                {
                    var packet = await udp.ReceiveAsync(timeout.Token).ConfigureAwait(false);
                    var text = Encoding.UTF8.GetString(packet.Buffer);
                    var portMatch = PortRegex.Match(text);
                    if (!portMatch.Success) continue;

                    var motdMatch = MotdRegex.Match(text);
                    var motd = motdMatch.Success ? motdMatch.Groups[1].Value.Trim() : Loc.T("Friends.Lan.DefaultWorld");
                    var address = $"{packet.RemoteEndPoint.Address}:{portMatch.Groups[1].Value}";
                    found[address] = new DiscoveredLanWorld(motd, address, DateTime.UtcNow);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.Debug($"LAN discovery unavailable: {ex.Message}", "Friends");
        }

        return found.Values.OrderByDescending(w => w.LastSeenUtc).ToList();
    }

    private async Task<MojangNameLookup?> FetchProfileByNameAsync(string username, CancellationToken cancellationToken)
    {
        try
        {
            var url = MojangProfileByNameUrl + Uri.EscapeDataString(username);
            var json = await _http.GetStringAsync(url, TimeSpan.FromMinutes(10), cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize<MojangNameLookup>(json, _http.JsonOptions);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NoContent)
        {
            return null;
        }
    }

    private async Task<SessionProfileDto?> FetchSessionProfileAsync(string rawUuid, CancellationToken cancellationToken)
    {
        try
        {
            var url = MojangSessionProfileUrl + Uri.EscapeDataString(rawUuid);
            var json = await _http.GetStringAsync(url, TimeSpan.FromMinutes(10), cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize<SessionProfileDto>(json, _http.JsonOptions);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NoContent)
        {
            return null;
        }
    }

    private static string? ExtractSkinUrl(SessionProfileDto profile)
    {
        var texturesProp = profile.Properties?.FirstOrDefault(p =>
            string.Equals(p.Name, "textures", StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(texturesProp?.Value))
            return null;

        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(texturesProp.Value));
            using var doc = JsonDocument.Parse(decoded);
            if (doc.RootElement.TryGetProperty("textures", out var textures) &&
                textures.TryGetProperty("SKIN", out var skin) &&
                skin.TryGetProperty("url", out var url) &&
                url.ValueKind == JsonValueKind.String)
            {
                return url.GetString();
            }
        }
        catch
        {
        }

        return null;
    }

    private static byte[]? RenderHeadAvatar(byte[] skinBytes)
    {
        using var src = SKBitmap.Decode(skinBytes);
        if (src is null || src.Width < 64 || src.Height < 32) return null;

        using var dst = new SKBitmap(64, 64, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(dst);
        canvas.Clear(SKColors.Transparent);

        using var paint = new SKPaint { IsAntialias = false, FilterQuality = SKFilterQuality.None };
        // Base face (8, 8, 8, 8)
        canvas.DrawBitmap(src, SKRect.Create(8, 8, 8, 8), SKRect.Create(0, 0, 64, 64), paint);
        // Hat overlay (40, 8, 8, 8)
        if (src.Height >= 32)
            canvas.DrawBitmap(src, SKRect.Create(40, 8, 8, 8), SKRect.Create(0, 0, 64, 64), paint);

        using var image = SKImage.FromBitmap(dst);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public static string FormatUuid(string id)
    {
        var raw = id.Replace("-", string.Empty).ToLowerInvariant();
        return raw.Length == 32
            ? $"{raw[..8]}-{raw[8..12]}-{raw[12..16]}-{raw[16..20]}-{raw[20..]}"
            : id;
    }

    private sealed class MojangNameLookup
    {
        [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    }

    private sealed class SessionProfileDto
    {
        [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("properties")] public List<SessionPropertyDto>? Properties { get; set; }
    }

    private sealed class SessionPropertyDto
    {
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("value")] public string Value { get; set; } = string.Empty;
    }
}
