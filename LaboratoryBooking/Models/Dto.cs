namespace LaboratoryBooking.Models;

public sealed record CreateBookingRequest(DateTimeOffset StartAt, DateTimeOffset EndAt);

public sealed record RenewCertificateRequest(DateTimeOffset ExpiresAt, bool SafetyInstructionCompleted = true);

public sealed record RejectBookingRequest(string Reason);

public sealed record RegisterRequest(
    string Username,
    string Password,
    string FullName,
    UserRole Role);

public sealed record LoginRequest(string Username, string Password);
