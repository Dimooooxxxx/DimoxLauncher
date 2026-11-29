using System.Net;
using System.Text.Json;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Utilities;

namespace DimoxLauncher.Services.Minecraft;

/// <summary>
/// Reads and writes Minecraft's servers.dat (uncompressed NBT) while keeping an extra
/// launcher-side description file. Unknown NBT fields are preserved on save.
/// </summary>
public sealed class ServerListService
{
    private const string ServersFileName = "servers.dat";
    private const string DescriptionFileName = "dimox-servers.json";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly IAppLogger _logger;

    public ServerListService(IAppLogger logger) => _logger = logger;

    public Task<List<ServerEntry>> LoadAsync(Installation installation, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var gameDirectory = installation.GameDirectory;
            var descriptions = LoadDescriptions(gameDirectory);
            var serversFile = Path.Combine(gameDirectory, ServersFileName);
            var result = new List<ServerEntry>();
            if (!File.Exists(serversFile)) return result;

            try
            {
                NbtCompound root;
                try
                {
                    root = NbtFile.Read(serversFile);
                }
                catch (InvalidDataException)
                {
                    // Fallback for servers.dat files created before big-endian NBT serialization was fixed.
                    root = NbtFile.ReadLegacyLittleEndian(serversFile);
                }

                var list = root.GetList("servers");
                if (list is null) return result;
                foreach (var tag in list.Items)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (tag is not NbtCompound server) continue;
                    var name = server.GetString("name") ?? Loc.T("Servers.Unknown");
                    var address = server.GetString("ip") ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(address)) continue;
                    var description = descriptions.FirstOrDefault(item =>
                                          item.Address.Equals(address, StringComparison.OrdinalIgnoreCase))
                                      ?.Description ?? string.Empty;
                    result.Add(new ServerEntry
                    {
                        Name = name,
                        Address = address,
                        Description = description,
                        IconBase64 = server.GetString("icon"),
                        IsExisting = true,
                        Original = server.DeepClone()
                    });
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"Could not read servers.dat for {installation.Name}.", ex, "Servers");
                throw new InvalidDataException(Loc.T("Servers.Error.Read"), ex);
            }

            return result;
        }, cancellationToken);
    }

    public Task SaveAsync(Installation installation, IReadOnlyList<ServerEntry> servers,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var gameDirectory = installation.GameDirectory;
            Directory.CreateDirectory(gameDirectory);

            var root = new NbtCompound();
            var list = new NbtList { ElementType = NbtTagType.Compound };
            foreach (var server in servers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var compound = server.Original?.DeepClone() ?? new NbtCompound();
                compound["name"] = new NbtString(server.Name.Trim());
                compound["ip"] = new NbtString(NormalizeAddress(server.Address));
                if (string.IsNullOrWhiteSpace(server.IconBase64))
                    compound.Children.Remove("icon");
                else
                    compound["icon"] = new NbtString(server.IconBase64);
                list.Items.Add(compound);
            }

            root["servers"] = list;
            var serversFile = Path.Combine(gameDirectory, ServersFileName);
            NbtFile.Write(serversFile, root, gzip: false);
            SaveDescriptions(gameDirectory, servers);
            _logger.Info($"Saved {servers.Count} server(s) for {installation.Name}.", "Servers");
        }, cancellationToken);
    }

    public static ServerAddressValidation ValidateAddress(string? address)
    {
        var input = (address ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(input))
            return new ServerAddressValidation(false, string.Empty, "Servers.Error.AddressEmpty");
        if (input.Contains("://", StringComparison.Ordinal) ||
            input.Any(char.IsWhiteSpace) ||
            input.Contains('/') || input.Contains('\\'))
            return new ServerAddressValidation(false, string.Empty, "Servers.Error.AddressInvalid");

        string host;
        var port = 25565;
        var explicitPort = false;
        if (input.StartsWith('['))
        {
            var end = input.IndexOf(']');
            if (end < 0) return new ServerAddressValidation(false, string.Empty, "Servers.Error.AddressInvalid");
            host = input[1..end];
            if (end + 1 < input.Length)
            {
                if (input[end + 1] != ':' ||
                    !int.TryParse(input[(end + 2)..], out port))
                    return new ServerAddressValidation(false, string.Empty, "Servers.Error.PortInvalid");
                explicitPort = true;
            }
        }
        else
        {
            var colon = input.LastIndexOf(':');
            if (colon > 0 && input.Count(c => c == ':') == 1)
            {
                host = input[..colon];
                if (!int.TryParse(input[(colon + 1)..], out port))
                    return new ServerAddressValidation(false, string.Empty, "Servers.Error.PortInvalid");
                explicitPort = true;
            }
            else
            {
                host = input;
            }
        }

        if (string.IsNullOrWhiteSpace(host))
            return new ServerAddressValidation(false, string.Empty, "Servers.Error.AddressEmpty");
        if (port is < 1 or > 65535)
            return new ServerAddressValidation(false, string.Empty, "Servers.Error.PortRange");
        if (!IPAddress.TryParse(host, out _) && Uri.CheckHostName(host) == UriHostNameType.Unknown)
            return new ServerAddressValidation(false, string.Empty, "Servers.Error.AddressInvalid");

        var normalized = host.Contains(':')
            ? $"[{host}]" + (explicitPort ? $":{port}" : string.Empty)
            : host + (explicitPort ? $":{port}" : string.Empty);
        return new ServerAddressValidation(true, normalized, null);
    }

    private static string NormalizeAddress(string address)
    {
        var validation = ValidateAddress(address);
        return validation.IsValid ? validation.NormalizedAddress : address.Trim();
    }

    private static List<DescriptionEntry> LoadDescriptions(string gameDirectory)
    {
        try
        {
            var path = Path.Combine(gameDirectory, DescriptionFileName);
            if (!File.Exists(path)) return new List<DescriptionEntry>();
            return JsonSerializer.Deserialize<List<DescriptionEntry>>(File.ReadAllText(path), JsonOptions)
                   ?? new List<DescriptionEntry>();
        }
        catch
        {
            return new List<DescriptionEntry>();
        }
    }

    private void SaveDescriptions(string gameDirectory, IEnumerable<ServerEntry> servers)
    {
        try
        {
            var entries = servers.Select(server => new DescriptionEntry
            {
                Name = server.Name.Trim(),
                Address = NormalizeAddress(server.Address),
                Description = server.Description.Trim()
            }).ToList();
            File.WriteAllText(Path.Combine(gameDirectory, DescriptionFileName),
                JsonSerializer.Serialize(entries, JsonOptions));
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not save server descriptions: {ex.Message}", "Servers");
        }
    }

    private sealed class DescriptionEntry
    {
        public string Name { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
    }
}
