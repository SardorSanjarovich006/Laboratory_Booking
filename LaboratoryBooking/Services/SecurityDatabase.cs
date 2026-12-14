using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LaboratoryBooking.Models;
using Microsoft.Data.Sqlite;

namespace LaboratoryBooking.Services;

public sealed class SecurityDatabase
{
    private static readonly (UserRole Role, Permission Permission)[] DefaultRolePermissions =
    [
        (UserRole.Student, Permission.ViewEquipment),
        (UserRole.LabAssistant, Permission.ViewEquipment),
        (UserRole.DepartmentHead, Permission.ViewEquipment),
        (UserRole.DepartmentHead, Permission.ViewUsers),
        (UserRole.DepartmentHead, Permission.ViewCertificates),
        (UserRole.LabAssistant, Permission.ViewCertificates),
        (UserRole.Student, Permission.ViewOwnCertificate),
        (UserRole.DepartmentHead, Permission.ViewAudit),
        (UserRole.DepartmentHead, Permission.ManageRoles),
        (UserRole.DepartmentHead, Permission.RenewCertificate),
        (UserRole.LabAssistant, Permission.RenewCertificate),
        (UserRole.Student, Permission.CreateBooking),
        (UserRole.Student, Permission.ViewBookings),
        (UserRole.LabAssistant, Permission.ViewBookings),
        (UserRole.DepartmentHead, Permission.ViewBookings),
        (UserRole.DepartmentHead, Permission.ApproveBooking),
        (UserRole.DepartmentHead, Permission.RejectBooking),
        (UserRole.LabAssistant, Permission.CheckOutEquipment),
        (UserRole.LabAssistant, Permission.CompleteBooking),
        (UserRole.Student, Permission.CancelBooking),
        (UserRole.DepartmentHead, Permission.CancelBooking)
    ];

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
            Cache = SqliteCacheMode.Shared,
            ForeignKeys = true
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
                   GoogleSubject, TotpSecret, IsTotpEnabled, BackupCodeHashes, LastTotpStep, IsBlocked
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
                LastTotpStep = reader.GetInt64(11),
                IsBlocked = reader.GetBoolean(12)
            });
        }

        return users;
    }

    public IReadOnlyList<Equipment> LoadEquipment()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Name, InventoryNumber, Laboratory, IsAvailable FROM Equipment";
        using var reader = command.ExecuteReader();
        var equipment = new List<Equipment>();
        while (reader.Read())
        {
            equipment.Add(new Equipment
            {
                Id = reader.GetInt32(0),
                Name = reader.GetString(1),
                InventoryNumber = reader.GetString(2),
                Laboratory = reader.GetString(3),
                IsAvailable = reader.GetBoolean(4)
            });
        }

        return equipment;
    }

    public IReadOnlyList<SafetyCertificate> LoadCertificates()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT StudentId, SafetyInstructionCompleted, IssuedAt, ExpiresAt, IsActive
            FROM Certificates
            """;
        using var reader = command.ExecuteReader();
        var certificates = new List<SafetyCertificate>();
        while (reader.Read())
        {
            certificates.Add(new SafetyCertificate
            {
                StudentId = reader.GetString(0),
                SafetyInstructionCompleted = reader.GetBoolean(1),
                IssuedAt = reader.IsDBNull(2) ? null : ParseDatabaseTime(reader.GetString(2)),
                ExpiresAt = reader.IsDBNull(3) ? null : ParseDatabaseTime(reader.GetString(3)),
                IsActive = reader.GetBoolean(4)
            });
        }

        return certificates;
    }

    public IReadOnlyList<Booking> LoadBookings()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, EquipmentId, StudentId, StartAtUtc, EndAtUtc, Status, CreatedAtUtc, RejectionReason
            FROM Bookings
            """;
        using var reader = command.ExecuteReader();
        var bookings = new List<Booking>();
        while (reader.Read())
        {
            bookings.Add(new Booking
            {
                Id = Guid.Parse(reader.GetString(0)),
                EquipmentId = reader.GetInt32(1),
                StudentId = reader.GetString(2),
                StartAt = ParseDatabaseTime(reader.GetString(3)),
                EndAt = ParseDatabaseTime(reader.GetString(4)),
                Status = (BookingStatus)reader.GetInt32(5),
                CreatedAt = ParseDatabaseTime(reader.GetString(6)),
                RejectionReason = reader.IsDBNull(7) ? null : reader.GetString(7)
            });
        }

        return bookings;
    }

    public void SeedDefaultDomainData(bool seedInitialStudentCertificate)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        var equipmentRows = new[]
        {
            new Equipment { Id = 1, Name = "Digital osiloskop", InventoryNumber = "LAB-OSC-001", Laboratory = "Fizika laboratoriyasi" },
            new Equipment { Id = 2, Name = "Spektrometr", InventoryNumber = "LAB-SPC-002", Laboratory = "Kimyo laboratoriyasi" },
            new Equipment { Id = 3, Name = "3D printer", InventoryNumber = "LAB-3DP-003", Laboratory = "Muhandislik laboratoriyasi" }
        };
        foreach (var equipment in equipmentRows)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT OR IGNORE INTO Equipment(Id, Name, InventoryNumber, Laboratory, IsAvailable)
                VALUES ($id, $name, $inventoryNumber, $laboratory, 1)
                """;
            command.Parameters.AddWithValue("$id", equipment.Id);
            command.Parameters.AddWithValue("$name", equipment.Name);
            command.Parameters.AddWithValue("$inventoryNumber", equipment.InventoryNumber);
            command.Parameters.AddWithValue("$laboratory", equipment.Laboratory);
            command.ExecuteNonQuery();
        }

        if (seedInitialStudentCertificate)
        {
            using var studentCheck = connection.CreateCommand();
            studentCheck.Transaction = transaction;
            studentCheck.CommandText = "SELECT EXISTS(SELECT 1 FROM Users WHERE Id = 'student-1')";
            if (Convert.ToInt32(studentCheck.ExecuteScalar(), CultureInfo.InvariantCulture) == 1)
            {
                var now = DateTimeOffset.UtcNow;
                using var certificate = connection.CreateCommand();
                certificate.Transaction = transaction;
                certificate.CommandText = """
                    INSERT OR IGNORE INTO Certificates(
                        StudentId, SafetyInstructionCompleted, IssuedAt, ExpiresAt, IsActive)
                    VALUES ('student-1', 1, $issuedAt, $expiresAt, 1)
                    """;
                certificate.Parameters.AddWithValue("$issuedAt", FormatDatabaseTime(now));
                certificate.Parameters.AddWithValue("$expiresAt", FormatDatabaseTime(now.AddMonths(6)));
                certificate.ExecuteNonQuery();
            }
        }

        transaction.Commit();
    }

    public BookingCreateResult TryCreateBooking(Booking booking)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        using (var equipmentCheck = connection.CreateCommand())
        {
            equipmentCheck.Transaction = transaction;
            equipmentCheck.CommandText = "SELECT EXISTS(SELECT 1 FROM Equipment WHERE Id = $equipmentId)";
            equipmentCheck.Parameters.AddWithValue("$equipmentId", booking.EquipmentId);
            if (Convert.ToInt32(equipmentCheck.ExecuteScalar(), CultureInfo.InvariantCulture) != 1)
            {
                transaction.Rollback();
                return BookingCreateResult.EquipmentNotFound;
            }
        }

        using (var conflictCheck = connection.CreateCommand())
        {
            conflictCheck.Transaction = transaction;
            conflictCheck.CommandText = """
                SELECT EXISTS(
                    SELECT 1
                    FROM Bookings
                    WHERE EquipmentId = $equipmentId
                      AND Status NOT IN ($cancelled, $rejected, $completed)
                      AND StartAtUtc < $endAt
                      AND EndAtUtc > $startAt
                )
                """;
            conflictCheck.Parameters.AddWithValue("$equipmentId", booking.EquipmentId);
            conflictCheck.Parameters.AddWithValue("$cancelled", (int)BookingStatus.Cancelled);
            conflictCheck.Parameters.AddWithValue("$rejected", (int)BookingStatus.Rejected);
            conflictCheck.Parameters.AddWithValue("$completed", (int)BookingStatus.Completed);
            conflictCheck.Parameters.AddWithValue("$startAt", FormatDatabaseTime(booking.StartAt));
            conflictCheck.Parameters.AddWithValue("$endAt", FormatDatabaseTime(booking.EndAt));
            if (Convert.ToInt32(conflictCheck.ExecuteScalar(), CultureInfo.InvariantCulture) == 1)
            {
                transaction.Rollback();
                return BookingCreateResult.TimeConflict;
            }
        }

        using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO Bookings(
                    Id, EquipmentId, StudentId, StartAtUtc, EndAtUtc, Status, CreatedAtUtc, RejectionReason)
                VALUES ($id, $equipmentId, $studentId, $startAt, $endAt, $status, $createdAt, $rejectionReason)
                """;
            insert.Parameters.AddWithValue("$id", booking.Id.ToString("D"));
            insert.Parameters.AddWithValue("$equipmentId", booking.EquipmentId);
            insert.Parameters.AddWithValue("$studentId", booking.StudentId);
            insert.Parameters.AddWithValue("$startAt", FormatDatabaseTime(booking.StartAt));
            insert.Parameters.AddWithValue("$endAt", FormatDatabaseTime(booking.EndAt));
            insert.Parameters.AddWithValue("$status", (int)booking.Status);
            insert.Parameters.AddWithValue("$createdAt", FormatDatabaseTime(booking.CreatedAt));
            insert.Parameters.AddWithValue("$rejectionReason", (object?)booking.RejectionReason ?? DBNull.Value);
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
        return BookingCreateResult.Created;
    }

    public void SaveDomainState(
        IEnumerable<Equipment> equipment,
        IEnumerable<SafetyCertificate> certificates,
        IEnumerable<Booking> bookings)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        foreach (var item in equipment)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO Equipment(Id, Name, InventoryNumber, Laboratory, IsAvailable)
                VALUES ($id, $name, $inventoryNumber, $laboratory, $isAvailable)
                ON CONFLICT(Id) DO UPDATE SET
                    Name = excluded.Name,
                    InventoryNumber = excluded.InventoryNumber,
                    Laboratory = excluded.Laboratory,
                    IsAvailable = excluded.IsAvailable
                """;
            command.Parameters.AddWithValue("$id", item.Id);
            command.Parameters.AddWithValue("$name", item.Name);
            command.Parameters.AddWithValue("$inventoryNumber", item.InventoryNumber);
            command.Parameters.AddWithValue("$laboratory", item.Laboratory);
            command.Parameters.AddWithValue("$isAvailable", item.IsAvailable);
            command.ExecuteNonQuery();
        }

        foreach (var item in certificates)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO Certificates(
                    StudentId, SafetyInstructionCompleted, IssuedAt, ExpiresAt, IsActive)
                VALUES ($studentId, $completed, $issuedAt, $expiresAt, $isActive)
                ON CONFLICT(StudentId) DO UPDATE SET
                    SafetyInstructionCompleted = excluded.SafetyInstructionCompleted,
                    IssuedAt = excluded.IssuedAt,
                    ExpiresAt = excluded.ExpiresAt,
                    IsActive = excluded.IsActive
                """;
            command.Parameters.AddWithValue("$studentId", item.StudentId);
            command.Parameters.AddWithValue("$completed", item.SafetyInstructionCompleted);
            command.Parameters.AddWithValue("$issuedAt", item.IssuedAt.HasValue
                ? FormatDatabaseTime(item.IssuedAt.Value)
                : DBNull.Value);
            command.Parameters.AddWithValue("$expiresAt", item.ExpiresAt.HasValue
                ? FormatDatabaseTime(item.ExpiresAt.Value)
                : DBNull.Value);
            command.Parameters.AddWithValue("$isActive", item.IsActive);
            command.ExecuteNonQuery();
        }

        foreach (var item in bookings)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO Bookings(
                    Id, EquipmentId, StudentId, StartAtUtc, EndAtUtc, Status, CreatedAtUtc, RejectionReason)
                VALUES ($id, $equipmentId, $studentId, $startAt, $endAt, $status, $createdAt, $rejectionReason)
                ON CONFLICT(Id) DO UPDATE SET
                    EquipmentId = excluded.EquipmentId,
                    StudentId = excluded.StudentId,
                    StartAtUtc = excluded.StartAtUtc,
                    EndAtUtc = excluded.EndAtUtc,
                    Status = excluded.Status,
                    CreatedAtUtc = excluded.CreatedAtUtc,
                    RejectionReason = excluded.RejectionReason
                """;
            command.Parameters.AddWithValue("$id", item.Id.ToString("D"));
            command.Parameters.AddWithValue("$equipmentId", item.EquipmentId);
            command.Parameters.AddWithValue("$studentId", item.StudentId);
            command.Parameters.AddWithValue("$startAt", FormatDatabaseTime(item.StartAt));
            command.Parameters.AddWithValue("$endAt", FormatDatabaseTime(item.EndAt));
            command.Parameters.AddWithValue("$status", (int)item.Status);
            command.Parameters.AddWithValue("$createdAt", FormatDatabaseTime(item.CreatedAt));
            command.Parameters.AddWithValue("$rejectionReason", (object?)item.RejectionReason ?? DBNull.Value);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public bool SeedUsersIfEmpty(Func<IEnumerable<User>> seedUsersFactory)
    {
        using var connection = Open();
        using var countCommand = connection.CreateCommand();
        countCommand.CommandText = "SELECT COUNT(*) FROM Users";
        if (Convert.ToInt64(countCommand.ExecuteScalar()) != 0)
        {
            return false;
        }

        using var transaction = connection.BeginTransaction();
        foreach (var user in seedUsersFactory())
        {
            SaveUser(connection, transaction, user);
        }
        transaction.Commit();
        return true;
    }

    public void SaveUser(User user)
    {
        using var connection = Open();
        SaveUser(connection, null, user);
    }

    public (bool UserFound, int RevokedSessions) SetUserBlocked(string userId, bool isBlocked)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        using var update = connection.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = "UPDATE Users SET IsBlocked = $isBlocked WHERE Id = $userId";
        update.Parameters.AddWithValue("$isBlocked", isBlocked);
        update.Parameters.AddWithValue("$userId", userId);
        if (update.ExecuteNonQuery() != 1)
        {
            transaction.Rollback();
            return (false, 0);
        }

        var revokedSessions = 0;
        if (isBlocked)
        {
            using var revoke = connection.CreateCommand();
            revoke.Transaction = transaction;
            revoke.CommandText = "DELETE FROM Sessions WHERE UserId = $userId";
            revoke.Parameters.AddWithValue("$userId", userId);
            revokedSessions = revoke.ExecuteNonQuery();
        }

        transaction.Commit();
        return (true, revokedSessions);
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

    public bool IsPermissionGranted(UserRole role, Permission permission)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT EXISTS(
                SELECT 1
                FROM RolePermissions rp
                JOIN Roles r ON r.Id = rp.RoleId
                JOIN Permissions p ON p.Id = rp.PermissionId
                WHERE r.Name = $role AND p.Name = $permission
            )
            """;
        command.Parameters.AddWithValue("$role", role.ToString());
        command.Parameters.AddWithValue("$permission", permission.ToString());
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) == 1;
    }

    public bool CreateSession(
        Guid sessionId,
        string tokenHash,
        string userId,
        DateTimeOffset createdAt,
        DateTimeOffset expiresAt,
        DateTimeOffset lastActivityAt)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO Sessions(SessionId, TokenHash, UserId, CreatedAt, ExpiresAt, LastActivityAt)
            SELECT $sessionId, $tokenHash, Id, $createdAt, $expiresAt, $lastActivityAt
            FROM Users
            WHERE Id = $userId AND IsBlocked = 0
            """;
        command.Parameters.AddWithValue("$sessionId", sessionId.ToString("N"));
        command.Parameters.AddWithValue("$tokenHash", tokenHash);
        command.Parameters.AddWithValue("$userId", userId);
        command.Parameters.AddWithValue("$createdAt", FormatDatabaseTime(createdAt));
        command.Parameters.AddWithValue("$expiresAt", FormatDatabaseTime(expiresAt));
        command.Parameters.AddWithValue("$lastActivityAt", FormatDatabaseTime(lastActivityAt));
        if (command.ExecuteNonQuery() != 1)
        {
            transaction.Rollback();
            return false;
        }

        transaction.Commit();
        return true;
    }

    public ServerSession? GetAndTouchSession(
        string tokenHash,
        string rawToken,
        DateTimeOffset now,
        TimeSpan idleLifetime)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var select = connection.CreateCommand();
        select.Transaction = transaction;
        select.CommandText = """
            SELECT SessionId, UserId, CreatedAt, ExpiresAt, LastActivityAt
            FROM Sessions
            WHERE TokenHash = $tokenHash
            """;
        select.Parameters.AddWithValue("$tokenHash", tokenHash);

        string? sessionId = null;
        string? userId = null;
        DateTimeOffset createdAt = default;
        DateTimeOffset expiresAt = default;
        DateTimeOffset lastActivityAt = default;
        using (var reader = select.ExecuteReader())
        {
            if (reader.Read())
            {
                sessionId = reader.GetString(0);
                userId = reader.GetString(1);
                createdAt = ParseDatabaseTime(reader.GetString(2));
                expiresAt = ParseDatabaseTime(reader.GetString(3));
                lastActivityAt = ParseDatabaseTime(reader.GetString(4));
            }
        }

        if (sessionId is null || userId is null)
        {
            transaction.Rollback();
            return null;
        }

        if (expiresAt <= now || lastActivityAt.Add(idleLifetime) <= now)
        {
            using var delete = connection.CreateCommand();
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM Sessions WHERE TokenHash = $tokenHash";
            delete.Parameters.AddWithValue("$tokenHash", tokenHash);
            delete.ExecuteNonQuery();
            transaction.Commit();
            return null;
        }

        using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = "UPDATE Sessions SET LastActivityAt = $lastActivityAt WHERE TokenHash = $tokenHash";
            update.Parameters.AddWithValue("$lastActivityAt", FormatDatabaseTime(now));
            update.Parameters.AddWithValue("$tokenHash", tokenHash);
            update.ExecuteNonQuery();
        }

        transaction.Commit();
        return new ServerSession(Guid.ParseExact(sessionId, "N"), rawToken, userId, createdAt, expiresAt, now);
    }

    public void RevokeSession(string tokenHash)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Sessions WHERE TokenHash = $tokenHash";
        command.Parameters.AddWithValue("$tokenHash", tokenHash);
        command.ExecuteNonQuery();
    }

    public void RevokeAllSessionsForUser(string userId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Sessions WHERE UserId = $userId";
        command.Parameters.AddWithValue("$userId", userId);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<ActiveServerSession> GetActiveSessionsForUser(
        string userId,
        DateTimeOffset now,
        DateTimeOffset idleCutoff)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT SessionId, CreatedAt, ExpiresAt, LastActivityAt
            FROM Sessions
            WHERE UserId = $userId AND ExpiresAt > $now AND LastActivityAt > $idleCutoff
            ORDER BY LastActivityAt DESC
            """;
        command.Parameters.AddWithValue("$userId", userId);
        command.Parameters.AddWithValue("$now", FormatDatabaseTime(now));
        command.Parameters.AddWithValue("$idleCutoff", FormatDatabaseTime(idleCutoff));

        using var reader = command.ExecuteReader();
        var sessions = new List<ActiveServerSession>();
        while (reader.Read())
        {
            sessions.Add(new ActiveServerSession(
                Guid.ParseExact(reader.GetString(0), "N"),
                ParseDatabaseTime(reader.GetString(1)),
                ParseDatabaseTime(reader.GetString(2)),
                ParseDatabaseTime(reader.GetString(3))));
        }

        return sessions;
    }

    public bool RevokeSessionForUser(string userId, Guid sessionId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Sessions WHERE UserId = $userId AND SessionId = $sessionId";
        command.Parameters.AddWithValue("$userId", userId);
        command.Parameters.AddWithValue("$sessionId", sessionId.ToString("N"));
        return command.ExecuteNonQuery() == 1;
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
                LastTotpStep INTEGER NOT NULL DEFAULT -1,
                IsBlocked INTEGER NOT NULL DEFAULT 0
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
            CREATE TABLE IF NOT EXISTS Equipment (
                Id INTEGER PRIMARY KEY,
                Name TEXT NOT NULL,
                InventoryNumber TEXT NOT NULL UNIQUE,
                Laboratory TEXT NOT NULL,
                IsAvailable INTEGER NOT NULL DEFAULT 1
            );
            CREATE TABLE IF NOT EXISTS Certificates (
                StudentId TEXT PRIMARY KEY REFERENCES Users(Id),
                SafetyInstructionCompleted INTEGER NOT NULL DEFAULT 0,
                IssuedAt TEXT,
                ExpiresAt TEXT,
                IsActive INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS Bookings (
                Id TEXT PRIMARY KEY,
                EquipmentId INTEGER NOT NULL REFERENCES Equipment(Id),
                StudentId TEXT NOT NULL REFERENCES Users(Id),
                StartAtUtc TEXT NOT NULL,
                EndAtUtc TEXT NOT NULL,
                Status INTEGER NOT NULL,
                CreatedAtUtc TEXT NOT NULL,
                RejectionReason TEXT
            );
            CREATE INDEX IF NOT EXISTS IX_Bookings_Equipment_Time
                ON Bookings(EquipmentId, StartAtUtc, EndAtUtc);
            CREATE TABLE IF NOT EXISTS Sessions (
                SessionId TEXT NOT NULL UNIQUE,
                TokenHash TEXT PRIMARY KEY,
                UserId TEXT NOT NULL REFERENCES Users(Id) ON DELETE CASCADE,
                CreatedAt TEXT NOT NULL,
                ExpiresAt TEXT NOT NULL,
                LastActivityAt TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_Sessions_UserId ON Sessions(UserId);
            CREATE TABLE IF NOT EXISTS Roles (
                Id INTEGER PRIMARY KEY,
                Name TEXT NOT NULL UNIQUE
            );
            CREATE TABLE IF NOT EXISTS Permissions (
                Id INTEGER PRIMARY KEY,
                Name TEXT NOT NULL UNIQUE
            );
            CREATE TABLE IF NOT EXISTS RolePermissions (
                RoleId INTEGER NOT NULL REFERENCES Roles(Id) ON DELETE CASCADE,
                PermissionId INTEGER NOT NULL REFERENCES Permissions(Id) ON DELETE CASCADE,
                PRIMARY KEY(RoleId, PermissionId)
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
        var hasIsBlocked = false;
        using (var reader = columnCheck.ExecuteReader())
        {
            while (reader.Read())
            {
                var name = reader.GetString(1);
                if (string.Equals(name, "LastTotpStep", StringComparison.OrdinalIgnoreCase))
                {
                    hasLastTotpStep = true;
                }
                else if (string.Equals(name, "IsBlocked", StringComparison.OrdinalIgnoreCase))
                    hasIsBlocked = true;
            }
        }

        if (!hasLastTotpStep)
        {
            using var alter = connection.CreateCommand();
            alter.CommandText = "ALTER TABLE Users ADD COLUMN LastTotpStep INTEGER NOT NULL DEFAULT -1";
            alter.ExecuteNonQuery();
        }

        if (!hasIsBlocked)
        {
            using var alter = connection.CreateCommand();
            alter.CommandText = "ALTER TABLE Users ADD COLUMN IsBlocked INTEGER NOT NULL DEFAULT 0";
            alter.ExecuteNonQuery();
        }

        using var sessionColumnCheck = connection.CreateCommand();
        sessionColumnCheck.CommandText = "PRAGMA table_info(Sessions)";
        var hasSessionId = false;
        using (var reader = sessionColumnCheck.ExecuteReader())
        {
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), "SessionId", StringComparison.OrdinalIgnoreCase))
                {
                    hasSessionId = true;
                    break;
                }
            }
        }

        if (!hasSessionId)
        {
            using var alter = connection.CreateCommand();
            alter.CommandText = "ALTER TABLE Sessions ADD COLUMN SessionId TEXT";
            alter.ExecuteNonQuery();
        }

        using (var backfill = connection.CreateCommand())
        {
            backfill.CommandText = "UPDATE Sessions SET SessionId = lower(hex(randomblob(16))) WHERE SessionId IS NULL OR SessionId = ''";
            backfill.ExecuteNonQuery();
        }

        using (var index = connection.CreateCommand())
        {
            index.CommandText = "CREATE UNIQUE INDEX IF NOT EXISTS IX_Sessions_SessionId ON Sessions(SessionId)";
            index.ExecuteNonQuery();
        }

        SeedAuthorizationData(connection);
    }

    private static void SeedAuthorizationData(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        foreach (var role in Enum.GetValues<UserRole>())
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT OR IGNORE INTO Roles(Id, Name) VALUES ($id, $name)";
            command.Parameters.AddWithValue("$id", (int)role);
            command.Parameters.AddWithValue("$name", role.ToString());
            command.ExecuteNonQuery();
        }

        foreach (var permission in Enum.GetValues<Permission>())
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT OR IGNORE INTO Permissions(Id, Name) VALUES ($id, $name)";
            command.Parameters.AddWithValue("$id", (int)permission);
            command.Parameters.AddWithValue("$name", permission.ToString());
            command.ExecuteNonQuery();
        }

        foreach (var (role, permission) in DefaultRolePermissions)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT OR IGNORE INTO RolePermissions(RoleId, PermissionId)
                VALUES ($roleId, $permissionId)
                """;
            command.Parameters.AddWithValue("$roleId", (int)role);
            command.Parameters.AddWithValue("$permissionId", (int)permission);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static string FormatDatabaseTime(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseDatabaseTime(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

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
                GoogleSubject, TotpSecret, IsTotpEnabled, BackupCodeHashes, LastTotpStep, IsBlocked)
            VALUES (
                $id, $username, $fullName, $passwordHash, $role, $email, $emailVerified,
                $googleSubject, $totpSecret, $totpEnabled, $backupCodes, $lastTotpStep, $isBlocked)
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
                LastTotpStep = excluded.LastTotpStep,
                IsBlocked = excluded.IsBlocked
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
        command.Parameters.AddWithValue("$isBlocked", user.IsBlocked);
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
