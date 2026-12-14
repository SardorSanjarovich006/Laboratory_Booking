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

    public bool TryRotate(string? existingId, string userId, out ServerSession? session)
    {
        var id = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var sessionKey = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var newSession = new ServerSession(sessionKey, id, userId, now, now.Add(_absoluteLifetime), now);
        if (!_database.CreateSession(
            sessionKey,
            SecurityDatabase.HashOpaqueToken(id),
            userId,
            newSession.CreatedAt,
            newSession.ExpiresAt,
            newSession.LastActivityAt))
        {
            session = null;
            return false;
        }

        if (!string.IsNullOrWhiteSpace(existingId))
        {
            Revoke(existingId);
        }

        session = newSession;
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

    public IReadOnlyList<ActiveServerSession> GetActiveSessionsForUser(string userId)
    {
        var now = DateTimeOffset.UtcNow;
        return _database.GetActiveSessionsForUser(userId, now, now.Subtract(_idleLifetime));
    }

    public bool RevokeForUser(string userId, Guid sessionId) =>
        _database.RevokeSessionForUser(userId, sessionId);

    public void RevokeAllForUser(string userId) => _database.RevokeAllSessionsForUser(userId);
}

public sealed record ServerSession(
    Guid SessionKey,
    string Id,
    string UserId,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset LastActivityAt);

public sealed record ActiveServerSession(
    Guid SessionId,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset LastActivityAt);
