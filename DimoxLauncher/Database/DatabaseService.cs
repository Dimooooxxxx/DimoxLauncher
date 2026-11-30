using DimoxLauncher.Services;
using Microsoft.Data.Sqlite;

namespace DimoxLauncher.Database;

/// <summary>
/// Owns the SQLite database and schema. Connections are short-lived and pooled.
/// </summary>
public sealed class DatabaseService
{
    private readonly AppPaths _paths;
    private readonly string _connectionString;
    private readonly SemaphoreSlim _initializationGate = new(1, 1);
    private bool _initialized;

    public DatabaseService(AppPaths paths)
    {
        _paths = paths;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = paths.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized) return;
        await _initializationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized) return;
            Directory.CreateDirectory(_paths.DataDirectory);
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, "PRAGMA journal_mode=WAL;", cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, "PRAGMA foreign_keys=ON;", cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, "PRAGMA busy_timeout=5000;", cancellationToken).ConfigureAwait(false);

            const string schema = """
                CREATE TABLE IF NOT EXISTS settings (
                    key TEXT PRIMARY KEY,
                    value TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS installations (
                    id TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    icon_key TEXT NOT NULL DEFAULT 'grass',
                    icon_path TEXT NULL,
                    minecraft_version TEXT NOT NULL,
                    loader INTEGER NOT NULL DEFAULT 0,
                    loader_version TEXT NOT NULL DEFAULT '',
                    version_id TEXT NOT NULL DEFAULT '',
                    game_directory TEXT NOT NULL,
                    java_path TEXT NULL,
                    min_memory_mb INTEGER NOT NULL DEFAULT 1024,
                    max_memory_mb INTEGER NOT NULL DEFAULT 4096,
                    jvm_arguments TEXT NOT NULL DEFAULT '',
                    game_arguments TEXT NOT NULL DEFAULT '',
                    is_enabled INTEGER NOT NULL DEFAULT 1,
                    created_utc TEXT NOT NULL,
                    last_played_utc TEXT NULL,
                    notes TEXT NOT NULL DEFAULT ''
                );

                CREATE TABLE IF NOT EXISTS accounts (
                    id TEXT PRIMARY KEY,
                    username TEXT NOT NULL,
                    uuid TEXT NOT NULL,
                    skin_url TEXT NULL,
                    skin_path TEXT NULL,
                    account_type TEXT NOT NULL DEFAULT 'Microsoft',
                    is_active INTEGER NOT NULL DEFAULT 0,
                    xuid TEXT NULL,
                    encrypted_access_token TEXT NULL,
                    encrypted_refresh_token TEXT NULL,
                    encrypted_microsoft_refresh_token TEXT NULL,
                    access_token_expires_utc TEXT NULL,
                    last_login_utc TEXT NULL,
                    skin_model INTEGER NOT NULL DEFAULT 0,
                    owns_java_license INTEGER NOT NULL DEFAULT 0,
                    license_verified_utc TEXT NULL,
                    msal_home_account_id TEXT NULL
                );

                CREATE TABLE IF NOT EXISTS launch_history (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    installation_id TEXT NOT NULL,
                    started_utc TEXT NOT NULL,
                    exited_utc TEXT NULL,
                    exit_code INTEGER NULL,
                    FOREIGN KEY(installation_id) REFERENCES installations(id) ON DELETE CASCADE
                );

                CREATE INDEX IF NOT EXISTS idx_launch_history_installation ON launch_history(installation_id);

                CREATE TABLE IF NOT EXISTS friends (
                    minecraft_uuid TEXT PRIMARY KEY,
                    username TEXT NOT NULL,
                    note TEXT NOT NULL DEFAULT '',
                    skin_url TEXT NULL,
                    preferred_server TEXT NULL,
                    added_utc TEXT NOT NULL,
                    last_seen_utc TEXT NULL
                );
                """;

            await ExecuteAsync(connection, schema, cancellationToken).ConfigureAwait(false);

            // Existing databases predate the Minecraft Java license columns.
            await EnsureColumnAsync(connection, "accounts", "owns_java_license", "INTEGER NOT NULL DEFAULT 0", cancellationToken)
                .ConfigureAwait(false);
            await EnsureColumnAsync(connection, "accounts", "license_verified_utc", "TEXT NULL", cancellationToken)
                .ConfigureAwait(false);
            // MSAL keeps refresh tokens in its own encrypted cache; the database stores
            // only the home account identifier needed to look that session up.
            await EnsureColumnAsync(connection, "accounts", "msal_home_account_id", "TEXT NULL", cancellationToken)
                .ConfigureAwait(false);
            _initialized = true;
        }
        finally
        {
            _initializationGate.Release();
        }
    }

    public async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    public async Task<int> ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken = default,
        params (string Name, object? Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task EnsureColumnAsync(SqliteConnection connection, string table, string column, string definition,
        CancellationToken cancellationToken)
    {
        var exists = false;
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = $"PRAGMA table_info({table});";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase)) continue;
                exists = true;
                break;
            }
        }

        if (!exists)
            await ExecuteAsync(connection, $"ALTER TABLE {table} ADD COLUMN {column} {definition};", cancellationToken)
                .ConfigureAwait(false);
    }

    public async Task<object?> ScalarAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken = default,
        params (string Name, object? Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }
}
