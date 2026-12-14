using LaboratoryBooking.Models;
using LaboratoryBooking.Authorization;
using LaboratoryBooking.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LaboratoryBooking.Controllers;

[ApiController]
[Authorize]
[Route("api")]
public sealed class DemoController : ControllerBase
{
    private readonly InMemoryStore _store;
    private readonly SecurityAuditService _audit;

    public DemoController(
        InMemoryStore store,
        SecurityAuditService audit)
    {
        _store = store;
        _audit = audit;
    }

    [HttpGet("users")]
    [Authorize(Policy = nameof(Permission.ViewUsers))]
    public IActionResult GetUsers()
    {
        return Ok(_store.Read(() => _store.Users.Values.Select(x => new
        {
            x.Id,
            x.FullName,
            Role = x.Role.ToString()
        }).ToArray()));
    }

    [HttpPut("users/{userId}/role")]
    [Authorize(Policy = nameof(Permission.ManageRoles))]
    public IActionResult UpdateRole(string userId, [FromBody] UpdateUserRoleRequest request)
    {
        var requester = User.GetAuthenticatedUser();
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
    [Authorize(Policy = nameof(Permission.ViewAudit))]
    public IActionResult GetAudit([FromQuery] int limit = 100)
    {
        return Ok(_audit.GetRecent(limit));
    }

    [HttpGet("certificates")]
    [Authorize(Policy = AuthorizationPolicies.ViewCertificatesOrOwn)]
    public IActionResult GetCertificates()
    {
        var requester = User.GetAuthenticatedUser();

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
    [Authorize(Policy = nameof(Permission.RenewCertificate))]
    public IActionResult RenewCertificate(string studentId, [FromBody] RenewCertificateRequest request)
    {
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
    [Authorize(Policy = nameof(Permission.RenewCertificate))]
    public IActionResult ExpireCertificate(string studentId)
    {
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
}
