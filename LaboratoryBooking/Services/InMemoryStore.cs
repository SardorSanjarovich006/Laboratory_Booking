using System.Security.Cryptography;
using LaboratoryBooking.Models;

namespace LaboratoryBooking.Services;

public sealed class InMemoryStore
{
    private readonly object _sync = new();
    private readonly SecurityDatabase _securityDatabase;

    public Dictionary<string, User> Users { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<int, Equipment> Equipment { get; } = new();

    public Dictionary<string, SafetyCertificate> Certificates { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<Guid, Booking> Bookings { get; } = new();

    public InMemoryStore(SecurityDatabase securityDatabase, IConfiguration configuration)
    {
        _securityDatabase = securityDatabase;
        var generatedPasswords = new Dictionary<string, string>();
        var usersSeeded = securityDatabase.SeedUsersIfEmpty(() =>
            CreateSeedUsers(configuration, generatedPasswords));
        if (generatedPasswords.Count > 0)
        {
            Console.WriteLine("Generated seed passwords (shown once):");
            foreach (var (username, password) in generatedPasswords)
            {
                Console.WriteLine($"{username}: {password}");
            }
        }

        securityDatabase.SeedDefaultDomainData(usersSeeded);

        Users.Clear();
        foreach (var user in securityDatabase.LoadUsers())
        {
            Users[user.Id] = user;
        }

        foreach (var equipment in securityDatabase.LoadEquipment())
        {
            Equipment[equipment.Id] = equipment;
        }

        foreach (var certificate in securityDatabase.LoadCertificates())
        {
            Certificates[certificate.StudentId] = certificate;
        }

        foreach (var booking in securityDatabase.LoadBookings())
        {
            Bookings[booking.Id] = booking;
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

    public void SaveUser(User user)
    {
        lock (_sync)
        {
            _securityDatabase.SaveUser(user);
        }
    }

    public (bool UserFound, bool LastActiveDepartmentHead, int RevokedSessions) SetUserBlocked(
        string userId,
        bool isBlocked)
    {
        lock (_sync)
        {
            if (!Users.TryGetValue(userId, out var user))
            {
                return (false, false, 0);
            }

            if (isBlocked
                && !user.IsBlocked
                && user.Role == UserRole.DepartmentHead
                && Users.Values.Count(x => x.Role == UserRole.DepartmentHead && !x.IsBlocked) <= 1)
            {
                return (true, true, 0);
            }

            var result = _securityDatabase.SetUserBlocked(userId, isBlocked);
            if (!result.UserFound)
            {
                return (false, false, 0);
            }

            user.IsBlocked = isBlocked;
            return (true, false, result.RevokedSessions);
        }
    }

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
            PersistDomainState();
        }
    }

    public T WriteAuth<T>(Func<T> write)
    {
        lock (_sync)
        {
            var result = write();
            PersistDomainState();
            return result;
        }
    }

    public BookingCreateResult TryCreateBooking(Booking booking)
    {
        lock (_sync)
        {
            var result = _securityDatabase.TryCreateBooking(booking);
            if (result == BookingCreateResult.Created)
            {
                Bookings[booking.Id] = booking;
            }

            return result;
        }
    }

    private void PersistDomainState() =>
        _securityDatabase.SaveDomainState(Equipment.Values, Certificates.Values, Bookings.Values);
}
