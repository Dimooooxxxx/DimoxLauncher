using System.Buffers;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace DimoxLauncher.Services;

public sealed record TunnelStatusSnapshot(
    bool IsActive,
    int LocalPort,
    string? PublicEndpoint,
    string? Error);

public sealed record ClientBridgeSnapshot(
    bool IsActive,
    int LocalPort,
    string? RemoteEndpoint,
    int ActiveConnections,
    long TotalConnections,
    long BytesTransferred,
    string? Error);

/// <summary>
/// Porthole-style local network port sharing engine (no Minecraft mods required):
/// - Host side: exposes the local game TCP port on the best local LAN / Radmin / ZeroTier IPv4.
/// - Client side: binds a local loopback port (127.0.0.1:&lt;port&gt;) forwarding transparently to the
///   host's LAN endpoint and broadcasts a local Minecraft LAN multicast beacon so the world also
///   appears automatically in Minecraft's Multiplayer screen.
/// </summary>
public sealed class PortTunnelService : IDisposable
{
    private readonly IAppLogger _logger;
    private readonly object _gate = new();

    private bool _hostActive;
    private int _hostLocalPort;
    private string? _hostEndpoint;
    private string? _hostError;

    private CancellationTokenSource? _clientCts;
    private TcpListener? _clientListener;
    private int _clientLocalPort;
    private string? _clientRemoteEndpoint;
    private string? _clientError;
    private int _clientActiveConnections;
    private long _clientTotalConnections;
    private long _clientBytes;

    public PortTunnelService(IAppLogger logger)
    {
        _logger = logger;
    }

    public event Action? StateChanged;

    public TunnelStatusSnapshot GetHostSnapshot()
    {
        lock (_gate)
            return new TunnelStatusSnapshot(_hostActive, _hostLocalPort, _hostEndpoint, _hostError);
    }

    public ClientBridgeSnapshot GetClientSnapshot()
    {
        lock (_gate)
        {
            return new ClientBridgeSnapshot(
                _clientCts is not null && _clientLocalPort > 0,
                _clientLocalPort,
                _clientRemoteEndpoint,
                Volatile.Read(ref _clientActiveConnections),
                Interlocked.Read(ref _clientTotalConnections),
                Interlocked.Read(ref _clientBytes),
                _clientError);
        }
    }

    public Task<TunnelStatusSnapshot> StartHostShareAsync(int localPort)
    {
        if (localPort is <= 0 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(localPort), "Port must be between 1 and 65535.");

        var lanIp = GetBestLocalIpv4() ?? "127.0.0.1";
        var endpoint = $"{lanIp}:{localPort}";

        lock (_gate)
        {
            _hostActive = true;
            _hostLocalPort = localPort;
            _hostEndpoint = endpoint;
            _hostError = null;
        }

        _logger.Info($"Host local network port shared: {endpoint}", "Tunnel");
        RaiseStateChanged();
        return Task.FromResult(GetHostSnapshot());
    }

