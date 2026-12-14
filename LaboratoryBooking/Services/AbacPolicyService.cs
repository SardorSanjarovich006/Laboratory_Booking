using LaboratoryBooking.Models;

namespace LaboratoryBooking.Services;

public sealed class AbacPolicyService
{
    private readonly InMemoryStore _store;
    private readonly SecurityAuditService _audit;

    public AbacPolicyService(InMemoryStore store, SecurityAuditService audit)
    {
        _store = store;
        _audit = audit;
    }

    public (bool Allowed, string Reason) CanStudentBook(string studentId)
    {
        var now = DateTimeOffset.UtcNow;
        ExpiredCertificateAudit? expirationAudit = null;

        var decision = _store.WriteAuth(() =>
        {
            if (_store.Certificates.TryGetValue(studentId, out var existingCertificate))
            {
                expirationAudit = RevokeIfExpired(existingCertificate, now);
            }

            if (!_store.Users.TryGetValue(studentId, out var user) || user.Role != UserRole.Student)
            {
                return (false, "Faqat talaba jihoz band qilishi mumkin.");
            }

            if (!_store.Certificates.TryGetValue(studentId, out var certificate))
            {
                return (false, "Sertifikat mavjud emas. Avval xavfsizlik instruktaji o‘tkazilishi kerak.");
            }

            if (!certificate.SafetyInstructionCompleted)
            {
                return (false, "Jihozni band qilishdan oldin xavfsizlik instruktajidan o‘tish kerak.");
            }

            if (!certificate.IsActive
                || !certificate.IssuedAt.HasValue
                || !certificate.ExpiresAt.HasValue
                || certificate.ExpiresAt.Value <= now)
            {
                return (false, "Xavfsizlik instruktaji sertifikati muddati tugagan yoki faol emas.");
            }

            return (true, "Ruxsat berildi.");
        });

        if (expirationAudit is not null)
        {
            _audit.RecordSystem(
                expirationAudit.StudentId,
                "certificate.expired",
                "success",
                $"trigger=lazy;cancelledBookings={expirationAudit.CancelledBookingCount}");
        }

        return decision;
    }

    public void RevokeExpiredCertificates()
    {
        var now = DateTimeOffset.UtcNow;
        var expirationAudits = _store.WriteAuth(() =>
        {
            var audits = new List<ExpiredCertificateAudit>();
            foreach (var certificate in _store.Certificates.Values)
            {
                var expirationAudit = RevokeIfExpired(certificate, now);
                if (expirationAudit is not null)
                {
                    audits.Add(expirationAudit);
                }
            }

            return audits;
        });

        foreach (var expirationAudit in expirationAudits)
        {
            _audit.RecordSystem(
                expirationAudit.StudentId,
                "certificate.expired",
                "success",
                $"trigger=worker;cancelledBookings={expirationAudit.CancelledBookingCount}");
        }
    }

    public (bool Found, int CancelledBookingCount) ExpireCertificate(string studentId)
    {
        var now = DateTimeOffset.UtcNow;
        var result = _store.WriteAuth<(bool Found, int CancelledBookingCount)>(() =>
        {
            if (!_store.Certificates.TryGetValue(studentId, out var certificate))
            {
                return (false, 0);
            }

            certificate.ExpiresAt = now.AddMinutes(-1);
            certificate.IsActive = false;
            var cancelledBookingCount = CancelActiveBookings(studentId);
            return (true, cancelledBookingCount);
        });

        if (result.Found)
        {
            _audit.RecordSystem(
                studentId,
                "certificate.expired",
                "success",
                $"trigger=manual;cancelledBookings={result.CancelledBookingCount}");
        }

        return result;
    }

    private ExpiredCertificateAudit? RevokeIfExpired(
        SafetyCertificate certificate,
        DateTimeOffset now)
    {
        if (!certificate.ExpiresAt.HasValue || certificate.ExpiresAt.Value > now)
        {
            return null;
        }

        var wasActive = certificate.IsActive;
        certificate.IsActive = false;
        var cancelledBookingCount = CancelActiveBookings(certificate.StudentId);
        return wasActive || cancelledBookingCount > 0
            ? new ExpiredCertificateAudit(certificate.StudentId, cancelledBookingCount)
            : null;
    }

    private int CancelActiveBookings(string studentId)
    {
        var activeBookings = _store.Bookings.Values
            .Where(x => x.StudentId == studentId
                && (x.Status is BookingStatus.Pending or BookingStatus.Approved))
            .ToArray();

        foreach (var booking in activeBookings)
        {
            booking.Status = BookingStatus.Cancelled;
            booking.RejectionReason = "Sertifikat muddati tugaganligi sababli ruxsat avtomatik bekor qilindi.";
        }

        return activeBookings.Length;
    }

    private sealed record ExpiredCertificateAudit(string StudentId, int CancelledBookingCount);
}
