using LaboratoryBooking.Models;
using LaboratoryBooking.Authorization;
using LaboratoryBooking.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LaboratoryBooking.Controllers;

[ApiController]
[Authorize]
[Route("api/bookings")]
public sealed class BookingsController : ControllerBase
{
    private readonly InMemoryStore _store;
    private readonly AbacPolicyService _policy;
    private readonly SecurityAuditService _audit;

    public BookingsController(
        InMemoryStore store,
        AbacPolicyService policy,
        SecurityAuditService audit)
    {
        _store = store;
        _policy = policy;
        _audit = audit;
    }

    [HttpGet]
    [Authorize(Policy = nameof(Permission.ViewBookings))]
    public IActionResult GetAll()
    {
        var requester = User.GetAuthenticatedUser();

        var items = _store.Read(() =>
        {
            var query = _store.Bookings.Values.AsEnumerable();
            if (requester.Role == UserRole.Student)
            {
                query = query.Where(x => x.StudentId == requester.Id);
            }

            // Talaba ismi xodimlar jadvalida ID o‘rniga ko‘rsatiladi; talaba faqat o‘z yozuvlarini oladi.
            return query.OrderByDescending(x => x.CreatedAt).Select(x => new
            {
                x.Id,
                x.EquipmentId,
                x.StudentId,
                StudentName = _store.Users.TryGetValue(x.StudentId, out var student) ? student.FullName : null,
                x.StartAt,
                x.EndAt,
                x.Status,
                x.CreatedAt,
                x.RejectionReason
            }).ToArray();
        });

        return Ok(items);
    }

    [HttpPost]
    [Authorize(Policy = nameof(Permission.CreateBooking))]
    public IActionResult Create([FromBody] CreateBookingRequest request)
    {
        var requester = User.GetAuthenticatedUser();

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

        if (request.StartAt <= DateTimeOffset.UtcNow)
        {
            return BadRequest(new { message = "Boshlanish vaqti kelajakda bo‘lishi kerak." });
        }

        var created = new Booking
        {
            Id = Guid.NewGuid(),
            EquipmentId = equipmentId,
            StudentId = requester.Id,
            StartAt = request.StartAt,
            EndAt = request.EndAt,
            Status = BookingStatus.Pending,
            CreatedAt = DateTimeOffset.UtcNow
        };

        var result = _store.TryCreateBooking(created);
        return result switch
        {
            BookingCreateResult.Created => Created($"/api/bookings/{created.Id}", created),
            BookingCreateResult.EquipmentNotFound => NotFound(new { message = "Jihoz topilmadi." }),
            BookingCreateResult.TimeConflict => Conflict(new { message = "Tanlangan vaqt oralig‘ida jihoz band." }),
            _ => StatusCode(500, new { message = "Bandlovni saqlashda xatolik yuz berdi." })
        };
    }

    [HttpPatch("{bookingId}/approve")]
    [Authorize(Policy = nameof(Permission.ApproveBooking))]
    public IActionResult Approve(Guid bookingId)
    {
        var requester = User.GetAuthenticatedUser();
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
                response = BadRequest(new { message = "Faqat kutilayotgan bandlovni tasdiqlash mumkin." });
                return;
            }

            var abac = _policy.CanStudentBook(booking.StudentId);
            if (!abac.Allowed)
            {
                _audit.Record(HttpContext, requester.Id, "authorization.booking.approve", "denied", "ABAC");
                response = StatusCode(403, new { policy = "ABAC", message = abac.Reason });
                return;
            }

            booking.Status = BookingStatus.Approved;
            response = Ok(new
            {
                message = "Bandlov kafedra mudiri tomonidan tasdiqlandi.",
                bookingId,
                status = BookingStatus.Approved.ToString()
            });
        });

        return response!;
    }

    [HttpPatch("{bookingId}/check-out")]
    [Authorize(Policy = nameof(Permission.CheckOutEquipment))]
    public IActionResult CheckOut(Guid bookingId)
    {
        var requester = User.GetAuthenticatedUser();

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
    [Authorize(Policy = nameof(Permission.CompleteBooking))]
    public IActionResult Complete(Guid bookingId)
    {
        return UpdateStatus(bookingId, BookingStatus.Completed,
            "Jihoz qaytarildi va bandlov yakunlandi.");
    }

    [HttpPatch("{bookingId}/reject")]
    [Authorize(Policy = nameof(Permission.RejectBooking))]
    public IActionResult Reject(Guid bookingId, [FromBody] RejectBookingRequest request)
    {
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
    [Authorize(Policy = nameof(Permission.CancelBooking))]
    public IActionResult Cancel(Guid bookingId)
    {
        var requester = User.GetAuthenticatedUser();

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
}
