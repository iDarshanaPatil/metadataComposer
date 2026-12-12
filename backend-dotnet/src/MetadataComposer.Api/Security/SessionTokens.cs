using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MetadataComposer.Configuration;

namespace MetadataComposer.Security;

public sealed record SessionData(double Expires, string Csrf, int UserId);

/// <summary>
/// Session cookies are <c>base64url(json).hex(hmac-sha256)</c> carrying an expiry, the user id
/// and the CSRF token that mutations must echo in <c>X-CSRF-Token</c>.
/// </summary>
public sealed class SessionTokens(AppSettings settings, TimeProvider time)
{
    public const string CookieName = "metadata_session";
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);

    public string Create(int userId)
    {
        var payload = JsonSerializer.Serialize(new
        {
            expires = Now() + Lifetime.TotalSeconds,
            uid = userId,
            csrf = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24)),
        });
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(payload)).Replace('+', '-').Replace('/', '_');
        return encoded + "." + Sign(encoded);
    }

    public SessionData? Read(string? cookie)
    {
        var parts = (cookie ?? "").Split('.');
        if (parts.Length != 2 || !FixedTime.Equal(parts[1], Sign(parts[0]))) return null;
        try
        {
            var base64 = parts[0].Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
            using var json = JsonDocument.Parse(Convert.FromBase64String(base64));
            var expires = json.RootElement.GetProperty("expires").GetDouble();
            var csrf = json.RootElement.GetProperty("csrf").GetString();
            var userId = json.RootElement.GetProperty("uid").GetInt32();
            return csrf is null || expires < Now() ? null : new SessionData(expires, csrf, userId);
        }
        catch (Exception e) when (e is FormatException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private string Sign(string payload) => Convert.ToHexStringLower(
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(settings.SessionSecret), Encoding.UTF8.GetBytes(payload)));

    private double Now() => time.GetUtcNow().ToUnixTimeMilliseconds() / 1000.0;
}

internal static class FixedTime
{
    public static bool Equal(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
