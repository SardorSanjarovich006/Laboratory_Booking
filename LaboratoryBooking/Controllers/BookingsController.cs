using LaboratoryBooking.Models;
using LaboratoryBooking.Services;
using Microsoft.AspNetCore.Mvc;

namespace LaboratoryBooking.Controllers;

[ApiController]
[Route("api/bookings")]
public sealed class BookingsController : ControllerBase
{
    private readonly InMemoryStore _store;
    private readonly AbacPolicyService _policy;

    public BookingsController(InMemoryStore store, AbacPolicyService policy)
    {
        _store = store;
        _policy = policy;
    }

    [HttpGet]
    public IActionResult GetAll()
    {
        if (!TryGetUser(out var requester, out var error))
        {
            return error!;
        }

        var items = _store.Read(() =>
        {
            var query = _store.Bookings.Values.AsEnumerable();
            if (requester.Role == UserRole.Student)
            {
                query = query.Where(x => x.StudentId == requester.Id);
            }

            return query.OrderByDescending(x => x.CreatedAt).ToArray();
        });

        return Ok(items);
    }

    [HttpPost]
    public IActionResult Create([FromBody] CreateBookingRequest request)
    {
        if (!TryGetUser(out var requester, out var error))
        {
            return error!;
        }

        var abac = _policy.CanStudentBook(requester.Id);
        if (!abac.Allowed)
        {
            return StatusCode(403, new { policy = "ABAC", message = abac.Reason });
        }

        if (request.EndAt <= request.StartAt)
        {
            return BadRequest(new { message = "Tugash vaqti boshlanish vaqtidan keyin bo‘lishi kerak." });
        }

        var equipmentId = 1;
        if (!Request.Query.TryGetValue("equipmentId", out var rawEquipmentId)
            || !int.TryParse(rawEquipmentId.FirstOrDefault(), out equipmentId))
        {
            return BadRequest(new { message = "equipmentId so‘rov parametrini kiriting." });
        }

        Booking? created = null;
        var result = _store.Read(() =>
        {
            if (!_store.Equipment.TryGetValue(equipmentId, out var equipment))
            {
                return (Status: 404, Message: "Jihoz topilmadi.");
            }

            var conflict = _store.Bookings.Values.Any(x =>
                x.EquipmentId == equipmentId
                && x.Status is not (BookingStatus.Cancelled or BookingStatus.Rejected or BookingStatus.Completed)
                && request.StartAt < x.EndAt
                && request.EndAt > x.StartAt);

            if (conflict)
            {
                return (Status: 409, Message: "Tanlangan vaqt oralig‘ida jihoz band.");
            }

            if (request.StartAt <= DateTimeOffset.UtcNow)
            {
                return (Status: 400, Message: "Boshlanish vaqti kelajakda bo‘lishi kerak.");
            }

            created = new Booking
            {
                Id = Guid.NewGuid(),
                EquipmentId = equipmentId,
                StudentId = requester.Id,
                StartAt = request.StartAt,
                EndAt = request.EndAt,
                Status = BookingStatus.Pending,
                CreatedAt = DateTimeOffset.UtcNow
            };

            _store.Bookings[created.Id] = created;
            return (Status: 201, Message: "Bandlov yaratildi.");
        });

        if (result.Status != 201)
        {
            return StatusCode(result.Status, new { message = result.Message });
        }

        return Created($"/api/bookings/{created!.Id}", created);
    }

    [HttpPatch("{bookingId}/approve")]
    public IActionResult Approve(Guid bookingId)
    {
        if (!TryGetUser(out var requester, out var error))
        {
            return error!;
        }

        if (requester.Role != UserRole.DepartmentHead)
        {
            return StatusCode(403, new { message = "Faqat kafedra mudiri tasdiqlaydi." });
        }

        return UpdateStatus(bookingId, BookingStatus.Approved,
            "Bandlov kafedra mudiri tomonidan tasdiqlandi.");
    }

