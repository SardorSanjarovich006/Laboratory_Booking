namespace LaboratoryBooking.Models;

public enum UserRole
{
    Student,
    LabAssistant,
    DepartmentHead
}

public enum BookingStatus
{
    Pending,
    Approved,
    CheckedOut,
    Completed,
    Cancelled,
    Rejected
}

public enum BookingCreateResult
{
    Created,
    EquipmentNotFound,
    TimeConflict
}

public sealed class User
{
    public required string Id { get; init; }
    public required string Username { get; init; }
    public required string FullName { get; init; }
    public required string PasswordHash { get; set; }
    public required UserRole Role { get; set; }
    public string? Email { get; set; }
    public bool EmailVerified { get; set; }
    public string? GoogleSubject { get; set; }
    public string? TotpSecret { get; set; }
    public bool IsTotpEnabled { get; set; }
    public long LastTotpStep { get; set; } = -1;
    public List<string> BackupCodeHashes { get; set; } = [];
    public bool IsBlocked { get; set; }
}

public sealed class Equipment
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required string InventoryNumber { get; init; }
    public required string Laboratory { get; init; }
    public bool IsAvailable { get; set; } = true;
}

public sealed class SafetyCertificate
{
    public required string StudentId { get; init; }
    public bool SafetyInstructionCompleted { get; set; }
    public DateTimeOffset? IssuedAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public bool IsActive { get; set; }

    public bool IsValidAt(DateTimeOffset now) =>
        IsActive
        && SafetyInstructionCompleted
        && IssuedAt.HasValue
        && ExpiresAt.HasValue
        && ExpiresAt.Value > now;
}

public sealed class Booking
{
    public required Guid Id { get; init; }
    public required int EquipmentId { get; init; }
    public required string StudentId { get; init; }
    public required DateTimeOffset StartAt { get; init; }
    public required DateTimeOffset EndAt { get; init; }
    public BookingStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public string? RejectionReason { get; set; }
}
