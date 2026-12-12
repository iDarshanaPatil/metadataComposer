using System.Security.Cryptography;
using System.Text;
using MetadataComposer.Configuration;
using MetadataComposer.Security;

namespace MetadataComposer.Tests;

/// <summary>
/// Data written by the Python backend must stay readable. Expected values were produced
/// with Python's hashlib.scrypt and cryptography's AESGCM.
/// </summary>
public sealed class CompatibilityTests
{
    private static readonly AppSettings Settings = new()
    {
        ConnectionString = "",
        MasterKey = Enumerable.Repeat((byte)'t', 32).ToArray(),
        OwnerName = "Test Owner",
        OwnerPasswordHash = "",
        SessionSecret = new string('x', 32),
        CookieSecure = false,
        AllowedOrigin = "",
        ReadApiToken = "",
    };

    [Theory]
    [InlineData("", "", 16, 1, 1,
        "77d6576238657b203b19ca42c18a0497f16b4844e3074ae8dfdffa3fede21442fcd0069ded0948f8326a753a0fc81f17e8d3e0fb2e0d3628cf35e20c38d18906")]
    [InlineData("password", "NaCl", 1024, 8, 16,
        "fdbabe1c9d3472007856e7190d01e9fe7c6ad7cbc8237830e77376634b3731622eaf30d92e22a3886ff109279d9830dac727afb94a83ee6d8360cbdfa2cc0640")]
    public void Scrypt_matches_rfc_7914(string password, string salt, int n, int r, int p, string expected)
    {
        var key = Scrypt.DeriveKey(Encoding.UTF8.GetBytes(password), Encoding.UTF8.GetBytes(salt), n, r, p, 64);
        Assert.Equal(expected, Convert.ToHexStringLower(key));
    }

    [Fact]
    public void Verifies_password_hashes_written_by_setup_script()
    {
        const string python = "000102030405060708090a0b0c0d0e0f:810556edcc4d580e434443d8e0bae79908e1b0cdb0ae2107bcb44ad65d2f9f3aece026862fea417ee874c92376b8e6daa96a3e6e4706d365118e47f2866f9177";
        Assert.True(PasswordHasher.Verify("a-long-test-password", python));
        Assert.False(PasswordHasher.Verify("wrong-password", python));
        Assert.False(PasswordHasher.Verify("a-long-test-password", "not-a-hash"));
        Assert.Equal(python, PasswordHasher.Hash("a-long-test-password", Enumerable.Range(0, 16).Select(i => (byte)i).ToArray()));
    }

    [Fact]
    public void Decrypts_envelopes_written_by_python()
    {
        var cipher = new SecretCipher(Settings);
        var context = SecretCipher.Context("acme", "web-dev", "database", "PASSWORD");
        Assert.Equal("""["acme","web-dev","database","PASSWORD"]""", Encoding.UTF8.GetString(context));
        Assert.Equal("hidden-value ✓", cipher.Decrypt("v1.bCV-_cK8wddX5z9F.58iEiF8-wNJifgseHbiq5A.kPDx40cEFsC1NqmqyurxSg", context));
    }

    [Fact]
    public void Encryption_is_bound_to_context_and_detects_tampering()
    {
        var cipher = new SecretCipher(Settings);
        var context = SecretCipher.Context("acme", "web", "database", "PASSWORD");
        var value = cipher.Encrypt("secret", context);
        Assert.Equal("secret", cipher.Decrypt(value, context));
        Assert.ThrowsAny<CryptographicException>(() =>
            cipher.Decrypt(value, SecretCipher.Context("acme", "billing", "database", "PASSWORD")));

        var parts = value.Split('.');
        parts[2] = (parts[2][0] != 'A' ? "A" : "B") + parts[2][1..];
        Assert.ThrowsAny<CryptographicException>(() => cipher.Decrypt(string.Join('.', parts), context));
    }

    [Fact]
    public void Sessions_reject_tampering_and_expiry()
    {
        var clock = new ManualClock();
        var sessions = new SessionTokens(Settings, clock);
        var token = sessions.Create();
        Assert.NotNull(sessions.Read(token));
        Assert.Null(sessions.Read(token[..^1] + (token[^1] == '0' ? '1' : '0')));
        Assert.Null(new SessionTokens(new AppSettings
        {
            ConnectionString = "", MasterKey = Settings.MasterKey, OwnerName = "", OwnerPasswordHash = "",
            SessionSecret = new string('y', 32), CookieSecure = false, AllowedOrigin = "", ReadApiToken = "",
        }, clock).Read(token));
        clock.Advance(SessionTokens.Lifetime + TimeSpan.FromSeconds(1));
        Assert.Null(sessions.Read(token));
    }

    [Theory]
    [InlineData("postgresql+psycopg://metadata:p%40ss@db:5432/metadata", "Host=db;Port=5432;Database=metadata;Username=metadata;Password=p@ss")]
    [InlineData("postgresql://u@localhost/app_test?sslmode=require", "Host=localhost;Port=5432;Database=app_test;Username=u;SSL Mode=Require")]
    [InlineData("Host=x;Database=y", "Host=x;Database=y")]
    public void Database_urls_from_env_file_are_converted(string url, string expected) =>
        Assert.Equal(expected, DatabaseUrl.ToConnectionString(url));

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }
}
