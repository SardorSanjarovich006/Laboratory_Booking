using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace LaboratoryBooking.Services;

public sealed class SecurityProtectionService
{
    private readonly ConcurrentDictionary<string, LoginFailureState> _failures = new();
    private readonly ConcurrentDictionary<string, PasswordResetState> _resetTokens = new();

    public bool IsLocked(string key)
    {
        if (!_failures.TryGetValue(key, out var state))
        {
            return false;
        }

        if (state.LockedUntil > DateTimeOffset.UtcNow)
        {
            return true;
        }

        _failures.TryRemove(key, out _);
        return false;
    }

    public TimeSpan RemainingLock(string key)
    {
        if (_failures.TryGetValue(key, out var state)
            && state.LockedUntil > DateTimeOffset.UtcNow)
        {
            return state.LockedUntil - DateTimeOffset.UtcNow;
        }
        return TimeSpan.Zero;
    }

    public void RegisterFailure(string key)
    {
        var now = DateTimeOffset.UtcNow;
        _failures.AddOrUpdate(
            key,
            _ => new LoginFailureState(1, now, now),
            (_, state) =>
            {
                if (state.LockedUntil > now)
                {
                    return state;
                }

                var count = state.Count + 1;
                var lockedUntil = count >= 5
                    ? now.AddMinutes(15)
                    : now;
                return new LoginFailureState(count, lockedUntil, now);
            });
    }

    public void ResetFailures(string key) => _failures.TryRemove(key, out _);

    public PasswordResetState CreateResetToken(string userId)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var reset = new PasswordResetState(userId, token, DateTimeOffset.UtcNow.AddMinutes(20));
        _resetTokens[token] = reset;
        return reset;
    }

    public bool TryConsumeResetToken(string token, out PasswordResetState? reset)
    {
        if (_resetTokens.TryRemove(token, out var state)
            && state.ExpiresAt > DateTimeOffset.UtcNow)
        {
            reset = state;
            return true;
        }

        reset = null;
        return false;
    }
}

public sealed record LoginFailureState(
    int Count,
    DateTimeOffset LockedUntil,
    DateTimeOffset LastFailureAt);

public sealed record PasswordResetState(
    string UserId,
    string Token,
    DateTimeOffset ExpiresAt);
