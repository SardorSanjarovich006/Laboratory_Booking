namespace LaboratoryBooking.Services;

public sealed class PasswordPolicyService
{
    private readonly HashSet<string> _commonPasswords;

    public PasswordPolicyService(IWebHostEnvironment environment)
    {
        var path = Path.Combine(environment.ContentRootPath, "Resources", "common-passwords.txt");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("The common-password list is required.", path);
        }

        _commonPasswords = File.ReadLines(path)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (_commonPasswords.Count == 0)
        {
            throw new InvalidDataException($"The common-password list is empty: {path}");
        }
    }

    public (bool Valid, string? Error) Validate(string password, string? login = null, string? email = null)
    {
        if (password.Length < 10)
        {
            return (false, "Parol kamida 10 ta belgidan iborat bo‘lishi kerak.");
        }

        if (_commonPasswords.Contains(password))
        {
            return (false, "Bu parol keng tarqalgan va foydalanish mumkin emas.");
        }

        if (ContainsIdentifier(password, login)
            || ContainsIdentifier(password, email)
            || ContainsIdentifier(password, GetEmailLocalPart(email)))
        {
            return (false, "Parol login yoki email manzilining bir qismini o‘z ichiga olmasligi kerak.");
        }

        return (true, null);
    }

    private static bool ContainsIdentifier(string password, string? identifier)
    {
        var value = identifier?.Trim();
        return value is { Length: >= 3 }
            && password.Contains(value, StringComparison.OrdinalIgnoreCase);
    }

    private static string? GetEmailLocalPart(string? email)
    {
        var address = email?.Trim();
        if (address is null)
        {
            return null;
        }

        var separator = address.IndexOf('@');
        return separator > 0 ? address[..separator] : null;
    }
}
