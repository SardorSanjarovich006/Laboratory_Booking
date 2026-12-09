namespace LaboratoryBooking.Models;

public sealed record CreateBookingRequest(DateTimeOffset StartAt, DateTimeOffset EndAt);

public sealed record RenewCertificateRequest(DateTimeOffset ExpiresAt, bool SafetyInstructionCompleted = true);

public sealed record RejectBookingRequest(string Reason);
