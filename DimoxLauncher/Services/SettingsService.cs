using System.Text.Json;
using System.Text.Json.Serialization;
using DimoxLauncher.Database;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;

namespace DimoxLauncher.Services;

public sealed class SettingsService
{
    private readonly DatabaseService _database;
    private readonly AppPaths _paths;
    private readonly IAppLogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public SettingsService(DatabaseService database, AppPaths paths, IAppLogger logger)
    {
        _database = database;
        _paths = paths;
        _logger = logger;
        Settings = CreateDefaults();
    }

    public AppSettings Settings { get; private set; }
    public event Action<AppSettings>? SettingsChanged;

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _database.InitializeAsync(cancellationToken).ConfigureAwait(false);
            await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            var raw = await _database.ScalarAsync(connection, "SELECT value FROM settings WHERE key = 'app' LIMIT 1;", cancellationToken).ConfigureAwait(false);
            if (raw is string json && !string.IsNullOrWhiteSpace(json))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, _jsonOptions);
                if (loaded is not null)
                    Settings = MergeWithDefaults(loaded);
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Could not load settings. Defaults will be used.", ex, "Settings");
        }

        Normalize(Settings);
        _logger.Info($"Settings loaded. Theme={Settings.Theme}, Accent={Settings.Accent}, Java={Settings.DefaultJavaPath}", "Settings");
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        Normalize(Settings);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _database.InitializeAsync(cancellationToken).ConfigureAwait(false);
            await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            var json = JsonSerializer.Serialize(Settings, _jsonOptions);
            await _database.ExecuteAsync(connection, """
                INSERT INTO settings (key, value) VALUES ('app', $value)
                ON CONFLICT(key) DO UPDATE SET value = excluded.value;
                """, cancellationToken, ("$value", json)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to save settings.", ex, "Settings");
            throw;
        }
        finally
        {
            _gate.Release();
        }

        SettingsChanged?.Invoke(Settings);
    }

    public async Task UpdateAsync(Action<AppSettings> update, CancellationToken cancellationToken = default)
    {
        update(Settings);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    public string MinecraftDirectory => string.IsNullOrWhiteSpace(Settings.MinecraftDirectory)
        ? _paths.DefaultMinecraftDirectory
        : AppPaths.NormalizePath(Settings.MinecraftDirectory);

    public string DownloadDirectory => string.IsNullOrWhiteSpace(Settings.DownloadDirectory)
        ? _paths.DownloadsDirectory
        : AppPaths.NormalizePath(Settings.DownloadDirectory);

    private AppSettings CreateDefaults() => new()
    {
        MinecraftDirectory = _paths.DefaultMinecraftDirectory,
        DownloadDirectory = _paths.DownloadsDirectory,
        DefaultMaxRamMb = Math.Clamp(4096, 1024, 32768)
    };

    private AppSettings MergeWithDefaults(AppSettings loaded)
    {
        var defaults = CreateDefaults();
        if (string.IsNullOrWhiteSpace(loaded.MinecraftDirectory)) loaded.MinecraftDirectory = defaults.MinecraftDirectory;
        if (string.IsNullOrWhiteSpace(loaded.DownloadDirectory)) loaded.DownloadDirectory = defaults.DownloadDirectory;
        if (string.IsNullOrWhiteSpace(loaded.Theme)) loaded.Theme = defaults.Theme;
        if (string.IsNullOrWhiteSpace(loaded.Accent)) loaded.Accent = defaults.Accent;
        if (string.IsNullOrWhiteSpace(loaded.MicrosoftTenant)) loaded.MicrosoftTenant = "consumers";
        return loaded;
    }

    private void Normalize(AppSettings settings)
    {
        settings.Theme = settings.Theme is "Light" or "Dark" ? settings.Theme : "Dark";
        if (settings.DownloadConcurrency is < 1 or > 16) settings.DownloadConcurrency = 4;
        settings.DefaultMinRamMb = Math.Clamp(settings.DefaultMinRamMb, 256, 65536);
        settings.DefaultMaxRamMb = Math.Clamp(settings.DefaultMaxRamMb, settings.DefaultMinRamMb, 65536);
        settings.LaunchWidth = Math.Clamp(settings.LaunchWidth, 320, 7680);
        settings.LaunchHeight = Math.Clamp(settings.LaunchHeight, 240, 4320);
        settings.MicrosoftClientId = settings.MicrosoftClientId.Trim();
        if (string.IsNullOrWhiteSpace(settings.MicrosoftTenant)) settings.MicrosoftTenant = "consumers";

        // An empty language means "follow the operating system". A saved value is normalised
        // to one of the supported cultures; unknown values fall back to automatic detection.
        settings.Language = LocalizationService.NormalizeLanguage(settings.Language) ?? string.Empty;
    }
}
