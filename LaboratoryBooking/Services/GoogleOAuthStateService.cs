using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace LaboratoryBooking.Services;

public sealed class GoogleOAuthStateService
{
    private readonly ConcurrentDictionary<string, PendingOAuthRequest> _pending = new();

    public PendingOAuthRequest Create()
    {
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var codeVerifier = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var challengeBytes = SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(codeVerifier));
        var codeChallenge = Convert.ToBase64String(challengeBytes)
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

        var request = new PendingOAuthRequest(state, nonce, codeVerifier, codeChallenge, DateTimeOffset.UtcNow.AddMinutes(10));
        _pending[state] = request;
        return request;
    }

    public bool TryConsume(string state, out PendingOAuthRequest? request)
    {
        if (_pending.TryRemove(state, out var pending)
            && pending.ExpiresAt > DateTimeOffset.UtcNow)
        {
            request = pending;
            return true;
        }

        request = null;
        return false;
    }
}

public sealed record PendingOAuthRequest(
    string State,
    string Nonce,
    string CodeVerifier,
    string CodeChallenge,
    DateTimeOffset ExpiresAt);
