using LaboratoryBooking.Models;

namespace LaboratoryBooking.Services;

public sealed class InMemoryStore
{
    private readonly object _sync = new();
    private readonly SecurityDatabase _securityDatabase;

    public Dictionary<string, User> Users { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["student-1"] = new User
        {
            Id = "student-1",
            Username = "student",
            Email = "student@example.edu",
            EmailVerified = true,
            FullName = "JONIMQULOV SARDOR SANJAR O‘G‘LI",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("Sardor!Lab2026", workFactor: 12),
            Role = UserRole.Student
        },
        ["lab-1"] = new User
        {
            Id = "lab-1",
            Username = "lab",
            Email = "lab@example.edu",
            EmailVerified = true,
            FullName = "Laborant",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("Laborant!2026", workFactor: 12),
            Role = UserRole.LabAssistant
        },
        ["head-1"] = new User
        {
            Id = "head-1",
            Username = "head",
            Email = "head@example.edu",
            EmailVerified = true,
            FullName = "Kafedra mudiri",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("Kafedra!2026", workFactor: 12),
            Role = UserRole.DepartmentHead
        }
    };

    public Dictionary<int, Equipment> Equipment { get; } = new()
    {
        [1] = new Equipment
        {
            Id = 1,
            Name = "Digital osiloskop",
            InventoryNumber = "LAB-OSC-001",
            Laboratory = "Fizika laboratoriyasi"
        },
        [2] = new Equipment
        {
            Id = 2,
            Name = "Spektrometr",
            InventoryNumber = "LAB-SPC-002",
            Laboratory = "Kimyo laboratoriyasi"
        },
        [3] = new Equipment
        {
            Id = 3,
            Name = "3D printer",
            InventoryNumber = "LAB-3DP-003",
            Laboratory = "Muhandislik laboratoriyasi"
        }
    };

    public Dictionary<string, SafetyCertificate> Certificates { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["student-1"] = new SafetyCertificate
        {
            StudentId = "student-1",
            SafetyInstructionCompleted = true,
            IssuedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddMonths(6),
            IsActive = true
        }
    };

    public Dictionary<Guid, Booking> Bookings { get; } = new();

    public InMemoryStore(SecurityDatabase securityDatabase)
    {
        _securityDatabase = securityDatabase;
        securityDatabase.SeedUsersIfEmpty(Users.Values);
        Users.Clear();
        foreach (var user in securityDatabase.LoadUsers())
        {
            Users[user.Id] = user;
        }
    }

    public void SaveUser(User user) => _securityDatabase.SaveUser(user);

    public T Read<T>(Func<T> read)
    {
        lock (_sync)
        {
            return read();
        }
    }

    public void Write(Action write)
    {
        lock (_sync)
        {
            write();
        }
    }

    public T WriteAuth<T>(Func<T> write)
    {
        lock (_sync)
        {
            return write();
        }
    }
}
