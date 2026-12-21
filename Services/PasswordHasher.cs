using System.Security.Cryptography;
using System.Text;

namespace BunnyApp.Services;

/// <summary>
/// Учебная реализация хэширования пароля. Для реального продукта нужен
/// медленный алгоритм с солью (PBKDF2 / BCrypt / Argon2) — см. документацию.
/// </summary>
public static class PasswordHasher
{
    private const string Pepper = "bunny-study-demo";

    public static string Hash(string email, string password)
    {
        var bytes = Encoding.UTF8.GetBytes($"{email.Trim().ToLowerInvariant()}|{password}|{Pepper}");
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    public static bool Verify(string email, string password, string hash) =>
        string.Equals(Hash(email, password), hash, StringComparison.OrdinalIgnoreCase);
}
