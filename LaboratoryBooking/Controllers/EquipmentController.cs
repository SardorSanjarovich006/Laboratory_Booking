using LaboratoryBooking.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LaboratoryBooking.Controllers;

[ApiController]
[Authorize(Policy = nameof(Permission.ViewEquipment))]
[Route("api/equipment")]
public sealed class EquipmentController : ControllerBase
{
    private readonly InMemoryStore _store;

    public EquipmentController(InMemoryStore store)
    {
        _store = store;
    }

    [HttpGet]
    public IActionResult GetAll()
    {
        return Ok(_store.Read(() => _store.Equipment.Values.OrderBy(x => x.Id).ToArray()));
    }
}
