using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Models.Minecraft;
using DimoxLauncher.Services.Minecraft;

namespace DimoxLauncher.Services;

/// <summary>
/// Finds and inspects Java runtimes without relying on Windows-only APIs, and checks them
/// against the version requirement declared by Mojang or inferred from the release.
/// </summary>
public sealed class JavaService
{
    private static readonly Regex PropertyPattern = new(@"^\s*([A-Za-z0-9_.]+)\s*=\s*(.+?)\s*$", RegexOptions.Compiled);
    private static readonly Regex VersionPattern = new(@"^(?:(\d+)(?:\.(\d+))?(?:\.(\d+))?)?", RegexOptions.Compiled);
    private readonly SettingsService _settings;
    private readonly MinecraftVersionService _minecraft;
    private readonly IAppLogger _logger;
    private readonly SemaphoreSlim _detectGate = new(1, 1);
    private List<JavaRuntime> _runtimeCache = new();
    private DateTime _detectedUtc = DateTime.MinValue;

    public JavaService(SettingsService settings, MinecraftVersionService minecraft, IAppLogger logger)
    {
        _settings = settings;
        _minecraft = minecraft;
        _logger = logger;
    }

    public async Task<IReadOnlyList<JavaRuntime>> DetectAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        if (!force && _runtimeCache.Count > 0 && DateTime.UtcNow - _detectedUtc < TimeSpan.FromMinutes(5))
            return _runtimeCache;

