using DimoxLauncher.Models;
using Microsoft.Data.Sqlite;

namespace DimoxLauncher.Database;

public sealed class AccountRepository
{
    private readonly DatabaseService _database;

    public AccountRepository(DatabaseService database) => _database = database;

    public async Task<List<Account>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await _database.InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, username, uuid, skin_url, skin_path, account_type, is_active, xuid,
                   encrypted_access_token, encrypted_refresh_token, encrypted_microsoft_refresh_token,
                   access_token_expires_utc, last_login_utc, skin_model, owns_java_license, license_verified_utc,
                   msal_home_account_id
            FROM accounts ORDER BY username COLLATE NOCASE ASC;
            """;
        var result = new List<Account>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            result.Add(Map(reader));
        return result;
    }

    public async Task SaveAsync(Account account, CancellationToken cancellationToken = default)
    {
        await _database.InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO accounts
                (id, username, uuid, skin_url, skin_path, account_type, is_active, xuid,
                 encrypted_access_token, encrypted_refresh_token, encrypted_microsoft_refresh_token,
                 access_token_expires_utc, last_login_utc, skin_model, owns_java_license, license_verified_utc,
                 msal_home_account_id)
            VALUES
                ($id, $username, $uuid, $skinUrl, $skinPath, $accountType, $isActive, $xuid,
                 $accessToken, $refreshToken, $msRefreshToken, $expires, $lastLogin, $skinModel,
                 $ownsLicense, $licenseVerified, $msalHomeAccountId)
            ON CONFLICT(id) DO UPDATE SET
                username = excluded.username,
                uuid = excluded.uuid,
                skin_url = excluded.skin_url,
                skin_path = excluded.skin_path,
                account_type = excluded.account_type,
                is_active = excluded.is_active,
                xuid = excluded.xuid,
                encrypted_access_token = excluded.encrypted_access_token,
                encrypted_refresh_token = excluded.encrypted_refresh_token,
                encrypted_microsoft_refresh_token = excluded.encrypted_microsoft_refresh_token,
                access_token_expires_utc = excluded.access_token_expires_utc,
                last_login_utc = excluded.last_login_utc,
                skin_model = excluded.skin_model,
                owns_java_license = excluded.owns_java_license,
                license_verified_utc = excluded.license_verified_utc,
                msal_home_account_id = excluded.msal_home_account_id;
            """;
        command.Parameters.AddWithValue("$id", account.Id);
        command.Parameters.AddWithValue("$username", account.Username);
        command.Parameters.AddWithValue("$uuid", account.Uuid);
        command.Parameters.AddWithValue("$skinUrl", (object?)account.SkinUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("$skinPath", (object?)account.SkinPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$accountType", account.AccountType);
        command.Parameters.AddWithValue("$isActive", account.IsActive ? 1 : 0);
        command.Parameters.AddWithValue("$xuid", (object?)account.Xuid ?? DBNull.Value);
        command.Parameters.AddWithValue("$accessToken", account.EncryptedAccessToken);
        command.Parameters.AddWithValue("$refreshToken", account.EncryptedRefreshToken);
        command.Parameters.AddWithValue("$msRefreshToken", account.EncryptedMicrosoftRefreshToken);
        command.Parameters.AddWithValue("$expires", account.AccessTokenExpiresUtc is null ? DBNull.Value : account.AccessTokenExpiresUtc.Value.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$lastLogin", account.LastLoginUtc is null ? DBNull.Value : account.LastLoginUtc.Value.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$skinModel", (int)account.SkinModel);
        command.Parameters.AddWithValue("$ownsLicense", account.OwnsJavaLicense ? 1 : 0);
        command.Parameters.AddWithValue("$licenseVerified", account.LicenseVerifiedUtc is null ? DBNull.Value : account.LicenseVerifiedUtc.Value.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$msalHomeAccountId", (object?)account.MsalHomeAccountId ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM accounts WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetActiveAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var clear = connection.CreateCommand())
        {
            clear.Transaction = (SqliteTransaction)transaction;
            clear.CommandText = "UPDATE accounts SET is_active = 0;";
            await clear.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var set = connection.CreateCommand())
        {
            set.Transaction = (SqliteTransaction)transaction;
            set.CommandText = "UPDATE accounts SET is_active = 1 WHERE id = $id;";
            set.Parameters.AddWithValue("$id", id);
            await set.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ClearActiveAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE accounts SET is_active = 0;";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static Account Map(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Username = r.GetString(1),
        Uuid = r.GetString(2),
        SkinUrl = r.IsDBNull(3) ? null : r.GetString(3),
        SkinPath = r.IsDBNull(4) ? null : r.GetString(4),
        AccountType = r.GetString(5),
        IsActive = r.GetInt32(6) != 0,
        Xuid = r.IsDBNull(7) ? null : r.GetString(7),
        EncryptedAccessToken = r.IsDBNull(8) ? string.Empty : r.GetString(8),
        EncryptedRefreshToken = r.IsDBNull(9) ? string.Empty : r.GetString(9),
        EncryptedMicrosoftRefreshToken = r.IsDBNull(10) ? string.Empty : r.GetString(10),
        AccessTokenExpiresUtc = r.IsDBNull(11) ? null : DateTime.Parse(r.GetString(11), null, System.Globalization.DateTimeStyles.RoundtripKind),
        LastLoginUtc = r.IsDBNull(12) ? null : DateTime.Parse(r.GetString(12), null, System.Globalization.DateTimeStyles.RoundtripKind),
        SkinModel = (SkinModel)r.GetInt32(13),
        OwnsJavaLicense = r.GetInt32(14) != 0,
        LicenseVerifiedUtc = r.IsDBNull(15) ? null : DateTime.Parse(r.GetString(15), null, System.Globalization.DateTimeStyles.RoundtripKind),
        MsalHomeAccountId = r.IsDBNull(16) ? null : r.GetString(16)
    };
}
