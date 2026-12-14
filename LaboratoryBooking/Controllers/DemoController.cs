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
    private readonly SecurityAuditService _audit;

    public DemoController(
        InMemoryStore store,
        RbacPolicyService rbac,
        SessionService sessions,
        SecurityAuditService audit)
    {
        _store = store;
        _rbac = rbac;
        _sessions = sessions;
        _audit = audit;
    }

    [HttpGet("users")]
    public IActionResult GetUsers()
    {
        if (!TryGetUser(out var requester, out var error))
            return error!;
        if (!_rbac.IsAllowed(requester.Role, Permission.ViewUsers))
        {
            _audit.Record(HttpContext, requester.Id, "authorization.users.view", "denied");
            return StatusCode(403, new { message = "Faqat kafedra mudiri foydalanuvchilar ro‘yxatini ko‘ra oladi." });
        }

        return Ok(_store.Read(() => _store.Users.Values.Select(x => new
        {
            x.Id,
            x.FullName,
            Role = x.Role.ToString()
        }).ToArray()));
    }

    [HttpPut("users/{userId}/role")]
    public IActionResult UpdateRole(string userId, [FromBody] UpdateUserRoleRequest request)
    {
        if (!TryGetUser(out var requester, out var error))
            return error!;
        if (!_rbac.IsAllowed(requester.Role, Permission.ManageRoles))
        {
            _audit.Record(HttpContext, requester.Id, "authorization.role.change", "denied", $"target={userId}");
            return StatusCode(403, new { message = "Rollarni faqat kafedra mudiri boshqarishi mumkin." });
        }
        if (string.Equals(requester.Id, userId, StringComparison.OrdinalIgnoreCase))
        {
            _audit.Record(HttpContext, requester.Id, "role.change", "denied", "self role change");
            return StatusCode(403, new { message = "O‘z rolingizni o‘zgartira olmaysiz." });
        }
        if (!Enum.IsDefined(request.Role))
            return BadRequest(new { message = "Rol qiymati noto‘g‘ri." });

        User? target = null;
        var oldRole = UserRole.Student;
        var result = _store.WriteAuth(() =>
        {
            if (!_store.Users.TryGetValue(userId, out target))
                return "missing";
            oldRole = target.Role;
            if (oldRole == UserRole.DepartmentHead
                && request.Role != UserRole.DepartmentHead
                && _store.Users.Values.Count(x => x.Role == UserRole.DepartmentHead) <= 1)
                return "last-head";

            target.Role = request.Role;
            _store.SaveUser(target);
            return "updated";
        });

        if (result == "missing")
            return NotFound(new { message = "Foydalanuvchi topilmadi." });
        if (result == "last-head")
            return BadRequest(new { message = "Tizimda kamida bitta kafedra mudiri qolishi kerak." });

        _audit.Record(HttpContext, requester.Id, "role.change", "success", $"target={target!.Id};from={oldRole};to={request.Role}");
        return Ok(new { message = "Foydalanuvchi roli yangilandi.", userId, role = request.Role.ToString() });
    }

    [HttpGet("audit")]
    public IActionResult GetAudit([FromQuery] int limit = 100)
    {
        if (!TryGetUser(out var requester, out var error))
            return error!;
        if (!_rbac.IsAllowed(requester.Role, Permission.ViewAudit))
        {
            _audit.Record(HttpContext, requester.Id, "authorization.audit.view", "denied");
            return StatusCode(403, new { message = "Audit jurnalini faqat kafedra mudiri ko‘ra oladi." });
        }
        return Ok(_audit.GetRecent(limit));
    }

    [HttpGet("certificates")]
    public IActionResult GetCertificates()
    {
        if (!TryGetUser(out var requester, out var error))
            return error!;
        if (!_rbac.IsAllowed(requester.Role, Permission.ViewCertificates)
            && !_rbac.IsAllowed(requester.Role, Permission.ViewOwnCertificate))
        {
            _audit.Record(HttpContext, requester.Id, "authorization.certificates.view", "denied");
            return StatusCode(403, new { message = "Sertifikatlar ro‘yxatini ko‘rish uchun ruxsat yo‘q." });
        }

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
            _audit.Record(HttpContext, requester.Id, "authorization.certificate.renew", "denied");
            return StatusCode(403, new { message = "Sertifikat faqat laborant yoki kafedra mudiri tomonidan yangilanadi." });
        }

        var student = _store.Read(() =>
            _store.Users.TryGetValue(studentId, out var found) ? found : null);
        if (student is null || student.Role != UserRole.Student)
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
            _audit.Record(HttpContext, requester.Id, "authorization.certificate.expire", "denied");
            return StatusCode(403, new { message = "Sertifikat faqat laborant yoki kafedra mudiri tomonidan bekor qilinadi." });
        }

        var expired = _store.WriteAuth(() =>
        {
            if (!_store.Certificates.TryGetValue(studentId, out var certificate))
            {
                return false;
            }

            certificate.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            certificate.IsActive = false;

            foreach (var booking in _store.Bookings.Values.Where(x =>
                x.StudentId == studentId
                && x.Status is BookingStatus.Pending or BookingStatus.Approved))
            {
                booking.Status = BookingStatus.Cancelled;
                booking.RejectionReason = "Sertifikat muddati tugaganligi sababli ruxsat avtomatik bekor qilindi.";
            }

            return true;
        });

        if (!expired)
        {
            return NotFound(new { message = "Sertifikat topilmadi." });
        }

        return Ok(new { message = "Sertifikat muddati tugatildi; ruxsat avtomatik o‘chirildi.", studentId });
    }

    private bool TryGetUser(out User user, out IActionResult? error)
    {
        if (Request.Cookies.TryGetValue("LabReserve.Session", out var sessionId)
            && _sessions.TryGet(sessionId, out var session)
            && session is not null)
        {
            var found = _store.Read(() =>
                _store.Users.TryGetValue(session.UserId, out var current) ? current : null);
            if (found is not null)
            {
                user = found;
                error = null;
                return true;
            }
        }

        user = null!;
        _audit.Record(HttpContext, null, "authorization.request", "denied");
        error = Unauthorized(new { message = "Tizimga kirilgan xavfsiz sessiya talab qilinadi." });
        return false;
    }
}