        await _detectGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!force && _runtimeCache.Count > 0 && DateTime.UtcNow - _detectedUtc < TimeSpan.FromMinutes(5))
                return _runtimeCache;

            var candidates = DiscoverCandidatePaths();
            var runtimes = new List<JavaRuntime>();
            var gate = new SemaphoreSlim(4, 4);
            var tasks = candidates.Select(async path =>
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    var runtime = await InspectAsync(path, cancellationToken).ConfigureAwait(false);
                    if (runtime is not null)
                    {
                        lock (runtimes)
                            runtimes.Add(runtime);
                    }
                }
                finally
                {
                    gate.Release();
                }
            });
            await Task.WhenAll(tasks).ConfigureAwait(false);

            _runtimeCache = runtimes
                .GroupBy(r => r.Home, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderByDescending(r => r.MajorVersion).First())
                .OrderByDescending(r => r.MajorVersion)
                .ThenBy(r => r.Vendor, StringComparer.OrdinalIgnoreCase)
                .ToList();
            _detectedUtc = DateTime.UtcNow;
            _logger.Info($"Detected {_runtimeCache.Count} Java runtime(s).", "Java");
            return _runtimeCache;
        }
        finally
        {
            _detectGate.Release();
        }
    }

    public async Task<JavaRuntime?> InspectAsync(string executableOrHome, CancellationToken cancellationToken = default)
    {
        var executable = NormalizeExecutable(executableOrHome);
        if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable))
            return null;

        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        startInfo.ArgumentList.Add("-XshowSettings:properties");
        startInfo.ArgumentList.Add("-version");

        try
        {
            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
                return null;

            var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));

            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(true); } catch { }
                if (cancellationToken.IsCancellationRequested)
                    throw;
                _logger.Warning($"Java inspection timed out: {executable}", "Java");
                return null;
            }

            var output = (await stdout.ConfigureAwait(false)) + "\n" + (await stderr.ConfigureAwait(false));
            var properties = ParseProperties(output);
            var rawVersion = properties.GetValueOrDefault("java.version", string.Empty);
            var major = ParseMajor(rawVersion);
            var home = properties.GetValueOrDefault("java.home", string.Empty);
            if (string.IsNullOrWhiteSpace(home))
                home = Path.GetDirectoryName(Path.GetDirectoryName(executable) ?? executable) ?? executable;
            var vendor = NormalizeVendor(properties.GetValueOrDefault("java.vendor", string.Empty));
            var arch = properties.GetValueOrDefault("os.arch", System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString());
            var model = properties.GetValueOrDefault("sun.arch.data.model", string.Empty);

            return new JavaRuntime
            {
                ExecutablePath = executable,
                Home = AppPaths.NormalizePath(home),
                Version = rawVersion,
                MajorVersion = major,
                Vendor = vendor,
                Architecture = arch,
                Is64Bit = model == "64" || arch.Contains("64", StringComparison.OrdinalIgnoreCase)
            };
        }
        catch (Exception ex)
        {
            _logger.Debug($"Could not inspect Java at {executableOrHome}: {ex.Message}", "Java");
            return null;
        }
    }

    public async Task<JavaRuntime?> FindCompatibleAsync(int requiredMajor, string? preferredPath = null,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(preferredPath))
        {
            var preferred = await InspectAsync(preferredPath, cancellationToken).ConfigureAwait(false);
            if (preferred is not null && preferred.MajorVersion >= requiredMajor)
                return preferred;
        }

        if (!string.IsNullOrWhiteSpace(_settings.Settings.DefaultJavaPath))
        {
            var configured = await InspectAsync(_settings.Settings.DefaultJavaPath, cancellationToken).ConfigureAwait(false);
            if (configured is not null && configured.MajorVersion >= requiredMajor)
                return configured;
        }

        var detected = await DetectAsync(false, cancellationToken).ConfigureAwait(false);
        return detected
                   .Where(r => r.MajorVersion >= requiredMajor)
                   .OrderBy(r => r.MajorVersion)
                   .ThenByDescending(r => r.Is64Bit)
                   .FirstOrDefault()
               ?? detected.OrderByDescending(r => r.MajorVersion).FirstOrDefault();
    }

    public int GetRequiredMajor(ResolvedMinecraftVersion version, string? versionId = null)
        => GetRequirement(version, versionId).MajorVersion;

    /// <summary>Quick requirement estimate from a Minecraft id before version metadata is fetched.</summary>
    public JavaRequirement GetExpectedRequirement(string minecraftVersion)
    {
        var parsed = ParseMinecraftVersion(minecraftVersion);
        if (parsed is not null)
        {
            var (major, minor, patch) = parsed.Value;
            return new JavaRequirement(RequiredForMinecraft(major, minor, patch), "inferred from the Minecraft version");
        }
        return new JavaRequirement(21, "default requirement for modern versions");
    }

    public JavaRequirement GetRequirement(ResolvedMinecraftVersion version, string? versionId = null)
    {
        if (version.JavaVersion is { MajorVersion: > 0 } declared)
            return new JavaRequirement(declared.MajorVersion, "declared by the official version metadata");

        var id = versionId ?? version.Id;
        var parsed = ParseMinecraftVersion(id);
        if (parsed is not null)
        {
            var (major, minor, patch) = parsed.Value;
            var required = RequiredForMinecraft(major, minor, patch);
            return new JavaRequirement(required, "inferred from the Minecraft version");
        }

        if (version.ReleaseTime is { } released)
        {
            var required = released < new DateTime(2021, 6, 1) ? 8
                : released < new DateTime(2021, 11, 30) ? 16
                : released < new DateTime(2024, 4, 23) ? 17
                : 21;
            return new JavaRequirement(required, "inferred from the release date");
        }

        return new JavaRequirement(17, "default requirement");
    }

    public JavaCompatibility Validate(JavaRuntime? runtime, JavaRequirement requirement)
    {
        if (runtime is null)
        {
            return JavaCompatibility.Fail(
                Loc.F("Java.NoCompatible", JavaGuidance.ForMajor(requirement.MajorVersion)));
        }

        if (runtime.MajorVersion > 0 && runtime.MajorVersion < requirement.MajorVersion)
        {
            return JavaCompatibility.Fail(
                Loc.F("Java.RequiresNewer", requirement.MajorVersion, runtime.DisplayName,
                    JavaGuidance.ForMajor(requirement.MajorVersion)));
        }

        if (!runtime.Is64Bit && requirement.MajorVersion >= 17)
        {
            return JavaCompatibility.Fail(
                Loc.F("Java.Bit64Required", requirement.MajorVersion >= 21 ? "1.20.5+" : "1.17+",
                    runtime.FullLabel));
        }

        if (runtime.MajorVersion > requirement.MajorVersion + 4 && requirement.MajorVersion <= 17)
        {
            return JavaCompatibility.Ok(
                Loc.F("Java.TooNew", runtime.DisplayName, requirement.MajorVersion));
        }

        return JavaCompatibility.Ok();
    }

    public async Task<(JavaRuntime? Runtime, JavaCompatibility Compatibility)> ResolveForVersionAsync(
        int requiredMajor, string? preferredPath, CancellationToken cancellationToken = default)
    {
        var runtime = await FindCompatibleAsync(requiredMajor, preferredPath, cancellationToken).ConfigureAwait(false);
        var requirement = new JavaRequirement(requiredMajor, "version requirement");
        return (runtime, Validate(runtime, requirement));
    }

    public static string GetJavaExecutableName() => OperatingSystem.IsWindows() ? "java.exe" : "java";

    private static string? NormalizeExecutable(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var path = AppPaths.NormalizePath(value);
        if (Directory.Exists(path))
        {
            var exe = Path.Combine(path, "bin", GetJavaExecutableName());
            if (File.Exists(exe)) return exe;
            exe = Path.Combine(path, "Contents", "Home", "bin", GetJavaExecutableName());
            if (File.Exists(exe)) return exe;
            var javaw = Path.Combine(path, "bin", "javaw.exe");
            if (File.Exists(javaw)) return javaw;
        }
        if (File.Exists(path)) return path;
        return null;
    }

    private HashSet<string> DiscoverCandidatePaths()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? path)
        {
            var executable = NormalizeExecutable(path ?? string.Empty);
            if (executable is not null)
                result.Add(executable);
        }

        Add(_settings.Settings.DefaultJavaPath);
        Add(Environment.GetEnvironmentVariable("JAVA_HOME"));

        var pathVariable = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathVariable))
        {
            foreach (var entry in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    if (Directory.Exists(entry))
                        Add(Path.Combine(entry, GetJavaExecutableName()));
                }
                catch { }
            }
        }

        var roots = new List<string>();
        void AddRoot(Environment.SpecialFolder folder, string relative)
        {
            var basePath = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(basePath))
                roots.Add(Path.Combine(basePath, relative));
        }

        if (OperatingSystem.IsWindows())
        {
            foreach (var relative in new[]
                     {
                         "Java", "Eclipse Adoptium", "Microsoft", "Zulu", "Amazon Corretto",
                         "BellSoft", "Semeru", "AdoptOpenJDK", "ojdkbuild", "RedHat", "JetBrains\\Runtime"
                     })
            {
                AddRoot(Environment.SpecialFolder.ProgramFiles, relative);
                AddRoot(Environment.SpecialFolder.ProgramFilesX86, relative);
            }
            AddRoot(Environment.SpecialFolder.LocalApplicationData, "Programs\\Eclipse Adoptium");
            AddRoot(Environment.SpecialFolder.LocalApplicationData, "Programs\\Microsoft");
            AddRoot(Environment.SpecialFolder.UserProfile, ".jdks");
            AddRoot(Environment.SpecialFolder.UserProfile, "scoop\\apps\\openjdk\\current");
            AddRoot(Environment.SpecialFolder.UserProfile, ".gradle\\jdks");
        }
        else if (OperatingSystem.IsMacOS())
        {
            foreach (var basePath in new[]
                     {
                         "/Library/Java/JavaVirtualMachines",
                         "/System/Volumes/Data/Library/Java/JavaVirtualMachines",
                         Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library/Java/JavaVirtualMachines"),
                         "/opt/homebrew/opt", "/usr/local/opt"
                     })
                roots.Add(basePath);
        }
        else
        {
            roots.Add("/usr/lib/jvm");
            roots.Add("/usr/java");
            roots.Add("/opt/java");
            roots.Add("/opt/jdk");
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".sdkman/candidates/java"));
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".jdks"));
        }

        roots.Add(_minecraft.RuntimeDirectory);

        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var child in Directory.EnumerateDirectories(root))
                {
                    Add(child);
                    var depth = root == _minecraft.RuntimeDirectory ? 4 : 2;
                    foreach (var descendant in EnumerateJavaHomes(child, depth))
                        Add(descendant);
                }
                foreach (var executable in Directory.EnumerateFiles(root, GetJavaExecutableName(), SearchOption.TopDirectoryOnly))
                    Add(executable);
            }
            catch (Exception ex)
            {
                _logger.Debug($"Java scan skipped {root}: {ex.Message}", "Java");
            }
        }

        return result;
    }

    private static IEnumerable<string> EnumerateJavaHomes(string directory, int depth)
    {
        if (depth <= 0) yield break;
        IEnumerable<string> children;
        try { children = Directory.EnumerateDirectories(directory); }
        catch { yield break; }

        foreach (var child in children)
        {
            var name = Path.GetFileName(child);
            if (name.Equals("bin", StringComparison.OrdinalIgnoreCase))
            {
                var exe = Path.Combine(child, GetJavaExecutableName());
                if (File.Exists(exe)) yield return exe;
                continue;
            }

            var direct = Path.Combine(child, "bin", GetJavaExecutableName());
            if (File.Exists(direct)) yield return direct;
            var jre = Path.Combine(child, "jre", "bin", GetJavaExecutableName());
            if (File.Exists(jre)) yield return jre;
            var mac = Path.Combine(child, "Contents", "Home", "bin", GetJavaExecutableName());
            if (File.Exists(mac)) yield return mac;

            if (name.Equals("Contents", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Home", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("java-", StringComparison.OrdinalIgnoreCase) ||
                char.IsDigit(name.FirstOrDefault()))
            {
                foreach (var nested in EnumerateJavaHomes(child, depth - 1))
                    yield return nested;
            }
        }
    }

    private static Dictionary<string, string> ParseProperties(string output)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            var match = PropertyPattern.Match(line);
            if (match.Success)
                result[match.Groups[1].Value] = match.Groups[2].Value;
        }
        return result;
    }

    private static int ParseMajor(string version)
    {
        if (string.IsNullOrWhiteSpace(version)) return 0;
        if (version.StartsWith("1.", StringComparison.Ordinal))
        {
            var rest = version[2..];
            var dot = rest.IndexOf('.');
            var legacy = dot >= 0 ? rest[..dot] : rest;
            return int.TryParse(legacy, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
        }

        var match = VersionPattern.Match(version);
        return match.Success && int.TryParse(match.Groups[1].Value, out var major) ? major : 0;
    }

    private static string NormalizeVendor(string vendor)
    {
        if (string.IsNullOrWhiteSpace(vendor)) return "Unknown";
        if (vendor.Contains("Adoptium", StringComparison.OrdinalIgnoreCase) || vendor.Contains("AdoptOpenJDK", StringComparison.OrdinalIgnoreCase))
            return "Adoptium";
        if (vendor.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)) return "Microsoft";
        if (vendor.Contains("Oracle", StringComparison.OrdinalIgnoreCase)) return "Oracle";
        if (vendor.Contains("Azul", StringComparison.OrdinalIgnoreCase)) return "Azul";
        if (vendor.Contains("Amazon", StringComparison.OrdinalIgnoreCase)) return "Corretto";
        if (vendor.Contains("BellSoft", StringComparison.OrdinalIgnoreCase)) return "Liberica";
        if (vendor.Contains("IBM", StringComparison.OrdinalIgnoreCase) || vendor.Contains("Semeru", StringComparison.OrdinalIgnoreCase)) return "Semeru";
        if (vendor.Contains("Eclipse", StringComparison.OrdinalIgnoreCase)) return "Eclipse";
        if (vendor.Contains("Red Hat", StringComparison.OrdinalIgnoreCase)) return "Red Hat";
        return vendor.Length > 40 ? vendor[..40] : vendor;
    }

    private static (int Major, int Minor, int Patch)? ParseMinecraftVersion(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || !id.StartsWith("1.", StringComparison.Ordinal))
            return null;
        var parts = id.Split('.');
        if (parts.Length < 2) return null;
        if (!int.TryParse(parts[1], out var minor)) return null;
        var patch = 0;
        if (parts.Length >= 3)
        {
            var digits = new string(parts[2].TakeWhile(char.IsDigit).ToArray());
            int.TryParse(digits, out patch);
        }
        return (1, minor, patch);
    }

    private static int RequiredForMinecraft(int major, int minor, int patch)
    {
        if (major != 1) return 21;
        if (minor > 20) return 21;
        if (minor == 20) return patch >= 5 ? 21 : 17;
        if (minor == 17) return 16;
        if (minor >= 18) return 17;
        return 8;
    }
}
