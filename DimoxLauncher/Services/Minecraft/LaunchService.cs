using System.Diagnostics;
using System.Globalization;
using System.Text;
using DimoxLauncher.Database;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Models.Minecraft;

namespace DimoxLauncher.Services.Minecraft;

public sealed record AccountSession(string Username, string Uuid, string AccessToken, string? Xuid, SkinModel SkinModel);

public sealed class MinecraftLaunchSession
{
    internal MinecraftLaunchSession(Process process, string logFilePath, Task<int> completion)
    {
        Process = process;
        LogFilePath = logFilePath;
        Completion = completion;
    }

    public Process Process { get; }
    public string LogFilePath { get; }
    public Task<int> Completion { get; }
    public string? CrashHint { get; internal set; }
    public int? ExitCode { get; internal set; }

    public void Stop()
    {
        try
        {
            if (!Process.HasExited)
                Process.Kill(true);
        }
        catch { }
    }
}

/// <summary>
/// Builds the official Java launch command with Microsoft session placeholders and starts
/// Minecraft with output captured to a per-session log file.
/// </summary>
public sealed class LaunchService
{
    private readonly MinecraftVersionService _versions;
    private readonly JavaService _java;
    private readonly SettingsService _settings;
    private readonly TokenProtector _protector;
    private readonly InstallationRepository _installations;
    private readonly IAppLogger _logger;

    /// <summary>Raised when a Minecraft process starts.</summary>
    public event Action<Installation>? GameSessionStarted;

    /// <summary>Raised for each stdout/stderr line emitted by a running Minecraft process.</summary>
    public event Action<Installation, string>? GameOutputLine;

    /// <summary>Raised when a Minecraft process exits.</summary>
    public event Action<Installation>? GameSessionEnded;

    public LaunchService(MinecraftVersionService versions, JavaService java, SettingsService settings,
        TokenProtector protector, InstallationRepository installations, IAppLogger logger)
    {
        _versions = versions;
        _java = java;
        _settings = settings;
        _protector = protector;
        _installations = installations;
        _logger = logger;
    }

    public AccountSession CreateSession(Account account)
    {
        // Offline profiles never had a Microsoft session: Minecraft expects a non-empty
        // access token placeholder and the deterministic OfflinePlayer UUID.
        if (account.IsOffline)
        {
            var username = account.Username.Trim();
            if (string.IsNullOrWhiteSpace(username))
                throw new AuthenticationRequiredException(Loc.T("Launch.OfflineNameInvalid"));
            var offlineUuid = string.IsNullOrWhiteSpace(account.Uuid)
                ? Account.ComputeOfflineUuid(username)
                : account.Uuid;
            return new AccountSession(username, offlineUuid, "0", null, account.SkinModel);
        }

        if (string.IsNullOrWhiteSpace(account.EncryptedAccessToken))
            throw new AuthenticationRequiredException(Loc.T("Launch.SignInRequired"));

        if (account.AccessTokenExpiresUtc is { } expiry && expiry <= DateTime.UtcNow.AddSeconds(30))
            throw new AuthenticationRequiredException(Loc.T("Launch.SessionExpired"));

        var token = _protector.Unprotect(account.EncryptedAccessToken);
        if (string.IsNullOrWhiteSpace(token))
            throw new AuthenticationRequiredException(Loc.T("Launch.SessionUnreadable"));

        return new AccountSession(account.Username, account.Uuid, token, account.Xuid, account.SkinModel);
    }

