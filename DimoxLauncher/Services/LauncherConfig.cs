using System.Text.Json;

namespace DimoxLauncher.Services;

/// <summary>
/// Local, user-editable launcher configuration. The file is intentionally not embedded
/// or committed to source control: it holds the user's Microsoft Entra application ID.
/// </summary>
public sealed class LauncherConfig
{
    public MicrosoftAuthOptions MicrosoftAuth { get; set; } = new();
    public CurseForgeOptions CurseForge { get; set; } = new();

    public static LauncherConfig Load()
    {
        foreach (var path in CandidatePaths())
        {
            try
            {
                if (!File.Exists(path)) continue;
                var json = File.ReadAllText(path);
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var config = JsonSerializer.Deserialize<LauncherConfig>(json, options);
                if (config is not null) return config;
            }
            catch
            {
                // A malformed local file must never prevent the launcher from starting.
            }
        }

        return new LauncherConfig();
    }

    private static IEnumerable<string> CandidatePaths()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var directory = new DirectoryInfo(start);
            for (var depth = 0; depth < 5 && directory is not null; depth++)
            {
                var candidate = Path.Combine(directory.FullName, "appsettings.Local.json");
                if (seen.Add(candidate))
                    yield return candidate;
                directory = directory.Parent;
            }
        }
    }
}

public sealed class MicrosoftAuthOptions
{
    public string ClientId { get; set; } = string.Empty;
    public string Authority { get; set; } = "https://login.microsoftonline.com/consumers";
}

public sealed class CurseForgeOptions
{
    public string ApiKey { get; set; } = string.Empty;
}
