using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MetadataComposer.Configuration;

namespace MetadataComposer.Security;

/// <summary>
/// AES-256-GCM envelopes of the form <c>v1.nonce.tag.ciphertext</c> (unpadded base64url),
/// bound to their org/app/namespace/key through associated data.
/// </summary>
public sealed class SecretCipher(AppSettings settings)
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    public static byte[] Context(string org, string app, string ns, string key) =>
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[] { org, app, ns, key }));

    public string Encrypt(string value, byte[] context)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var plaintext = Encoding.UTF8.GetBytes(value);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSize];
        using var aes = new AesGcm(settings.MasterKey, TagSize);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, context);
        return string.Join('.', "v1", Base64Url.EncodeToString(nonce), Base64Url.EncodeToString(tag),
            Base64Url.EncodeToString(ciphertext));
    }

    public string Decrypt(string envelope, byte[] context)
    {
        var parts = envelope.Split('.');
        if (parts.Length != 4 || parts[0] != "v1") throw new CryptographicException("Unsupported envelope");
        var nonce = Base64Url.DecodeFromChars(parts[1]);
        var tag = Base64Url.DecodeFromChars(parts[2]);
        var ciphertext = Base64Url.DecodeFromChars(parts[3]);
        var plaintext = new byte[ciphertext.Length];
        using var aes = new AesGcm(settings.MasterKey, TagSize);
        aes.Decrypt(nonce, ciphertext, tag, plaintext, context);
        return Encoding.UTF8.GetString(plaintext);
    }
}
