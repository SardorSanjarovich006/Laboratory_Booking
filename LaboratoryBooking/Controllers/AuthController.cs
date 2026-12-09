using LaboratoryBooking.Models;
using LaboratoryBooking.Services;
using Microsoft.AspNetCore.Mvc;

namespace LaboratoryBooking.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly InMemoryStore _store;

    public AuthController(InMemoryStore store)
    {
        _store = store;
    }

    [HttpPost("register")]
    public IActionResult Register([FromBody] RegisterRequest request)
    {
        if (request.Role != UserRole.Student)
        {
            return StatusCode(403, new { message = "Ro‘yxatdan faqat talaba sifatida o‘tish mumkin." });
        }

        if (string.IsNullOrWhiteSpace(request.Username)
            || string.IsNullOrWhiteSpace(request.Password)
            || string.IsNullOrWhiteSpace(request.FullName))
        {
            return BadRequest(new { message = "Login, parol va ism-familiyani kiriting." });
        }

        if (request.Username.Trim().Length < 3)
        {
            return BadRequest(new { message = "Login kamida 3 ta belgidan iborat bo‘lishi kerak." });
        }

        if (request.Password.Length < 8)
        {
            return BadRequest(new { message = "Parol kamida 8 ta belgidan iborat bo‘lishi kerak." });
        }

        User? created = null;
        var response = _store.WriteAuth(() =>
        {
            var username = request.Username.Trim();
            if (_store.Users.Values.Any(x => x.Username.Equals(username, StringComparison.OrdinalIgnoreCase)))
            {
                return (Conflict: true, Message: "Bu login band.");
            }

            created = new User
            {
                Id = $"student-{Guid.NewGuid():N}",
                Username = username,
                FullName = request.FullName.Trim(),
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password, workFactor: 12),
                Role = UserRole.Student
            };

            _store.Users[created.Id] = created;
            _store.Certificates[created.Id] = new SafetyCertificate
            {
                StudentId = created.Id,
                SafetyInstructionCompleted = false,
                IssuedAt = null,
                ExpiresAt = null,
                IsActive = false
            };

            return (Conflict: false, Message: "Ro‘yxatdan o‘tish muvaffaqiyatli.");
        });

        if (response.Conflict)
        {
            return Conflict(new { message = response.Message });
        }

        return Ok(new
        {
            message = response.Message,
            user = new
            {
                created!.Id,
                created.Username,
                created.FullName,
                Role = created.Role.ToString()
            }
        });
    }

    [HttpPost("login")]
    public IActionResult Login([FromBody] LoginRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new { message = "Login va parolni kiriting." });
        }

        var user = _store.Read(() => _store.Users.Values.FirstOrDefault(x =>
            x.Username.Equals(request.Username.Trim(), StringComparison.OrdinalIgnoreCase)));

        if (user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
        {
            return Unauthorized(new { message = "Login yoki parol noto‘g‘ri." });
        }

        return Ok(new
        {
            message = "Tizimga kirildi.",
            user = new
            {
                user.Id,
                user.Username,
                user.FullName,
                Role = user.Role.ToString()
            }
        });
    }
}
