using LaboratoryBooking.Models;

namespace LaboratoryBooking.Services;

public sealed class InMemoryStore
{
    private readonly object _sync = new();

    public Dictionary<string, User> Users { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["student-1"] = new User
        {
            Id = "student-1",
            FullName = "JONIMQULOV SARDOR SANJAR O‘G‘LI",
            Role = UserRole.Student
        },
        ["lab-1"] = new User
        {
            Id = "lab-1",
            FullName = "Laborant",
            Role = UserRole.LabAssistant
        },
        ["head-1"] = new User
        {
            Id = "head-1",
            FullName = "Kafedra mudiri",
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
}