    [HttpPatch("{bookingId}/check-out")]
    public IActionResult CheckOut(Guid bookingId)
    {
        if (!TryGetUser(out var requester, out var error))
        {
            return error!;
        }

        if (requester.Role != UserRole.LabAssistant)
        {
            return StatusCode(403, new { message = "Faqat laborant jihoz chiqarishi mumkin." });
        }

        var bookingFound = _store.Read(() => _store.Bookings.TryGetValue(bookingId, out var booking)
            ? booking
            : null);
        if (bookingFound is null)
        {
            return NotFound(new { message = "Bandlov topilmadi." });
        }

        if (bookingFound.Status != BookingStatus.Approved)
        {
            return BadRequest(new { message = "Faqat tasdiqlangan bandlovni jihozga berish mumkin." });
        }

        var abac = _policy.CanStudentBook(bookingFound.StudentId);

        if (!abac.Allowed)
        {
            return StatusCode(403, new { policy = "ABAC", message = abac.Reason });
        }

        return UpdateStatus(bookingId, BookingStatus.CheckedOut,
            "Jihoz laborant tomonidan berildi.");
    }

    [HttpPatch("{bookingId}/complete")]
    public IActionResult Complete(Guid bookingId)
    {
        if (!TryGetUser(out var requester, out var error))
        {
            return error!;
        }

        if (requester.Role != UserRole.LabAssistant)
        {
            return StatusCode(403, new { message = "Faqat laborant jihozni qaytarishni tasdiqlaydi." });
        }

        return UpdateStatus(bookingId, BookingStatus.Completed,
            "Jihoz qaytarildi va bandlov yakunlandi.");
    }

    [HttpPatch("{bookingId}/reject")]
    public IActionResult Reject(Guid bookingId, [FromBody] RejectBookingRequest request)
    {
        if (!TryGetUser(out var requester, out var error))
        {
            return error!;
        }

        if (requester.Role != UserRole.DepartmentHead)
        {
            return StatusCode(403, new { message = "Faqat kafedra mudiri rad etadi." });
        }

        IActionResult? response = null;
        _store.Write(() =>
        {
            if (!_store.Bookings.TryGetValue(bookingId, out var booking))
            {
                response = NotFound(new { message = "Bandlov topilmadi." });
                return;
            }

            booking.Status = BookingStatus.Rejected;
            booking.RejectionReason = request.Reason;
            response = Ok(new { message = "Bandlov rad etildi.", bookingId });
        });

        return response!;
    }

    [HttpPatch("{bookingId}/cancel")]
    public IActionResult Cancel(Guid bookingId)
    {
        if (!TryGetUser(out var requester, out var error))
        {
            return error!;
        }

        IActionResult? response = null;
        _store.Write(() =>
        {
            if (!_store.Bookings.TryGetValue(bookingId, out var booking))
            {
                response = NotFound(new { message = "Bandlov topilmadi." });
                return;
            }

            if (requester.Role == UserRole.Student && booking.StudentId != requester.Id)
            {
                response = StatusCode(403, new { message = "Talaba faqat o‘z bandlovini bekor qilishi mumkin." });
                return;
            }

            if (booking.Status is BookingStatus.Completed or BookingStatus.Cancelled)
            {
                response = BadResult(400, "Bu bandlovni bekor qilib bo‘lmaydi.");
                return;
            }

            booking.Status = BookingStatus.Cancelled;
            booking.RejectionReason = "Foydalanuvchi tomonidan bekor qilindi.";
            response = Ok(new { message = "Bandlov bekor qilindi.", bookingId });
        });

        return response!;
    }

    private IActionResult UpdateStatus(Guid bookingId, BookingStatus status, string message)
    {
        IActionResult? response = null;
        _store.Write(() =>
        {
            if (!_store.Bookings.TryGetValue(bookingId, out var booking))
            {
                response = NotFound(new { message = "Bandlov topilmadi." });
                return;
            }

            booking.Status = status;
            response = Ok(new { message, bookingId, status = status.ToString() });
        });
        return response!;
    }

    private IActionResult BadResult(int status, string message) =>
        StatusCode(status, new { message });

    private bool TryGetUser(out User user, out IActionResult? error)
    {
        var userId = Request.Headers["X-User-Id"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(userId) && _store.Users.TryGetValue(userId, out var found))
        {
            user = found;
            error = null;
            return true;
        }

        user = null!;
        error = Unauthorized(new { message = "X-User-Id sarlavhasida demo foydalanuvchi berilishi kerak." });
        return false;
    }
}
