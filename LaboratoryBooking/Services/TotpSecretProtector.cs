using System.Security.Cryptography;
using System.Text;

namespace LaboratoryBooking.Services;

public sealed class TotpSecretProtector
{
    private const string Prefix = "enc:v1:";
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private readonly byte[] _key;

    public TotpSecretProtector(IConfiguration configuration)
    {
        var configuredKey = configuration["App:DataProtectionKey"];
        if (string.IsNullOrWhiteSpace(configuredKey))
        {
            throw new InvalidOperationException(
                "App__DataProtectionKey must be set to a Base64-encoded 32-byte key.");
        }

        try
        {
            _key = Convert.FromBase64String(configuredKey);
        }
        catch (FormatException exception)
        {
            throw new InvalidOperationException(
                "App__DataProtectionKey must be a Base64-encoded 32-byte key.",
                exception);
        }

        if (_key.Length != 32)
        {
            throw new InvalidOperationException(
                "App__DataProtectionKey must be a Base64-encoded 32-byte key.");
        }
    }

    public bool IsProtected(string value) =>
        value.StartsWith(Prefix, StringComparison.Ordinal);

    public string Protect(string secret, string userId)
    {
        var plaintext = Encoding.UTF8.GetBytes(secret);
        var nonce = RandomNumberGenerator.GetBytes(NonceLength);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagLength];

        try
        {
            using var aes = new AesGcm(_key, TagLength);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, Encoding.UTF8.GetBytes(userId));

            var payload = new byte[NonceLength + TagLength + ciphertext.Length];
            nonce.CopyTo(payload, 0);
            tag.CopyTo(payload, NonceLength);
            ciphertext.CopyTo(payload, NonceLength + TagLength);
            return Prefix + Convert.ToBase64String(payload);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public string Unprotect(string protectedSecret, string userId)
    {
        if (!IsProtected(protectedSecret))
        {
            throw new CryptographicException("The stored TOTP secret is not encrypted.");
        }

        byte[] payload;
        try
        {
            payload = Convert.FromBase64String(protectedSecret[Prefix.Length..]);
        }
        catch (FormatException exception)
        {
            throw new CryptographicException("The stored TOTP secret is invalid.", exception);
        }

        if (payload.Length < NonceLength + TagLength)
        {
            throw new CryptographicException("The stored TOTP secret is invalid.");
        }

        var plaintext = new byte[payload.Length - NonceLength - TagLength];
        try
        {
            using var aes = new AesGcm(_key, TagLength);
            aes.Decrypt(
                payload.AsSpan(0, NonceLength),
                payload.AsSpan(NonceLength + TagLength),
                payload.AsSpan(NonceLength, TagLength),
                plaintext,
                Encoding.UTF8.GetBytes(userId));
            return Encoding.UTF8.GetString(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }
}
