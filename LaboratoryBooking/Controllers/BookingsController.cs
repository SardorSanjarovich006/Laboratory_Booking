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
    private readonly RbacPolicyService _rbac;
    private readonly SessionService _sessions;
    private readonly SecurityAuditService _audit;

    public BookingsController(
        InMemoryStore store,
        AbacPolicyService policy,
        RbacPolicyService rbac,
        SessionService sessions,
        SecurityAuditService audit)
    {
        _store = store;
        _policy = policy;
        _rbac = rbac;
        _sessions = sessions;
        _audit = audit;
    }

    [HttpGet]
    public IActionResult GetAll()
    {
        if (!TryGetUser(out var requester, out var error))
        {
            return error!;
        }
        if (!_rbac.IsAllowed(requester.Role, Permission.ViewBookings))
        {
            _audit.Record(HttpContext, requester.Id, "authorization.bookings.view", "denied");
            return StatusCode(403, new { message = "Bu amal uchun ruxsat yo‘q." });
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
        if (!_rbac.IsAllowed(requester.Role, Permission.CreateBooking))
        {
            _audit.Record(HttpContext, requester.Id, "authorization.booking.create", "denied");
            return StatusCode(403, new { message = "Faqat talaba jihoz band qilishi mumkin." });
        }

        var abac = _policy.CanStudentBook(requester.Id);
        if (!abac.Allowed)
        {
            _audit.Record(HttpContext, requester.Id, "authorization.booking.create", "denied", "ABAC");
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

        if (!_rbac.IsAllowed(requester.Role, Permission.ApproveBooking))
        {
            _audit.Record(HttpContext, requester.Id, "authorization.booking.approve", "denied");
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

        if (!_rbac.IsAllowed(requester.Role, Permission.CheckOutEquipment))
        {
            _audit.Record(HttpContext, requester.Id, "authorization.booking.check-out", "denied");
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
            _audit.Record(HttpContext, requester.Id, "authorization.booking.check-out", "denied", "ABAC");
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

        if (!_rbac.IsAllowed(requester.Role, Permission.CompleteBooking))
        {
            _audit.Record(HttpContext, requester.Id, "authorization.booking.complete", "denied");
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

        if (!_rbac.IsAllowed(requester.Role, Permission.RejectBooking))
        {
            _audit.Record(HttpContext, requester.Id, "authorization.booking.reject", "denied");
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
            if (booking.Status != BookingStatus.Pending)
            {
                response = BadRequest(new { message = "Faqat kutilayotgan bandlovni rad etish mumkin." });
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
                _audit.Record(HttpContext, requester.Id, "authorization.booking.cancel", "denied", $"booking={bookingId}");
                response = StatusCode(403, new { message = "Talaba faqat o‘z bandlovini bekor qilishi mumkin." });
                return;
            }

            if (!_rbac.IsAllowed(requester.Role, Permission.CancelBooking))
            {
                _audit.Record(HttpContext, requester.Id, "authorization.booking.cancel", "denied");
                response = StatusCode(403, new { message = "Bu rol bandlovni bekor qila olmaydi." });
                return;
            }

            if (booking.Status is BookingStatus.Completed or BookingStatus.Cancelled or BookingStatus.Rejected)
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

            var validTransition = (booking.Status, status) switch
            {
                (BookingStatus.Pending, BookingStatus.Approved) => true,
                (BookingStatus.Pending, BookingStatus.Rejected) => true,
                (BookingStatus.Approved, BookingStatus.CheckedOut) => true,
                (BookingStatus.CheckedOut, BookingStatus.Completed) => true,
                _ => false
            };
            if (!validTransition)
            {
                response = BadRequest(new
                {
                    message = $"Bandlov holatini {booking.Status} holatdan {status} holatiga o‘tkazib bo‘lmaydi."
                });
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
        _audit.Record(HttpContext, null, "authorization.booking", "denied");
        error = Unauthorized(new { message = "Tizimga kirilgan xavfsiz sessiya talab qilinadi." });
        return false;
    }
}
