using System.Security.Cryptography;
using System.Text;
using MetadataComposer.Configuration;
using MetadataComposer.Security;

namespace MetadataComposer.Tests;

/// <summary>
/// Stored formats that existing data and cookies depend on.
/// </summary>
public sealed class FormatTests
{
    private static readonly AppSettings Settings = new()
    {
        ConnectionString = "",
        MasterKey = Enumerable.Repeat((byte)'t', 32).ToArray(),
        GoogleClientId = "",
        GoogleClientSecret = "",
        OwnerEmail = "",
        SessionSecret = new string('x', 32),
        CookieSecure = false,
        AllowedOrigin = "",
        ReadApiToken = "",
    };

    [Fact]
    public void Decrypts_existing_v1_envelopes()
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
        var token = sessions.Create(42);
        Assert.Equal(42, sessions.Read(token)?.UserId);
        Assert.Null(sessions.Read(token[..^1] + (token[^1] == '0' ? '1' : '0')));
        Assert.Null(new SessionTokens(new AppSettings
        {
            ConnectionString = "", MasterKey = Settings.MasterKey, GoogleClientId = "", GoogleClientSecret = "", OwnerEmail = "",
            SessionSecret = new string('y', 32), CookieSecure = false, AllowedOrigin = "", ReadApiToken = "",
        }, clock).Read(token));
        clock.Advance(SessionTokens.Lifetime + TimeSpan.FromSeconds(1));
        Assert.Null(sessions.Read(token));
    }

    [Theory]
    [InlineData("postgresql://metadata:p%40ss@db:5432/metadata", "Host=db;Port=5432;Database=metadata;Username=metadata;Password=p@ss")]
    [InlineData("postgresql+psycopg://metadata:p%40ss@db:5432/metadata", "Host=db;Port=5432;Database=metadata;Username=metadata;Password=p@ss")]
    [InlineData("postgresql://u@localhost/app_test?sslmode=require", "Host=localhost;Port=5432;Database=app_test;Username=u;SSL Mode=Require")]
    [InlineData("Host=x;Database=y", "Host=x;Database=y")]
    public void Database_urls_from_env_file_are_converted(string url, string expected) =>
        Assert.Equal(expected, DatabaseUrl.ToConnectionString(url));

    [Fact]
    public void Database_url_must_be_postgresql() =>
        Assert.Throws<InvalidOperationException>(() => DatabaseUrl.ToConnectionString("mysql://u@db/app"));

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }
}
