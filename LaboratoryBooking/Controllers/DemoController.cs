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
    private readonly AbacPolicyService _policy;
    private readonly SessionService _sessions;
    private readonly SecurityAuditService _audit;

    public DemoController(
        InMemoryStore store,
        AbacPolicyService policy,
        SessionService sessions,
        SecurityAuditService audit)
    {
        _store = store;
        _policy = policy;
        _sessions = sessions;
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
            Role = x.Role.ToString(),
            x.IsBlocked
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
            if (!target.IsBlocked
                && oldRole == UserRole.DepartmentHead
                && request.Role != UserRole.DepartmentHead
                && _store.Users.Values.Count(x => x.Role == UserRole.DepartmentHead && !x.IsBlocked) <= 1)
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

    [HttpPost("users/{userId}/block")]
    [Authorize(Policy = nameof(Permission.ManageRoles))]
    public IActionResult BlockUser(string userId)
    {
        var requester = User.GetAuthenticatedUser();
        if (string.Equals(requester.Id, userId, StringComparison.OrdinalIgnoreCase))
        {
            _audit.Record(HttpContext, requester.Id, "user.block", "denied", "self_block");
            return StatusCode(403, new { message = "O‘zingizni bloklay olmaysiz." });
        }

        var result = _store.SetUserBlocked(userId, true);
        if (!result.UserFound)
        {
            _audit.Record(HttpContext, requester.Id, "user.block", "denied", $"target={userId};user_not_found");
            return NotFound(new { message = "Foydalanuvchi topilmadi." });
        }

        if (result.LastActiveDepartmentHead)
        {
            _audit.Record(HttpContext, requester.Id, "user.block", "denied", $"target={userId};last_active_head");
            return BadRequest(new { message = "Tizimda kamida bitta faol kafedra mudiri qolishi kerak." });
        }

        _audit.Record(HttpContext, requester.Id, "user.block", "success", $"target={userId};revokedSessions={result.RevokedSessions}");
        return Ok(new { userId, isBlocked = true, revokedSessions = result.RevokedSessions });
    }

    [HttpPost("users/{userId}/unblock")]
    [Authorize(Policy = nameof(Permission.ManageRoles))]
    public IActionResult UnblockUser(string userId)
    {
        var requester = User.GetAuthenticatedUser();
        var result = _store.SetUserBlocked(userId, false);
        if (!result.UserFound)
        {
            _audit.Record(HttpContext, requester.Id, "user.unblock", "denied", $"target={userId};user_not_found");
            return NotFound(new { message = "Foydalanuvchi topilmadi." });
        }

        _audit.Record(HttpContext, requester.Id, "user.unblock", "success", $"target={userId}");
        return Ok(new { userId, isBlocked = false });
    }

    [HttpGet("users/{userId}/sessions")]
    [Authorize(Policy = nameof(Permission.ManageRoles))]
    public IActionResult GetUserSessions(string userId)
    {
        var requester = User.GetAuthenticatedUser();
        if (!_store.Read(() => _store.Users.ContainsKey(userId)))
        {
            _audit.Record(HttpContext, requester.Id, "sessions.view", "denied", $"target={userId};user_not_found");
            return NotFound(new { message = "Foydalanuvchi topilmadi." });
        }

        var currentSessionId = User.FindFirst("labreserve:session-id")?.Value;
        var sessions = _sessions.GetActiveSessionsForUser(userId)
            .Select(session => new
            {
                session.SessionId,
                session.CreatedAt,
                session.ExpiresAt,
                session.LastActivityAt,
                IsCurrent = string.Equals(
                    currentSessionId,
                    session.SessionId.ToString("N"),
                    StringComparison.Ordinal)
            })
            .ToArray();

        _audit.Record(HttpContext, requester.Id, "sessions.view", "success", $"target={userId};count={sessions.Length}");
        return Ok(sessions);
    }

    [HttpDelete("users/{userId}/sessions/{sessionId:guid}")]
    [Authorize(Policy = nameof(Permission.ManageRoles))]
    public IActionResult RevokeUserSession(string userId, Guid sessionId)
    {
        var requester = User.GetAuthenticatedUser();
        if (!_store.Read(() => _store.Users.ContainsKey(userId)))
        {
            _audit.Record(HttpContext, requester.Id, "session.revoke", "denied", $"target={userId};user_not_found");
            return NotFound(new { message = "Foydalanuvchi topilmadi." });
        }

        if (!_sessions.RevokeForUser(userId, sessionId))
        {
            _audit.Record(
                HttpContext,
                requester.Id,
                "session.revoke",
                "denied",
                $"target={userId};session={sessionId:N};session_not_found");
            return NotFound(new { message = "Faol sessiya topilmadi." });
        }

        _audit.Record(HttpContext, requester.Id, "session.revoke", "success", $"target={userId};session={sessionId:N}");
        return NoContent();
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
        return Ok(_store.Read(() =>
        {
            // Xodimlar sertifikati hali yo‘q talabalarni ham ko‘radi, shunda ularga birinchi sertifikatni berish mumkin.
            var studentIds = requester.Role == UserRole.Student
                ? new[] { requester.Id }
                : _store.Users.Values.Where(x => x.Role == UserRole.Student).Select(x => x.Id)
                    .Union(_store.Certificates.Keys).ToArray();

            return studentIds.Select(id =>
            {
                _store.Certificates.TryGetValue(id, out var x);
                return new
                {
                    StudentId = id,
                    StudentName = _store.Users.TryGetValue(id, out var student) ? student.FullName : null,
                    SafetyInstructionCompleted = x?.SafetyInstructionCompleted ?? false,
                    IssuedAt = x?.IssuedAt,
                    ExpiresAt = x?.ExpiresAt,
                    IsActive = x?.IsActive ?? false,
                    IsCurrentlyValid = x?.IsValidAt(now) ?? false
                };
            }).OrderBy(x => x.StudentName).ToArray();
        }));
    }

    [HttpPost("students/{studentId}/certificate/renew")]
    [Authorize(Policy = nameof(Permission.RenewCertificate))]
    public IActionResult RenewCertificate(string studentId, [FromBody] RenewCertificateRequest request)
    {
        var requester = User.GetAuthenticatedUser();
        var student = _store.Read(() =>
            _store.Users.TryGetValue(studentId, out var found) ? found : null);
        if (student is null || student.Role != UserRole.Student)
        {
            _audit.Record(HttpContext, requester.Id, "certificate.renew", "denied", $"target={studentId};student_not_found");
            return NotFound(new { message = "Talaba topilmadi." });
        }

        var now = DateTimeOffset.UtcNow;
        if (request.ExpiresAt <= now || request.ExpiresAt > now.AddMonths(12))
        {
            _audit.Record(HttpContext, requester.Id, "certificate.renew", "denied", $"target={studentId};invalid_expiry");
            return BadRequest(new { message = "Sertifikat muddati hozirdan keyin va ko‘pi bilan 12 oy bo‘lishi kerak." });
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

        _audit.Record(
            HttpContext,
            requester.Id,
            "certificate.renew",
            "success",
            $"target={studentId};expiresAt={request.ExpiresAt:O};instructionCompleted={request.SafetyInstructionCompleted}");
        return Ok(new { message = "Xavfsizlik sertifikati yangilandi.", studentId, expiresAt = request.ExpiresAt });
    }

    [HttpPost("students/{studentId}/certificate/expire")]
    [Authorize(Policy = nameof(Permission.RenewCertificate))]
    public IActionResult ExpireCertificate(string studentId)
    {
        var requester = User.GetAuthenticatedUser();
        var result = _policy.ExpireCertificate(studentId);

        if (!result.Found)
        {
            _audit.Record(HttpContext, requester.Id, "certificate.expire", "denied", $"target={studentId};certificate_not_found");
            return NotFound(new { message = "Sertifikat topilmadi." });
        }

        _audit.Record(
            HttpContext,
            requester.Id,
            "certificate.expire",
            "success",
            $"target={studentId};cancelledBookings={result.CancelledBookingCount}");
        return Ok(new { message = "Sertifikat muddati tugatildi; ruxsat avtomatik o‘chirildi.", studentId });
    }
}
