using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace LaboratoryBooking.Services;

public sealed class SessionService
{
    private readonly ConcurrentDictionary<string, ServerSession> _sessions = new();
    private readonly TimeSpan _absoluteLifetime = TimeSpan.FromHours(8);
    private readonly TimeSpan _idleLifetime = TimeSpan.FromMinutes(30);

    public ServerSession Create(string userId)
    {
        var id = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = DateTimeOffset.UtcNow;
        var session = new ServerSession(id, userId, now, now.Add(_absoluteLifetime), now);
        _sessions[id] = session;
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
        if (string.IsNullOrWhiteSpace(id)
            || !_sessions.TryGetValue(id, out var found))
        {
            session = null;
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        if (found.ExpiresAt <= now || found.LastActivityAt.Add(_idleLifetime) <= now)
        {
            _sessions.TryRemove(id, out _);
            session = null;
            return false;
        }

        var touched = found with { LastActivityAt = now };
        _sessions.TryUpdate(id, touched, found);
        session = touched;
        return true;
    }

    public void Revoke(string id) => _sessions.TryRemove(id, out _);

    public void RevokeAllForUser(string userId)
    {
        foreach (var session in _sessions.Values.Where(x => x.UserId == userId))
        {
            _sessions.TryRemove(session.Id, out _);
        }
    }
}

public sealed record ServerSession(
    string Id,
    string UserId,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset LastActivityAt);
