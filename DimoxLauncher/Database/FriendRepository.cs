using System.Globalization;
using DimoxLauncher.Models;
using Microsoft.Data.Sqlite;

namespace DimoxLauncher.Database;

public sealed class FriendRepository
{
    private readonly DatabaseService _database;

    public FriendRepository(DatabaseService database) => _database = database;

    public async Task<List<FriendProfile>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await _database.InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT minecraft_uuid, username, note, skin_url, preferred_server, added_utc, last_seen_utc
            FROM friends ORDER BY username COLLATE NOCASE ASC;
            """;

        var result = new List<FriendProfile>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            result.Add(Map(reader));
        return result;
    }

    public async Task SaveAsync(FriendProfile friend, CancellationToken cancellationToken = default)
    {
        await _database.InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO friends
                (minecraft_uuid, username, note, skin_url, preferred_server, added_utc, last_seen_utc)
            VALUES
                ($uuid, $username, $note, $skinUrl, $server, $addedUtc, $lastSeenUtc)
            ON CONFLICT(minecraft_uuid) DO UPDATE SET
                username = excluded.username,
                note = excluded.note,
                skin_url = excluded.skin_url,
                preferred_server = excluded.preferred_server,
                last_seen_utc = excluded.last_seen_utc;
            """;
        command.Parameters.AddWithValue("$uuid", friend.MinecraftUuid);
        command.Parameters.AddWithValue("$username", friend.Username);
        command.Parameters.AddWithValue("$note", friend.Note ?? string.Empty);
        command.Parameters.AddWithValue("$skinUrl", (object?)friend.SkinUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("$server", (object?)friend.PreferredServer ?? DBNull.Value);
        command.Parameters.AddWithValue("$addedUtc", friend.AddedUtc.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$lastSeenUtc",
            friend.LastSeenUtc is null ? DBNull.Value : friend.LastSeenUtc.Value.ToUniversalTime().ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string minecraftUuid, CancellationToken cancellationToken = default)
    {
        await _database.InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM friends WHERE minecraft_uuid = $uuid;";
        command.Parameters.AddWithValue("$uuid", minecraftUuid);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static FriendProfile Map(SqliteDataReader reader) => new()
    {
        MinecraftUuid = reader.GetString(0),
        Username = reader.GetString(1),
        Note = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
        SkinUrl = reader.IsDBNull(3) ? null : reader.GetString(3),
        PreferredServer = reader.IsDBNull(4) ? null : reader.GetString(4),
        AddedUtc = ParseDate(reader.GetString(5)) ?? DateTime.UtcNow,
        LastSeenUtc = reader.IsDBNull(6) ? null : ParseDate(reader.GetString(6))
    };

    private static DateTime? ParseDate(string? value)
        => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var date)
            ? date
            : null;
}
