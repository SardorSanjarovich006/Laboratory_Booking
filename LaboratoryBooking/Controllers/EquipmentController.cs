using LaboratoryBooking.Services;
using Microsoft.AspNetCore.Mvc;

namespace LaboratoryBooking.Controllers;

[ApiController]
[Route("api/equipment")]
public sealed class EquipmentController : ControllerBase
{
    private readonly InMemoryStore _store;

    public EquipmentController(InMemoryStore store)
    {
        _store = store;
    }

    [HttpGet]
    public IActionResult GetAll() =>
        Ok(_store.Read(() => _store.Equipment.Values.OrderBy(x => x.Id).ToArray()));
}