    public Task StopHostShareAsync()
    {
        lock (_gate)
        {
            _hostActive = false;
            _hostLocalPort = 0;
            _hostEndpoint = null;
            _hostError = null;
        }

        RaiseStateChanged();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Starts a Porthole-style local TCP bridge on 127.0.0.1:&lt;localPort&gt; forwarding directly to
    /// the host's LAN endpoint, plus a local Minecraft LAN multicast beacon so the world appears
    /// automatically in Minecraft's Multiplayer menu as well.
    /// </summary>
    public async Task<ClientBridgeSnapshot> StartClientBridgeAsync(
        string remoteEndpoint,
        int preferredLocalPort = 25565,
        string? beaconMotd = null,
        int? extraOwnPort = null)
    {
        var (remoteHost, remotePort) = ParseHostPort(remoteEndpoint.Trim(), 25565);
        if (string.IsNullOrWhiteSpace(remoteHost) || remotePort is <= 0 or > 65535)
            throw new ArgumentException("Invalid remote endpoint.", nameof(remoteEndpoint));

        if (IsOwnHostedPort(remoteEndpoint, extraOwnPort, preferredLocalPort))
            throw new InvalidOperationException(DimoxLauncher.Localization.Loc.T("Coop.Error.CannotJoinOwnPort"));

        await StopClientBridgeAsync().ConfigureAwait(false);

        var listener = BindLoopbackListener(preferredLocalPort);
        var boundPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        var cts = new CancellationTokenSource();

        lock (_gate)
        {
            _clientCts = cts;
            _clientListener = listener;
            _clientLocalPort = boundPort;
            _clientRemoteEndpoint = $"{remoteHost}:{remotePort}";
            _clientError = null;
            _clientActiveConnections = 0;
            _clientTotalConnections = 0;
            _clientBytes = 0;
        }

        _logger.Info($"Local bridge started: 127.0.0.1:{boundPort} -> {remoteHost}:{remotePort}", "Tunnel");
        RaiseStateChanged();

        _ = Task.Run(() => RunClientAcceptLoopAsync(listener, remoteHost, remotePort, cts.Token), CancellationToken.None);

        var motd = string.IsNullOrWhiteSpace(beaconMotd) ? $"Dimox Co-op ({remoteHost})" : beaconMotd.Trim();
        _ = Task.Run(() => RunLocalLanBeaconAsync(boundPort, motd, cts.Token), CancellationToken.None);

        return GetClientSnapshot();
    }

    public Task StopClientBridgeAsync()
    {
        CancellationTokenSource? cts;
        TcpListener? listener;
        lock (_gate)
        {
            cts = _clientCts;
            listener = _clientListener;
            _clientCts = null;
            _clientListener = null;
            _clientLocalPort = 0;
            _clientRemoteEndpoint = null;
            _clientError = null;
            _clientActiveConnections = 0;
        }

        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
            try { cts.Dispose(); } catch { }
        }

        if (listener is not null)
        {
            try { listener.Stop(); } catch { }
        }

        RaiseStateChanged();
        return Task.CompletedTask;
    }

    public bool IsOwnHostedPort(string? remoteEndpoint, int? extraOwnPort = null, int? clientPreferredPort = null)
    {
        if (string.IsNullOrWhiteSpace(remoteEndpoint))
            return false;

        var (remoteHost, remotePort) = ParseHostPort(remoteEndpoint.Trim(), 25565);
        if (string.IsNullOrWhiteSpace(remoteHost) || remotePort is <= 0 or > 65535)
            return false;

        if (!IsLocalMachineAddress(remoteHost))
            return false;

        lock (_gate)
        {
            if (_hostActive && _hostLocalPort == remotePort)
                return true;
            if (_clientCts is not null && _clientLocalPort == remotePort)
                return true;
        }

        if (extraOwnPort is { } lanPort && lanPort == remotePort)
            return true;

        if (clientPreferredPort is { } localPort && localPort == remotePort)
            return true;

        return false;
    }

