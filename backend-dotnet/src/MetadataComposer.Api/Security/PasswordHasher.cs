using System.Security.Cryptography;
using System.Text;

namespace MetadataComposer.Security;

/// <summary>
/// Hashes are <c>salt-hex:digest-hex</c> using scrypt with N=16384, r=8, p=1 and a 64-byte
/// digest, the format written by <c>scripts/setup.py</c>.
/// </summary>
public static class PasswordHasher
{
    public static string Hash(string password, byte[]? salt = null)
    {
        salt ??= RandomNumberGenerator.GetBytes(16);
        var digest = Scrypt.DeriveKey(Encoding.UTF8.GetBytes(password), salt, 16384, 8, 1, 64);
        return Convert.ToHexStringLower(salt) + ":" + Convert.ToHexStringLower(digest);
    }

    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split(':');
        if (parts.Length != 2) return false;
        byte[] salt;
        try
        {
            salt = Convert.FromHexString(parts[0]);
        }
        catch (FormatException)
        {
            return false;
        }
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(Hash(password, salt)), Encoding.UTF8.GetBytes(stored));
    }
}
