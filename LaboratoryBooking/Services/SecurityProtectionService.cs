namespace LaboratoryBooking.Services;

public sealed class SecurityProtectionService
{
    private static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);
    private const int FailureLimit = 5;

    private readonly Dictionary<string, LoginFailureState> _failures = new();
    private readonly object _sync = new();

    public bool IsLocked(string key)
    {
        lock (_sync)
        {
            if (!_failures.TryGetValue(key, out var state))
            {
                return false;
            }

            var now = DateTimeOffset.UtcNow;
            if (state.LockedUntil > now)
            {
                return true;
            }

            if (state.Count >= FailureLimit)
            {
                _failures.Remove(key);
            }

            return false;
        }
    }

    public TimeSpan RemainingLock(string key)
    {
        lock (_sync)
        {
            if (_failures.TryGetValue(key, out var state)
                && state.LockedUntil > DateTimeOffset.UtcNow)
            {
                return state.LockedUntil - DateTimeOffset.UtcNow;
            }

            return TimeSpan.Zero;
        }
    }

    public void RegisterFailure(string key)
    {
        var now = DateTimeOffset.UtcNow;
        lock (_sync)
        {
            if (_failures.TryGetValue(key, out var state)
                && state.LockedUntil > now)
            {
                return;
            }

            var resetWindow = state is null
                || state.Count >= FailureLimit
                || now - state.WindowStartedAt >= FailureWindow;
            var windowStartedAt = resetWindow ? now : state!.WindowStartedAt;
            var count = resetWindow ? 1 : state!.Count + 1;
            var lockedUntil = count >= FailureLimit ? now.Add(LockDuration) : DateTimeOffset.MinValue;
            _failures[key] = new LoginFailureState(count, windowStartedAt, lockedUntil);
        }
    }

    public void ResetFailures(string key)
    {
        lock (_sync)
        {
            _failures.Remove(key);
        }
    }
}

public sealed record LoginFailureState(
    int Count,
    DateTimeOffset WindowStartedAt,
    DateTimeOffset LockedUntil);