    public async Task<MinecraftLaunchSession> StartAsync(Installation installation, AccountSession accountSession,
        CancellationToken cancellationToken = default, string? quickPlayMultiplayerAddress = null)
    {
        if (!installation.IsEnabled)
            throw new LaunchValidationException(Loc.T("Launch.Disabled"));

        var versionId = string.IsNullOrWhiteSpace(installation.VersionId)
            ? installation.MinecraftVersion
            : installation.VersionId;
        if (string.IsNullOrWhiteSpace(versionId))
            throw new LaunchValidationException(Loc.T("Launch.NoVersion"));

        var cleanQuickPlay = string.IsNullOrWhiteSpace(quickPlayMultiplayerAddress)
            ? null
            : quickPlayMultiplayerAddress.Trim();

        var features = new MinecraftFeatures
        {
            HasCustomResolution = _settings.Settings.LaunchWidth > 0 && _settings.Settings.LaunchHeight > 0,
            ResolutionWidth = _settings.Settings.LaunchWidth,
            ResolutionHeight = _settings.Settings.LaunchHeight,
            QuickPlayPath = Path.Combine(installation.GameDirectory, "quickplay"),
            IsQuickPlayMultiplayer = cleanQuickPlay is not null,
            QuickPlayMultiplayer = cleanQuickPlay
        };

        var version = await _versions.ResolveAsync(versionId, features, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(version.MainClass))
            throw new LaunchValidationException(Loc.T("Launch.NoMainClass"));

        var validation = await _versions.ValidateInstallationAsync(versionId, cancellationToken).ConfigureAwait(false);
        if (!validation.IsComplete)
            throw new LaunchValidationException(
                Loc.F("Launch.Incomplete", validation.Summary));

        var requirement = _java.GetRequirement(version, installation.MinecraftVersion);
        var javaRuntime = await _java.FindCompatibleAsync(requirement.MajorVersion, installation.JavaPath, cancellationToken)
            .ConfigureAwait(false);
        var compatibility = _java.Validate(javaRuntime, requirement);
        if (!compatibility.IsCompatible)
            throw new JavaIncompatibleException(compatibility.Error ?? Loc.T("Launch.NoCompatibleJava"));
        if (javaRuntime is null)
            throw new JavaIncompatibleException(Loc.T("Launch.NoJava"));

        var gameDirectory = installation.GameDirectory;
        if (string.IsNullOrWhiteSpace(gameDirectory))
            gameDirectory = SettingsServiceDirectoryFallback(installation);
        Directory.CreateDirectory(gameDirectory);
        Directory.CreateDirectory(Path.Combine(gameDirectory, "logs"));
        var nativesDirectory = _versions.GetNativesDirectory(version.Id);
        Directory.CreateDirectory(nativesDirectory);
        if (version.NativeLibraries.Count > 0 && !HasTopLevelNativeBinary(nativesDirectory))
        {
            MinecraftInstallService.ExtractNativesToDirectory(version, _versions.LibrariesDirectory, nativesDirectory,
                _logger, cancellationToken);
        }

        var classpath = version.ClasspathLibraries
            .Select(l => l.GetPath(_versions.LibrariesDirectory))
            .ToList();
        classpath.Add(_versions.GetClientJarPath(version.JarId));
        classpath = classpath.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var substitutions = _versions.CreateBaseSubstitutions(version, gameDirectory, accountSession.Username, accountSession.Uuid,
            accountSession.AccessToken, accountSession.Xuid, _settings.Settings.LaunchWidth, _settings.Settings.LaunchHeight);
        substitutions["${classpath}"] = string.Join(Path.PathSeparator, classpath);
        if (cleanQuickPlay is not null)
            substitutions["${quickPlayMultiplayer}"] = cleanQuickPlay;

        var arguments = new List<string>
        {
            $"-Xms{Math.Max(256, installation.MinMemoryMb)}M",
            $"-Xmx{Math.Max(installation.MinMemoryMb, installation.MaxMemoryMb)}M",
            "-Dminecraft.launcher.brand=DimoxLauncher",
            "-Dminecraft.launcher.version=1.2.0"
        };

        foreach (var argument in SplitArguments(installation.JvmArguments))
            arguments.Add(argument);

        foreach (var argument in ResolveArguments(version.JvmArguments, features))
            arguments.Add(Substitute(argument, substitutions));

        if (version.Logging?.Client is { Argument: not null } logging)
        {
            var logConfig = _versions.GetLogConfigPath(logging.FileId);
            if (File.Exists(logConfig))
                arguments.Add(logging.Argument.Replace("${path}", logConfig, StringComparison.Ordinal));
        }

        if (!string.IsNullOrWhiteSpace(_settings.Settings.DefaultJvmArguments))
        {
            foreach (var argument in SplitArguments(_settings.Settings.DefaultJvmArguments))
                arguments.Add(Substitute(argument, substitutions));
        }

        if (!arguments.Contains("-cp", StringComparer.Ordinal) &&
            !arguments.Contains("--class-path", StringComparer.Ordinal))
        {
            arguments.Add("-cp");
            arguments.Add(string.Join(Path.PathSeparator, classpath));
        }
        arguments.Add(version.MainClass);

        if (version.UsesModernArguments)
        {
            foreach (var argument in ResolveArguments(version.GameArguments, features))
                arguments.Add(Substitute(argument, substitutions));
        }
        else if (!string.IsNullOrWhiteSpace(version.LegacyArguments))
        {
            foreach (var argument in SplitArguments(version.LegacyArguments))
                arguments.Add(Substitute(argument, substitutions));
        }

        if (_settings.Settings.LaunchFullscreen)
            arguments.Add("--fullscreen");

        foreach (var argument in SplitArguments(installation.GameArguments))
            arguments.Add(Substitute(argument, substitutions));

        if (!string.IsNullOrWhiteSpace(_settings.Settings.DefaultGameArguments))
        {
            foreach (var argument in SplitArguments(_settings.Settings.DefaultGameArguments))
                arguments.Add(Substitute(argument, substitutions));
        }

        if (cleanQuickPlay is not null &&
            !arguments.Contains("--quickPlayMultiplayer", StringComparer.Ordinal) &&
            !arguments.Contains("--server", StringComparer.Ordinal))
        {
            if (SupportsQuickPlay(installation.MinecraftVersion))
            {
                arguments.Add("--quickPlayMultiplayer");
                arguments.Add(cleanQuickPlay);
            }
            else
            {
                var (host, port) = SplitServerAddress(cleanQuickPlay);
                if (!string.IsNullOrWhiteSpace(host))
                {
                    arguments.Add("--server");
                    arguments.Add(host);
                    if (!string.IsNullOrWhiteSpace(port))
                    {
                        arguments.Add("--port");
                        arguments.Add(port);
                    }
                }
            }
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = javaRuntime.ExecutablePath,
            WorkingDirectory = gameDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        var logPath = Path.Combine(gameDirectory, "logs", $"dimox-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.log");
        var redacted = string.Join(' ', arguments.Select(a => Redact(a, accountSession.AccessToken)));
        var header = new StringBuilder()
            .AppendLine("DimoxLauncher launch log")
            .AppendLine($"Started: {DateTime.Now:O}")
            .AppendLine($"Version: {version.Id} ({version.Type})")
            .AppendLine($"Java: {javaRuntime.FullLabel} at {javaRuntime.ExecutablePath}")
            .AppendLine($"Memory: {installation.MinMemoryMb}–{installation.MaxMemoryMb} MB")
            .AppendLine($"Game directory: {gameDirectory}")
            .AppendLine($"Command: \"{javaRuntime.ExecutablePath}\" {redacted}")
            .AppendLine(new string('-', 72))
            .ToString();

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        try
        {
            if (!process.Start())
                throw new LaunchValidationException(Loc.T("Launch.StartFailed"));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception)
        {
            process.Dispose();
            throw new JavaIncompatibleException(Loc.F("Launch.JavaStartFailed", ex.Message));
        }

        installation.LastPlayedUtc = DateTime.UtcNow;
        try { await _installations.SaveAsync(installation, cancellationToken).ConfigureAwait(false); }
        catch (Exception ex) { _logger.Warning($"Could not record last launch time: {ex.Message}", "Launch"); }

        _logger.Info($"Minecraft starting: {version.Id}, PID {process.Id}, Java {javaRuntime.MajorVersion}.", "Launch");
        try { GameSessionStarted?.Invoke(installation); } catch { }

        var startedUtc = DateTime.UtcNow;
        MinecraftLaunchSession? launchSession = null;
        var completion = Task.Run(async () =>
        {
            var exitCode = await PumpOutputAsync(process, logPath, header, line =>
            {
                try { GameOutputLine?.Invoke(installation, line); } catch { }
            }, cancellationToken).ConfigureAwait(false);
            try { GameSessionEnded?.Invoke(installation); } catch { }
            var hint = AnalyzeExit(exitCode, logPath, javaRuntime, requirement.MajorVersion);
            if (launchSession is not null)
            {
                launchSession.ExitCode = exitCode;
                launchSession.CrashHint = hint;
            }
            try
            {
                await _installations.RecordLaunchAsync(installation.Id, startedUtc, DateTime.UtcNow, exitCode)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.Warning($"Could not record launch history: {ex.Message}", "Launch");
            }

            if (exitCode == 0)
                _logger.Info($"Minecraft exited normally. Log: {logPath}", "Launch");
            else
                _logger.Warning($"Minecraft exited with code {exitCode}. {hint ?? string.Empty} Log: {logPath}", "Launch");
            return exitCode;
        });

        launchSession = new MinecraftLaunchSession(process, logPath, completion);
        _ = completion.ContinueWith(task =>
        {
            if (task.IsCompletedSuccessfully)
            {
                launchSession.ExitCode = task.Result;
                launchSession.CrashHint ??= AnalyzeExit(task.Result, logPath, javaRuntime, requirement.MajorVersion);
            }
            else
            {
                launchSession.ExitCode = -1;
                launchSession.CrashHint ??= Loc.T("Launch.Crash.Unknown");
            }
            try { process.Dispose(); } catch { }
        }, TaskScheduler.Default);
        return launchSession;
    }

    private static bool HasTopLevelNativeBinary(string nativesDirectory)
    {
        if (!Directory.Exists(nativesDirectory)) return false;
        return Directory.EnumerateFiles(nativesDirectory).Any(file =>
        {
            var ext = Path.GetExtension(file);
            return ext.Equals(".dll", StringComparison.OrdinalIgnoreCase) ||
                   ext.Equals(".so", StringComparison.OrdinalIgnoreCase) ||
                   ext.Equals(".dylib", StringComparison.OrdinalIgnoreCase) ||
                   ext.Equals(".jnilib", StringComparison.OrdinalIgnoreCase);
        });
    }

    private string SettingsServiceDirectoryFallback(Installation installation)
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DimoxLauncher", "instances", installation.Id);

    private static IEnumerable<string> ResolveArguments(IEnumerable<MinecraftArgument> arguments, MinecraftFeatures features)
    {
        foreach (var argument in arguments)
        {
            if (!MinecraftRuleEvaluator.IsAllowed(argument.Rules, features))
                continue;
            foreach (var value in argument.Values)
                yield return value;
        }
    }

    private static string Substitute(string value, IReadOnlyDictionary<string, string> substitutions)
    {
        foreach (var (key, replacement) in substitutions)
        {
            if (value.Contains(key, StringComparison.Ordinal))
                value = value.Replace(key, replacement, StringComparison.Ordinal);
        }
        return value;
    }

    private static string Redact(string value, string accessToken)
    {
        if (string.IsNullOrEmpty(accessToken)) return value;
        if (value.Contains(accessToken, StringComparison.Ordinal))
            value = value.Replace(accessToken, "***", StringComparison.Ordinal);
        return value;
    }

    /// <summary>Splits a user-supplied argument string while respecting quotes.</summary>
    public static List<string> SplitArguments(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return result;

        var current = new StringBuilder();
        var quote = '\0';
        var escaped = false;
        foreach (var c in text)
        {
            if (escaped)
            {
                current.Append(c);
                escaped = false;
                continue;
            }

            if (c == '\\' && quote == '"')
            {
                escaped = true;
                continue;
            }

            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
                else current.Append(c);
                continue;
            }

            if (c is '"' or '\'')
            {
                quote = c;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (current.Length > 0)
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
                continue;
            }

            current.Append(c);
        }

        if (current.Length > 0)
            result.Add(current.ToString());
        return result;
    }