    public static bool IsLocalMachineAddress(string host)
    {
        var clean = host.Trim().Trim('[', ']');
        if (clean.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            clean.Equals("127.0.0.1", StringComparison.Ordinal) ||
            clean.Equals("0.0.0.0", StringComparison.Ordinal) ||
            clean.Equals("::1", StringComparison.Ordinal))
            return true;

        if (IPAddress.TryParse(clean, out var parsedIp) && IPAddress.IsLoopback(parsedIp))
            return true;

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                foreach (var uni in nic.GetIPProperties().UnicastAddresses)
                {
                    if (string.Equals(uni.Address.ToString(), clean, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
        }
        catch
        {
        }

        return false;
    }

    public static string? GetBestLocalIpv4()
    {
        try
        {
            var candidates = new List<(string Ip, int Priority)>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;

                foreach (var uni in nic.GetIPProperties().UnicastAddresses)
                {
                    if (uni.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var ip = uni.Address.ToString();
                    if (ip.StartsWith("127.", StringComparison.Ordinal) || ip.StartsWith("169.254.", StringComparison.Ordinal))
                        continue;

                    // Prefer virtual LANs (Radmin 26.x / ZeroTier) and standard private LANs.
                    var priority = ip.StartsWith("26.", StringComparison.Ordinal) ? 0
                        : ip.StartsWith("192.168.", StringComparison.Ordinal) ? 1
                        : ip.StartsWith("10.", StringComparison.Ordinal) ? 2
                        : 3;
                    candidates.Add((ip, priority));
                }
            }

            return candidates.OrderBy(c => c.Priority).Select(c => c.Ip).FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private static TcpListener BindLoopbackListener(int preferredPort)
    {
        if (preferredPort is > 0 and <= 65535)
        {
            try
            {
                var preferred = new TcpListener(IPAddress.Loopback, preferredPort);
                preferred.Start();
                return preferred;
            }
            catch (SocketException)
            {
                // Port already busy locally; fall back to an ephemeral port.
            }
        }

        var fallback = new TcpListener(IPAddress.Loopback, 0);
        fallback.Start();
        return fallback;
    }

    private async Task RunClientAcceptLoopAsync(TcpListener listener, string remoteHost, int remotePort, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var localClient = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                _ = Task.Run(() => HandleClientConnectionAsync(localClient, remoteHost, remotePort, ct), CancellationToken.None);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (SocketException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.Warning($"Client bridge accept loop stopped: {ex.Message}", "Tunnel");
            lock (_gate) _clientError = ex.Message;
            RaiseStateChanged();
        }
    }

    private async Task HandleClientConnectionAsync(TcpClient localClient, string remoteHost, int remotePort, CancellationToken ct)
    {
        Interlocked.Increment(ref _clientActiveConnections);
        Interlocked.Increment(ref _clientTotalConnections);
        RaiseStateChanged();

        using (localClient)
        using (var remoteClient = new TcpClient())
        {
            try
            {
                localClient.NoDelay = true;
                remoteClient.NoDelay = true;
                using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                connectCts.CancelAfter(TimeSpan.FromSeconds(10));
                await remoteClient.ConnectAsync(remoteHost, remotePort, connectCts.Token).ConfigureAwait(false);

                await BridgeStreamsAsync(
                    localClient.GetStream(),
                    remoteClient.GetStream(),
                    bytes =>
                    {
                        Interlocked.Add(ref _clientBytes, bytes);
                        RaiseStateChanged();
                    },
                    ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _logger.Debug($"Client bridge connection ended: {ex.Message}", "Tunnel");
            }
            finally
            {
                Interlocked.Decrement(ref _clientActiveConnections);
                RaiseStateChanged();
            }
        }
    }

    private static async Task RunLocalLanBeaconAsync(int localPort, string motd, CancellationToken ct)
    {
        try
        {
            using var udp = new UdpClient();
            var endpoint = new IPEndPoint(IPAddress.Parse("224.0.2.60"), 4445);
            var payload = Encoding.UTF8.GetBytes($"[MOTD]{motd}[/MOTD][AD]{localPort}[/AD]");
            while (!ct.IsCancellationRequested)
            {
                try { await udp.SendAsync(payload, payload.Length, endpoint).ConfigureAwait(false); }
                catch { }
                await Task.Delay(1500, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
        }
    }

    private static async Task BridgeStreamsAsync(
        NetworkStream a, NetworkStream b, Action<long> onBytes, CancellationToken ct)
    {
        using var pairCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var t1 = PumpOneWayAsync(a, b, onBytes, pairCts.Token);
        var t2 = PumpOneWayAsync(b, a, onBytes, pairCts.Token);
        await Task.WhenAny(t1, t2).ConfigureAwait(false);
        pairCts.Cancel();
        try { await Task.WhenAll(t1, t2).ConfigureAwait(false); } catch { }
    }

    private static async Task PumpOneWayAsync(Stream source, Stream destination, Action<long> onBytes, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(16384);
        long pendingReport = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var read = await source.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (read <= 0) break;
                await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                pendingReport += read;
                if (pendingReport >= 4096)
                {
                    onBytes(pendingReport);
                    pendingReport = 0;
                }
            }
            if (pendingReport > 0)
                onBytes(pendingReport);
        }
        catch
        {
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static (string Host, int Port) ParseHostPort(string input, int defaultPort)
    {
        var trimmed = input.Trim();
        var colon = trimmed.LastIndexOf(':');
        if (colon > 0 && colon < trimmed.Length - 1 && !trimmed.Contains(']') &&
            int.TryParse(trimmed[(colon + 1)..], out var parsedPort))
        {
            return (trimmed[..colon], parsedPort);
        }
        return (trimmed, defaultPort);
    }

    private void RaiseStateChanged()
    {
        try { StateChanged?.Invoke(); } catch { }
    }

    public void Dispose()
    {
        try { StopHostShareAsync().GetAwaiter().GetResult(); } catch { }
        try { StopClientBridgeAsync().GetAwaiter().GetResult(); } catch { }
    }
}
