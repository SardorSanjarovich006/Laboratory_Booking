using LaboratoryBooking.Models;

namespace LaboratoryBooking.Services;

public sealed class AbacPolicyService
{
    private readonly InMemoryStore _store;

    public AbacPolicyService(InMemoryStore store)
    {
        _store = store;
    }

    public (bool Allowed, string Reason) CanStudentBook(string studentId)
    {
        var now = DateTimeOffset.UtcNow;

        return _store.WriteAuth(() =>
        {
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
                certificate.IsActive = false;
                if (certificate.ExpiresAt.HasValue && certificate.ExpiresAt.Value <= now)
                {
                    CancelFutureBookings(studentId, now);
                }
                return (false, "Xavfsizlik instruktaji sertifikati muddati tugagan yoki faol emas.");
            }

            return (true, "Ruxsat berildi.");
        });
    }

    public void RevokeExpiredCertificates()
    {
        var now = DateTimeOffset.UtcNow;

        _store.Write(() =>
        {
            foreach (var certificate in _store.Certificates.Values)
            {
                if (certificate.ExpiresAt.HasValue && certificate.ExpiresAt.Value <= now)
                {
                    certificate.IsActive = false;
                    CancelFutureBookings(certificate.StudentId, now);
                }
            }
        });
    }

    private void CancelFutureBookings(string studentId, DateTimeOffset now)
    {
        foreach (var booking in _store.Bookings.Values.Where(x =>
            x.StudentId == studentId
            && x.Status is BookingStatus.Pending or BookingStatus.Approved
            && x.StartAt > now))
        {
            booking.Status = BookingStatus.Cancelled;
            booking.RejectionReason = "Sertifikat muddati tugaganligi sababli ruxsat avtomatik bekor qilindi.";
        }
    }
}