    private static async Task<int> PumpOutputAsync(Process process, string logPath, string header,
        Action<string>? onLine, CancellationToken cancellationToken)
    {
        await using var log = new StreamWriter(logPath, false, new UTF8Encoding(false)) { AutoFlush = true };
        await log.WriteAsync(header).ConfigureAwait(false);

        async Task Pump(StreamReader reader)
        {
            while (true)
            {
                var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null) break;
                await log.WriteLineAsync(line).ConfigureAwait(false);
                onLine?.Invoke(line);
            }
        }

        var stdout = Pump(process.StandardOutput);
        var stderr = Pump(process.StandardError);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(true); } catch { }
            throw;
        }

        await log.WriteLineAsync(new string('-', 72)).ConfigureAwait(false);
        await log.WriteLineAsync($"Exited: {DateTime.Now:O} with code {process.ExitCode}").ConfigureAwait(false);
        return process.ExitCode;
    }

    private static bool SupportsQuickPlay(string? minecraftVersion)
    {
        if (string.IsNullOrWhiteSpace(minecraftVersion)) return true;
        var parts = minecraftVersion.Split('.', '-', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 1 && int.TryParse(parts[0], out var major))
        {
            if (major >= 2) return true; // Year-based versioning (26.x+)
            if (major == 1 && parts.Length >= 2 && int.TryParse(parts[1], out var minor))
                return minor >= 20;
        }
        return true;
    }

    private static (string Host, string? Port) SplitServerAddress(string address)
    {
        var trimmed = address.Trim();
        var colon = trimmed.LastIndexOf(':');
        if (colon > 0 && colon < trimmed.Length - 1 && !trimmed.Contains(']'))
        {
            var portPart = trimmed[(colon + 1)..];
            if (int.TryParse(portPart, out _))
                return (trimmed[..colon], portPart);
        }
        return (trimmed, null);
    }

    private static string? AnalyzeExit(int exitCode, string logPath, JavaRuntime java, int requiredJava)
    {
        if (exitCode == 0) return null;
        string tail;
        try
        {
            using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var length = (int)Math.Min(stream.Length, 200_000);
            stream.Seek(-length, SeekOrigin.End);
            using var reader = new StreamReader(stream);
            tail = reader.ReadToEnd();
        }
        catch
        {
            return Loc.T("Launch.Crash.Unknown");
        }

        if (tail.Contains("OutOfMemoryError", StringComparison.Ordinal) ||
            tail.Contains("java.lang.OutOfMemoryError", StringComparison.Ordinal))
            return Loc.T("Launch.Crash.OutOfMemory");
        if (tail.Contains("UnsupportedClassVersionError", StringComparison.Ordinal))
            return Loc.F("Launch.Crash.ClassVersion", requiredJava, java.DisplayName);
        if (tail.Contains("A fatal error has been detected by the Java Runtime Environment", StringComparison.Ordinal) ||
            tail.Contains("EXCEPTION_ACCESS_VIOLATION", StringComparison.Ordinal))
            return Loc.T("Launch.Crash.Graphics");
        if (tail.Contains("NoClassDefFoundError", StringComparison.Ordinal) && tail.Contains("net/minecraft", StringComparison.Ordinal))
            return Loc.T("Launch.Crash.MissingClient");
        if (tail.Contains("Missing or unsupported mandatory dependencies", StringComparison.Ordinal) ||
            tail.Contains("ModResolutionException", StringComparison.Ordinal) ||
            tail.Contains("Incompatible mods found!", StringComparison.Ordinal))
        {
            var lines = tail.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            var details = lines
                .SkipWhile(line => !line.Contains("Incompatible mods found!", StringComparison.Ordinal))
                .Skip(1)
                .Where(line => line.TrimStart().StartsWith("-", StringComparison.Ordinal))
                .Take(4)
                .Select(line => line.Trim());
            var summary = string.Join("\n", details);
            return string.IsNullOrWhiteSpace(summary)
                ? Loc.T("Launch.Crash.ModDependency")
                : Loc.T("Launch.Crash.ModDependency") + "\n" + summary;
        }
        if (tail.Contains("java.lang.ClassNotFoundException", StringComparison.Ordinal))
            return Loc.T("Launch.Crash.MissingLibrary");
        if (tail.Contains("Could not reserve enough space", StringComparison.Ordinal))
            return Loc.T("Launch.Crash.MemoryReserve");

        return Loc.F("Launch.Crash.ExitCode", exitCode, logPath);
    }
}

public sealed class LaunchValidationException : Exception
{
    public LaunchValidationException(string message) : base(message) { }
}

public sealed class JavaIncompatibleException : Exception
{
    public JavaIncompatibleException(string message) : base(message) { }
}

public sealed class AuthenticationRequiredException : Exception
{
    public AuthenticationRequiredException(string message) : base(message) { }
}
