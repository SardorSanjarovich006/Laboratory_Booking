namespace LaboratoryBooking.Models;

public sealed record CreateBookingRequest(DateTimeOffset StartAt, DateTimeOffset EndAt);

public sealed record RenewCertificateRequest(DateTimeOffset ExpiresAt, bool SafetyInstructionCompleted = true);

public sealed record RejectBookingRequest(string Reason);

public sealed record RegisterRequest(
    string Username,
    string Password,
    string FullName,
    UserRole Role,
    string Email);

public sealed record LoginRequest(string Username, string Password, string? TotpCode = null);

public sealed record TotpSetupRequest(string? CurrentCode = null);

public sealed record TotpVerifyRequest(string Code);

public sealed record PasswordResetRequest(string Email);

public sealed record PasswordResetConfirmRequest(string Token, string NewPassword);

public sealed record EmailVerificationRequest(string Token);

public sealed record UpdateUserRoleRequest(UserRole Role);

// Mass assignment himoyasi (T4): profil so‘rovi faqat ruxsat etilgan maydonlarni qabul qiladi.
// So‘rovga qo‘shilgan role, isBlocked, emailVerified kabi maydonlar bu DTO’da yo‘q va e’tiborsiz qoldiriladi.
public sealed record UpdateProfileRequest(string FullName);
