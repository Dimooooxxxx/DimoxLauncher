namespace DimoxLauncher.Models;

/// <summary>Local friend contact backed by an official Minecraft UUID.</summary>
public sealed class FriendProfile
{
    public string MinecraftUuid { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public string? SkinUrl { get; set; }
    public string? PreferredServer { get; set; }
    public DateTime AddedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastSeenUtc { get; set; }
}

/// <summary>Live Minecraft LAN world discovered over local/VPN multicast (224.0.2.60:4445).</summary>
public sealed record DiscoveredLanWorld(
    string Motd,
    string Address,
    DateTime LastSeenUtc);
