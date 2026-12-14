using System.Security.Cryptography;
using LaboratoryBooking.Models;

namespace LaboratoryBooking.Services;

public sealed class InMemoryStore
{
    private readonly object _sync = new();
    private readonly SecurityDatabase _securityDatabase;

    public Dictionary<string, User> Users { get; } = new(StringComparer.OrdinalIgnoreCase);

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

    public InMemoryStore(SecurityDatabase securityDatabase, IConfiguration configuration)
    {
        _securityDatabase = securityDatabase;
        var generatedPasswords = new Dictionary<string, string>();
        securityDatabase.SeedUsersIfEmpty(() => CreateSeedUsers(configuration, generatedPasswords));
        if (generatedPasswords.Count > 0)
        {
            Console.WriteLine("Generated seed passwords (shown once):");
            foreach (var (username, password) in generatedPasswords)
            {
                Console.WriteLine($"{username}: {password}");
            }
        }

        Users.Clear();
        foreach (var user in securityDatabase.LoadUsers())
        {
            Users[user.Id] = user;
        }
    }

    private static IEnumerable<User> CreateSeedUsers(
        IConfiguration configuration,
        IDictionary<string, string> generatedPasswords)
    {
        var studentPassword = GetSeedPassword(configuration, "SEED:StudentPassword", "student", generatedPasswords);
        var labPassword = GetSeedPassword(configuration, "SEED:LabAssistantPassword", "lab", generatedPasswords);
        var headPassword = GetSeedPassword(configuration, "SEED:DepartmentHeadPassword", "head", generatedPasswords);

        return
        [
            new User
            {
                Id = "student-1",
                Username = "student",
                Email = "student@example.edu",
                EmailVerified = true,
                FullName = "JONIMQULOV SARDOR SANJAR O‘G‘LI",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(studentPassword, workFactor: 12),
                Role = UserRole.Student
            },
            new User
            {
                Id = "lab-1",
                Username = "lab",
                Email = "lab@example.edu",
                EmailVerified = true,
                FullName = "Laborant",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(labPassword, workFactor: 12),
                Role = UserRole.LabAssistant
            },
            new User
            {
                Id = "head-1",
                Username = "head",
                Email = "head@example.edu",
                EmailVerified = true,
                FullName = "Kafedra mudiri",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(headPassword, workFactor: 12),
                Role = UserRole.DepartmentHead
            }
        ];
    }

    private static string GetSeedPassword(
        IConfiguration configuration,
        string configurationKey,
        string username,
        IDictionary<string, string> generatedPasswords)
    {
        var password = configuration[configurationKey];
        if (!string.IsNullOrWhiteSpace(password))
        {
            return password;
        }

        password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        generatedPasswords[username] = password;
        return password;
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
