using System.Security.Cryptography;

namespace LaboratoryBooking.Services;

public sealed class SessionService
{
    private readonly SecurityDatabase _database;
    private readonly TimeSpan _absoluteLifetime = TimeSpan.FromHours(8);
    private readonly TimeSpan _idleLifetime = TimeSpan.FromMinutes(30);

    public SessionService(SecurityDatabase database)
    {
        _database = database;
    }

    public ServerSession Create(string userId)
    {
        var id = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = DateTimeOffset.UtcNow;
        var session = new ServerSession(id, userId, now, now.Add(_absoluteLifetime), now);
        _database.CreateSession(
            SecurityDatabase.HashOpaqueToken(id),
            userId,
            session.CreatedAt,
            session.ExpiresAt,
            session.LastActivityAt);
        return session;
    }

    public bool TryRotate(string? existingId, string userId, out ServerSession session)
    {
        if (!string.IsNullOrWhiteSpace(existingId))
        {
            Revoke(existingId);
        }

        session = Create(userId);
        return true;
    }

    public bool TryGet(string? id, out ServerSession? session)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            session = null;
            return false;
        }

        session = _database.GetAndTouchSession(
            SecurityDatabase.HashOpaqueToken(id),
            id,
            DateTimeOffset.UtcNow,
            _idleLifetime);
        return session is not null;
    }

    public void Revoke(string id) =>
        _database.RevokeSession(SecurityDatabase.HashOpaqueToken(id));

    public void RevokeAllForUser(string userId) => _database.RevokeAllSessionsForUser(userId);
}

public sealed record ServerSession(
    string Id,
    string UserId,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset LastActivityAt);
