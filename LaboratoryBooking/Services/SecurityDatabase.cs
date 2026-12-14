using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LaboratoryBooking.Models;
using Microsoft.Data.Sqlite;

namespace LaboratoryBooking.Services;

public sealed class SecurityDatabase
{
    private readonly string _connectionString;
    private readonly TotpSecretProtector _totpSecretProtector;

    public SecurityDatabase(
        IConfiguration configuration,
        IWebHostEnvironment environment,
        TotpSecretProtector totpSecretProtector)
    {
        _totpSecretProtector = totpSecretProtector;
        var configuredPath = configuration["Database:Path"];
        var path = string.IsNullOrWhiteSpace(configuredPath)
            ? Path.Combine(environment.ContentRootPath, "laboratory-booking.db")
            : Path.IsPathRooted(configuredPath)
                ? configuredPath
                : Path.Combine(environment.ContentRootPath, configuredPath);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();

        SQLitePCL.Batteries_V2.Init();
        Initialize();
        MigratePlaintextTotpSecrets();
    }

    public IReadOnlyList<User> LoadUsers()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Username, FullName, PasswordHash, Role, Email, EmailVerified,
                   GoogleSubject, TotpSecret, IsTotpEnabled, BackupCodeHashes, LastTotpStep
            FROM Users
            """;

        using var reader = command.ExecuteReader();
        var users = new List<User>();
        while (reader.Read())
        {
            users.Add(new User
            {
                Id = reader.GetString(0),
                Username = reader.GetString(1),
                FullName = reader.GetString(2),
                PasswordHash = reader.GetString(3),
                Role = (UserRole)reader.GetInt32(4),
                Email = reader.IsDBNull(5) ? null : reader.GetString(5),
                EmailVerified = reader.GetBoolean(6),
                GoogleSubject = reader.IsDBNull(7) ? null : reader.GetString(7),
                TotpSecret = reader.IsDBNull(8) ? null : _totpSecretProtector.Unprotect(reader.GetString(8), reader.GetString(0)),
                IsTotpEnabled = reader.GetBoolean(9),
                BackupCodeHashes = JsonSerializer.Deserialize<List<string>>(reader.GetString(10)) ?? [],
                LastTotpStep = reader.GetInt64(11)
            });
        }

        return users;
    }

    public void SeedUsersIfEmpty(Func<IEnumerable<User>> seedUsersFactory)
    {
        using var connection = Open();
        using var countCommand = connection.CreateCommand();
        countCommand.CommandText = "SELECT COUNT(*) FROM Users";
        if (Convert.ToInt64(countCommand.ExecuteScalar()) != 0)
        {
            return;
        }

        using var transaction = connection.BeginTransaction();
        foreach (var user in seedUsersFactory())
        {
            SaveUser(connection, transaction, user);
        }
        transaction.Commit();
    }

    public void SaveUser(User user)
    {
        using var connection = Open();
        SaveUser(connection, null, user);
    }

    public void SaveResetToken(string tokenHash, string userId, DateTimeOffset expiresAt)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO PasswordResetTokens(TokenHash, UserId, ExpiresAt, Consumed)
            VALUES ($hash, $userId, $expires, 0)
            """;
        command.Parameters.AddWithValue("$hash", tokenHash);
        command.Parameters.AddWithValue("$userId", userId);
        command.Parameters.AddWithValue("$expires", expiresAt.ToString("O"));
        command.ExecuteNonQuery();
    }

    public void SaveEmailVerificationToken(string tokenHash, string userId, DateTimeOffset expiresAt)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO EmailVerificationTokens(TokenHash, UserId, ExpiresAt, Consumed)
            VALUES ($hash, $userId, $expires, 0)
            """;
        command.Parameters.AddWithValue("$hash", tokenHash);
        command.Parameters.AddWithValue("$userId", userId);
        command.Parameters.AddWithValue("$expires", expiresAt.ToString("O"));
        command.ExecuteNonQuery();
    }

    public string? ConsumeEmailVerificationToken(string tokenHash, DateTimeOffset now)
    {
        return ConsumeOneTimeToken("EmailVerificationTokens", tokenHash, now);
    }

    public string? ConsumeResetToken(string tokenHash, DateTimeOffset now)
        => ConsumeOneTimeToken("PasswordResetTokens", tokenHash, now);

    public string? GetResetTokenUserId(string tokenHash, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT UserId
            FROM PasswordResetTokens
            WHERE TokenHash = $hash AND Consumed = 0 AND ExpiresAt > $now
            """;
        command.Parameters.AddWithValue("$hash", tokenHash);
        command.Parameters.AddWithValue("$now", now.ToString("O"));
        return command.ExecuteScalar() as string;
    }

    private string? ConsumeOneTimeToken(string table, string tokenHash, DateTimeOffset now)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var select = connection.CreateCommand();
        select.Transaction = transaction;
        select.CommandText = $"SELECT UserId FROM {table} WHERE TokenHash = $hash AND Consumed = 0 AND ExpiresAt > $now";
        select.Parameters.AddWithValue("$hash", tokenHash);
        select.Parameters.AddWithValue("$now", now.ToString("O"));
        var userId = select.ExecuteScalar() as string;
        if (userId is null)
        {
            transaction.Rollback();
            return null;
        }

        using var update = connection.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = $"UPDATE {table} SET Consumed = 1 WHERE TokenHash = $hash AND Consumed = 0";
        update.Parameters.AddWithValue("$hash", tokenHash);
        if (update.ExecuteNonQuery() != 1)
        {
            transaction.Rollback();
            return null;
        }

        transaction.Commit();
        return userId;
    }

    public void AddAuditEvent(string? userId, string? ipAddress, string action, string outcome, string? detail = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AuditEvents(OccurredAt, UserId, IpAddress, Action, Outcome, Detail)
            VALUES ($at, $userId, $ip, $action, $outcome, $detail)
            """;
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$userId", (object?)userId ?? DBNull.Value);
        command.Parameters.AddWithValue("$ip", (object?)ipAddress ?? DBNull.Value);
        command.Parameters.AddWithValue("$action", action);
        command.Parameters.AddWithValue("$outcome", outcome);
        command.Parameters.AddWithValue("$detail", (object?)detail ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<AuditEvent> GetRecentAuditEvents(int limit = 100)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT OccurredAt, UserId, IpAddress, Action, Outcome, Detail
            FROM AuditEvents ORDER BY Id DESC LIMIT $limit
            """;
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 200));
        using var reader = command.ExecuteReader();
        var events = new List<AuditEvent>();
        while (reader.Read())
        {
            events.Add(new AuditEvent(
                DateTimeOffset.Parse(reader.GetString(0)),
                reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5)));
        }
        return events;
    }

    public static string HashOpaqueToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private void Initialize()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS Users (
                Id TEXT PRIMARY KEY,
                Username TEXT NOT NULL COLLATE NOCASE UNIQUE,
                FullName TEXT NOT NULL,
                PasswordHash TEXT NOT NULL,
                Role INTEGER NOT NULL,
                Email TEXT COLLATE NOCASE UNIQUE,
                EmailVerified INTEGER NOT NULL DEFAULT 0,
                GoogleSubject TEXT UNIQUE,
                TotpSecret TEXT,
                IsTotpEnabled INTEGER NOT NULL DEFAULT 0,
                BackupCodeHashes TEXT NOT NULL DEFAULT '[]',
                LastTotpStep INTEGER NOT NULL DEFAULT -1
            );
            CREATE TABLE IF NOT EXISTS PasswordResetTokens (
                TokenHash TEXT PRIMARY KEY,
                UserId TEXT NOT NULL REFERENCES Users(Id),
                ExpiresAt TEXT NOT NULL,
                Consumed INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS EmailVerificationTokens (
                TokenHash TEXT PRIMARY KEY,
                UserId TEXT NOT NULL REFERENCES Users(Id),
                ExpiresAt TEXT NOT NULL,
                Consumed INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS AuditEvents (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                OccurredAt TEXT NOT NULL,
                UserId TEXT,
                IpAddress TEXT,
                Action TEXT NOT NULL,
                Outcome TEXT NOT NULL,
                Detail TEXT
            );
            CREATE INDEX IF NOT EXISTS IX_AuditEvents_OccurredAt ON AuditEvents(OccurredAt);
            """;
        command.ExecuteNonQuery();

        using var columnCheck = connection.CreateCommand();
        columnCheck.CommandText = "PRAGMA table_info(Users)";
        var hasLastTotpStep = false;
        using (var reader = columnCheck.ExecuteReader())
        {
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), "LastTotpStep", StringComparison.OrdinalIgnoreCase))
                {
                    hasLastTotpStep = true;
                    break;
                }
            }
        }

        if (!hasLastTotpStep)
        {
            using var alter = connection.CreateCommand();
            alter.CommandText = "ALTER TABLE Users ADD COLUMN LastTotpStep INTEGER NOT NULL DEFAULT -1";
            alter.ExecuteNonQuery();
        }
    }

    private void MigratePlaintextTotpSecrets()
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var select = connection.CreateCommand();
        select.Transaction = transaction;
        select.CommandText = "SELECT Id, TotpSecret FROM Users WHERE TotpSecret IS NOT NULL";
        var secrets = new List<(string UserId, string Secret)>();
        using (var reader = select.ExecuteReader())
        {
            while (reader.Read())
            {
                secrets.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        foreach (var (userId, secret) in secrets)
        {
            if (_totpSecretProtector.IsProtected(secret))
            {
                continue;
            }

            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = "UPDATE Users SET TotpSecret = $totpSecret WHERE Id = $id";
            update.Parameters.AddWithValue("$totpSecret", _totpSecretProtector.Protect(secret, userId));
            update.Parameters.AddWithValue("$id", userId);
            update.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private void SaveUser(SqliteConnection connection, SqliteTransaction? transaction, User user)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO Users(
                Id, Username, FullName, PasswordHash, Role, Email, EmailVerified,
                GoogleSubject, TotpSecret, IsTotpEnabled, BackupCodeHashes, LastTotpStep)
            VALUES (
                $id, $username, $fullName, $passwordHash, $role, $email, $emailVerified,
                $googleSubject, $totpSecret, $totpEnabled, $backupCodes, $lastTotpStep)
            ON CONFLICT(Id) DO UPDATE SET
                Username = excluded.Username,
                FullName = excluded.FullName,
                PasswordHash = excluded.PasswordHash,
                Role = excluded.Role,
                Email = excluded.Email,
                EmailVerified = excluded.EmailVerified,
                GoogleSubject = excluded.GoogleSubject,
                TotpSecret = excluded.TotpSecret,
                IsTotpEnabled = excluded.IsTotpEnabled,
                BackupCodeHashes = excluded.BackupCodeHashes,
                LastTotpStep = excluded.LastTotpStep
            """;
        command.Parameters.AddWithValue("$id", user.Id);
        command.Parameters.AddWithValue("$username", user.Username);
        command.Parameters.AddWithValue("$fullName", user.FullName);
        command.Parameters.AddWithValue("$passwordHash", user.PasswordHash);
        command.Parameters.AddWithValue("$role", (int)user.Role);
        command.Parameters.AddWithValue("$email", (object?)user.Email ?? DBNull.Value);
        command.Parameters.AddWithValue("$emailVerified", user.EmailVerified);
        command.Parameters.AddWithValue("$googleSubject", (object?)user.GoogleSubject ?? DBNull.Value);
        object protectedTotpSecret = user.TotpSecret is null
            ? DBNull.Value
            : _totpSecretProtector.Protect(user.TotpSecret, user.Id);
        command.Parameters.AddWithValue(
            "$totpSecret",
            protectedTotpSecret);
        command.Parameters.AddWithValue("$totpEnabled", user.IsTotpEnabled);
        command.Parameters.AddWithValue("$backupCodes", JsonSerializer.Serialize(user.BackupCodeHashes));
        command.Parameters.AddWithValue("$lastTotpStep", user.LastTotpStep);
        command.ExecuteNonQuery();
    }
}

public sealed record AuditEvent(
    DateTimeOffset OccurredAt,
    string? UserId,
    string? IpAddress,
    string Action,
    string Outcome,
    string? Detail);
