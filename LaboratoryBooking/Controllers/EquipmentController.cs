using LaboratoryBooking.Services;
using Microsoft.AspNetCore.Mvc;

namespace LaboratoryBooking.Controllers;

[ApiController]
[Route("api/equipment")]
public sealed class EquipmentController : ControllerBase
{
    private readonly InMemoryStore _store;
    private readonly RbacPolicyService _rbac;
    private readonly SessionService _sessions;

    public EquipmentController(
        InMemoryStore store,
        RbacPolicyService rbac,
        SessionService sessions)
    {
        _store = store;
        _rbac = rbac;
        _sessions = sessions;
    }

    [HttpGet]
    public IActionResult GetAll()
    {
        if (!Request.Cookies.TryGetValue("LabReserve.Session", out var sessionId)
            || !_sessions.TryGet(sessionId, out var session)
            || session is null
            || !_store.Users.TryGetValue(session.UserId, out var user))
        {
            return Unauthorized(new { message = "Tizimga kirilgan xavfsiz sessiya talab qilinadi." });
        }

        if (!_rbac.IsAllowed(user.Role, Permission.ViewEquipment))
        {
            return StatusCode(403, new { message = "Jihozlarni ko‘rish uchun ruxsat yo‘q." });
        }

        return Ok(_store.Read(() => _store.Equipment.Values.OrderBy(x => x.Id).ToArray()));
    }
}
