using System.Security.Cryptography;

namespace CoffeeShop.Catalog.Features.Staff;

/// <summary>PINs: 4–6 digits, PBKDF2-HMAC-SHA256, 600,000 iterations, 16-byte salt (T14). The iteration count is stored per row.</summary>
internal static class PinHasher
{
    public const int DefaultIterations = 600_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    public static bool IsValidFormat(string? pin) => pin is { Length: >= 4 and <= 6 } && pin.All(char.IsAsciiDigit);

    public static (byte[] Hash, byte[] Salt, int Iterations) Hash(string pin, int iterations = DefaultIterations)
    {
        if (!IsValidFormat(pin))
        {
            throw new ArgumentException("A PIN has 4 to 6 digits.", nameof(pin));
        }

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        return (Derive(pin, salt, iterations), salt, iterations);
    }

    public static bool Verify(string pin, byte[] hash, byte[] salt, int iterations) =>
        IsValidFormat(pin) && hash.Length == HashSize && iterations > 0
        && CryptographicOperations.FixedTimeEquals(Derive(pin, salt, iterations), hash);

    private static byte[] Derive(string pin, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(pin, salt, iterations, HashAlgorithmName.SHA256, HashSize);
}
