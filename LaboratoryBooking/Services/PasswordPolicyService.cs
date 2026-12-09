namespace LaboratoryBooking.Services;

public sealed class PasswordPolicyService
{
    private static readonly HashSet<string> CommonPasswords = new(StringComparer.OrdinalIgnoreCase)
    {
        "1234567890", "password1", "password123", "qwerty12345", "qwertyuiop",
        "admin12345", "iloveyou123", "welcome123", "letmein123", "abc1234567",
        "P@ssw0rd123", "Password@123", "Student12345", "Laboratory123"
    };

    public (bool Valid, string? Error) Validate(string password)
    {
        if (password.Length < 10)
        {
            return (false, "Parol kamida 10 ta belgidan iborat bo‘lishi kerak.");
        }

        if (CommonPasswords.Contains(password))
        {
            return (false, "Bu parol keng tarqalgan va foydalanish mumkin emas.");
        }

        return (true, null);
    }
}
