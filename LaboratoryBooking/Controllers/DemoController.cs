using LaboratoryBooking.Models;
using LaboratoryBooking.Services;
using Microsoft.AspNetCore.Mvc;

namespace LaboratoryBooking.Controllers;

[ApiController]
[Route("api")]
public sealed class DemoController : ControllerBase
{
    private readonly InMemoryStore _store;
    private readonly RbacPolicyService _rbac;
    private readonly SessionService _sessions;

    public DemoController(
        InMemoryStore store,
        RbacPolicyService rbac,
        SessionService sessions)
    {
        _store = store;
        _rbac = rbac;
        _sessions = sessions;
    }

    [HttpGet("users")]
    public IActionResult GetUsers()
    {
        if (!TryGetUser(out var requester, out var error))
            return error!;
        if (!_rbac.IsAllowed(requester.Role, Permission.ViewUsers))
            return StatusCode(403, new { message = "Faqat kafedra mudiri foydalanuvchilar ro‘yxatini ko‘ra oladi." });

        return Ok(_store.Read(() => _store.Users.Values.Select(x => new
        {
            x.Id,
            x.FullName,
            Role = x.Role.ToString()
        }).ToArray()));
    }

    [HttpGet("certificates")]
    public IActionResult GetCertificates()
    {
        if (!TryGetUser(out var requester, out var error))
            return error!;
        if (!_rbac.IsAllowed(requester.Role, Permission.ViewCertificates)
            && !_rbac.IsAllowed(requester.Role, Permission.ViewOwnCertificate))
            return StatusCode(403, new { message = "Sertifikatlar ro‘yxatini ko‘rish uchun ruxsat yo‘q." });

        var now = DateTimeOffset.UtcNow;
        return Ok(_store.Read(() => _store.Certificates.Values.Select(x => new
        {
            x.StudentId,
            x.SafetyInstructionCompleted,
            x.IssuedAt,
            x.ExpiresAt,
            x.IsActive,
            IsCurrentlyValid = x.IsValidAt(now)
        }).Where(x => requester.Role != UserRole.Student || x.StudentId == requester.Id).ToArray()));
    }

    [HttpPost("students/{studentId}/certificate/renew")]
    public IActionResult RenewCertificate(string studentId, [FromBody] RenewCertificateRequest request)
    {
        if (!TryGetUser(out var requester, out var error))
        {
            return error!;
        }

        if (!_rbac.IsAllowed(requester.Role, Permission.RenewCertificate))
        {
            return StatusCode(403, new { message = "Sertifikat faqat laborant yoki kafedra mudiri tomonidan yangilanadi." });
        }

        if (!_store.Users.TryGetValue(studentId, out var student) || student.Role != UserRole.Student)
        {
            return NotFound(new { message = "Talaba topilmadi." });
        }

        if (request.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            return BadRequest(new { message = "Yangi sertifikat muddati kelajakda bo‘lishi kerak." });
        }

        _store.Write(() =>
        {
            var certificate = _store.Certificates.TryGetValue(studentId, out var existing)
                ? existing
                : new SafetyCertificate { StudentId = studentId };

            certificate.SafetyInstructionCompleted = request.SafetyInstructionCompleted;
            certificate.IssuedAt = DateTimeOffset.UtcNow;
            certificate.ExpiresAt = request.ExpiresAt;
            certificate.IsActive = request.SafetyInstructionCompleted;
            _store.Certificates[studentId] = certificate;
        });

        return Ok(new { message = "Xavfsizlik sertifikati yangilandi.", studentId, expiresAt = request.ExpiresAt });
    }

    [HttpPost("students/{studentId}/certificate/expire")]
    public IActionResult ExpireCertificate(string studentId)
    {
        if (!TryGetUser(out var requester, out var error))
        {
            return error!;
        }

        if (!_rbac.IsAllowed(requester.Role, Permission.RenewCertificate))
        {
            return StatusCode(403, new { message = "Sertifikat faqat laborant yoki kafedra mudiri tomonidan bekor qilinadi." });
        }

        if (!_store.Certificates.TryGetValue(studentId, out var certificate))
        {
            return NotFound(new { message = "Sertifikat topilmadi." });
        }

        _store.Write(() =>
        {
            certificate.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            certificate.IsActive = false;

            foreach (var booking in _store.Bookings.Values.Where(x =>
                x.StudentId == studentId
                && x.Status is BookingStatus.Pending or BookingStatus.Approved))
            {
                booking.Status = BookingStatus.Cancelled;
                booking.RejectionReason = "Sertifikat muddati tugaganligi sababli ruxsat avtomatik bekor qilindi.";
            }
        });

        return Ok(new { message = "Sertifikat muddati tugatildi; ruxsat avtomatik o‘chirildi.", studentId });
    }

    private bool TryGetUser(out User user, out IActionResult? error)
    {
        if (Request.Cookies.TryGetValue("LabReserve.Session", out var sessionId)
            && _sessions.TryGet(sessionId, out var session)
            && session is not null
            && _store.Users.TryGetValue(session.UserId, out var found))
        {
            user = found;
            error = null;
            return true;
        }

        user = null!;
        error = Unauthorized(new { message = "Tizimga kirilgan xavfsiz sessiya talab qilinadi." });
        return false;
    }
}
