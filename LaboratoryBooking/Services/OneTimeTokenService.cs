using System.Security.Cryptography;
using System.Text;

namespace LaboratoryBooking.Services;

public sealed class OneTimeTokenService
{
    private readonly SecurityDatabase _database;

    public OneTimeTokenService(SecurityDatabase database)
    {
        _database = database;
    }

    public string CreatePasswordResetToken(string userId)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _database.SaveResetToken(SecurityDatabase.HashOpaqueToken(token), userId, DateTimeOffset.UtcNow.AddMinutes(15));
        return token;
    }

    public string CreateEmailVerificationToken(string userId)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _database.SaveEmailVerificationToken(SecurityDatabase.HashOpaqueToken(token), userId, DateTimeOffset.UtcNow.AddMinutes(30));
        return token;
    }

    public string? ConsumePasswordResetToken(string token) =>
        _database.ConsumeResetToken(SecurityDatabase.HashOpaqueToken(token), DateTimeOffset.UtcNow);

    public string? GetPasswordResetTokenUserId(string token) =>
        _database.GetResetTokenUserId(SecurityDatabase.HashOpaqueToken(token), DateTimeOffset.UtcNow);

    public string? ConsumeEmailVerificationToken(string token) =>
        _database.ConsumeEmailVerificationToken(SecurityDatabase.HashOpaqueToken(token), DateTimeOffset.UtcNow);
}
