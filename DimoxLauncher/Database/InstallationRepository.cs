using DimoxLauncher.Models;
using DimoxLauncher.Services;
using Microsoft.Data.Sqlite;

namespace DimoxLauncher.Database;

public sealed class InstallationRepository
{
    private readonly DatabaseService _database;
    private readonly AppPaths _paths;

    public InstallationRepository(DatabaseService database, AppPaths paths)
    {
        _database = database;
        _paths = paths;
    }

    public async Task<List<Installation>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await _database.InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, icon_key, icon_path, minecraft_version, loader, loader_version, version_id,
                   game_directory, java_path, min_memory_mb, max_memory_mb, jvm_arguments, game_arguments,
                   is_enabled, created_utc, last_played_utc, notes
            FROM installations ORDER BY created_utc ASC;
            """;
        var result = new List<Installation>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            result.Add(Map(reader));
        return result;
    }

    public async Task<Installation?> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        await _database.InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, icon_key, icon_path, minecraft_version, loader, loader_version, version_id,
                   game_directory, java_path, min_memory_mb, max_memory_mb, jvm_arguments, game_arguments,
                   is_enabled, created_utc, last_played_utc, notes
            FROM installations WHERE id = $id LIMIT 1;
            """;
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
    }

    public async Task SaveAsync(Installation installation, CancellationToken cancellationToken = default)
    {
        await _database.InitializeAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(installation.GameDirectory))
            installation.GameDirectory = _paths.GetInstanceDirectory(installation.Id);

        foreach (var dir in new[]
                 {
                     installation.GameDirectory, installation.ModsDirectory, installation.ResourcePacksDirectory,
                     installation.ShaderPacksDirectory, installation.ConfigDirectory, installation.LogsDirectory
                 })
        {
            Directory.CreateDirectory(dir);
        }

        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO installations
                (id, name, icon_key, icon_path, minecraft_version, loader, loader_version, version_id,
                 game_directory, java_path, min_memory_mb, max_memory_mb, jvm_arguments, game_arguments,
                 is_enabled, created_utc, last_played_utc, notes)
            VALUES
                ($id, $name, $iconKey, $iconPath, $minecraftVersion, $loader, $loaderVersion, $versionId,
                 $gameDirectory, $javaPath, $minMemoryMb, $maxMemoryMb, $jvmArguments, $gameArguments,
                 $isEnabled, $createdUtc, $lastPlayedUtc, $notes)
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name,
                icon_key = excluded.icon_key,
                icon_path = excluded.icon_path,
                minecraft_version = excluded.minecraft_version,
                loader = excluded.loader,
                loader_version = excluded.loader_version,
                version_id = excluded.version_id,
                game_directory = excluded.game_directory,
                java_path = excluded.java_path,
                min_memory_mb = excluded.min_memory_mb,
                max_memory_mb = excluded.max_memory_mb,
                jvm_arguments = excluded.jvm_arguments,
                game_arguments = excluded.game_arguments,
                is_enabled = excluded.is_enabled,
                last_played_utc = excluded.last_played_utc,
                notes = excluded.notes;
            """;
        command.Parameters.AddWithValue("$id", installation.Id);
        command.Parameters.AddWithValue("$name", installation.Name);
        command.Parameters.AddWithValue("$iconKey", installation.IconKey);
        command.Parameters.AddWithValue("$iconPath", (object?)installation.IconPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$minecraftVersion", installation.MinecraftVersion);
        command.Parameters.AddWithValue("$loader", (int)installation.Loader);
        command.Parameters.AddWithValue("$loaderVersion", installation.LoaderVersion);
        command.Parameters.AddWithValue("$versionId", installation.VersionId);
        command.Parameters.AddWithValue("$gameDirectory", installation.GameDirectory);
        command.Parameters.AddWithValue("$javaPath", (object?)installation.JavaPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$minMemoryMb", installation.MinMemoryMb);
        command.Parameters.AddWithValue("$maxMemoryMb", installation.MaxMemoryMb);
        command.Parameters.AddWithValue("$jvmArguments", installation.JvmArguments);
        command.Parameters.AddWithValue("$gameArguments", installation.GameArguments);
        command.Parameters.AddWithValue("$isEnabled", installation.IsEnabled ? 1 : 0);
        command.Parameters.AddWithValue("$createdUtc", installation.CreatedUtc.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$lastPlayedUtc", installation.LastPlayedUtc is null ? DBNull.Value : installation.LastPlayedUtc.Value.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$notes", installation.Notes);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await _database.InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM installations WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RecordLaunchAsync(string installationId, DateTime startedUtc, DateTime? exitedUtc, int? exitCode, CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO launch_history (installation_id, started_utc, exited_utc, exit_code)
            VALUES ($id, $started, $exited, $code);
            """;
        command.Parameters.AddWithValue("$id", installationId);
        command.Parameters.AddWithValue("$started", startedUtc.ToString("O"));
        command.Parameters.AddWithValue("$exited", exitedUtc is null ? DBNull.Value : exitedUtc.Value.ToString("O"));
        command.Parameters.AddWithValue("$code", exitCode is null ? DBNull.Value : exitCode.Value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static Installation Map(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Name = r.GetString(1),
        IconKey = r.GetString(2),
        IconPath = r.IsDBNull(3) ? null : r.GetString(3),
        MinecraftVersion = r.GetString(4),
        Loader = (ModLoaderType)r.GetInt32(5),
        LoaderVersion = r.GetString(6),
        VersionId = r.GetString(7),
        GameDirectory = r.GetString(8),
        JavaPath = r.IsDBNull(9) ? null : r.GetString(9),
        MinMemoryMb = r.GetInt32(10),
        MaxMemoryMb = r.GetInt32(11),
        JvmArguments = r.GetString(12),
        GameArguments = r.GetString(13),
        IsEnabled = r.GetInt32(14) != 0,
        CreatedUtc = DateTime.Parse(r.GetString(15), null, System.Globalization.DateTimeStyles.RoundtripKind),
        LastPlayedUtc = r.IsDBNull(16) ? null : DateTime.Parse(r.GetString(16), null, System.Globalization.DateTimeStyles.RoundtripKind),
        Notes = r.GetString(17)
    };
}
