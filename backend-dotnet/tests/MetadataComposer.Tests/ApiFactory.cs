using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MetadataComposer.Configuration;
using MetadataComposer.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MetadataComposer.Tests;

internal static class TestDatabase
{
    public static string? Url => Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    public static string ConnectionString
    {
        get
        {
            var connectionString = DatabaseUrl.ToConnectionString(
                Url ?? throw new InvalidOperationException("TEST_DATABASE_URL is not set"));
            if (new NpgsqlConnectionStringBuilder(connectionString).Database?.EndsWith("_test") != true)
                throw new InvalidOperationException("Refusing to reset a database whose name does not end in _test");
            return connectionString;
        }
    }
}

/// <summary>Skipped unless TEST_DATABASE_URL points at a disposable database whose name ends in _test.</summary>
public sealed class DatabaseFactAttribute : FactAttribute
{
    public DatabaseFactAttribute()
    {
        if (TestDatabase.Url is null)
            Skip = "Set TEST_DATABASE_URL to a disposable PostgreSQL database ending in _test";
    }
}

/// <summary>Stands in for Google's token endpoint. Tests set <see cref="Claims"/> to the ID token they want returned.</summary>
public sealed class FakeGoogle : HttpMessageHandler
{
    public Dictionary<string, object> Claims { get; set; } = [];
    public Dictionary<string, string> LastForm { get; private set; } = [];

    public static Dictionary<string, object> ClaimsFor(string email, string sub, string name = "Test User") => new()
    {
        ["iss"] = "https://accounts.google.com",
        ["aud"] = ApiFactory.GoogleClientId,
        ["exp"] = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds(),
        ["sub"] = sub,
        ["email"] = email,
        ["email_verified"] = true,
        ["name"] = name,
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri?.ToString() != GoogleSignIn.TokenUrl) return new HttpResponseMessage(HttpStatusCode.NotFound);
        LastForm = (await request.Content!.ReadAsStringAsync(cancellationToken)).Split('&')
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p[1]));
        string Encode(object value) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value)));
        var idToken = Encode(new { alg = "RS256" }) + "." + Encode(Claims) + ".signature";
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { id_token = idToken }) };
    }
}

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string OwnerEmail = "owner@example.com";
    public const string GoogleClientId = "test-client.apps.googleusercontent.com";
    public const string ReadToken = "test-read-token-0123456789abcdef";
    public static readonly string MasterKey = Convert.ToBase64String(Enumerable.Repeat((byte)'t', 32).ToArray());

    public FakeGoogle Google { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Override every setting so a developer's .env can never leak into tests.
        builder.UseSetting("DATABASE_URL", TestDatabase.ConnectionString);
        builder.UseSetting("MASTER_KEY", MasterKey);
        builder.UseSetting("SESSION_SECRET", string.Concat(Enumerable.Repeat("test-session-secret-", 3)));
        builder.UseSetting("GOOGLE_CLIENT_ID", GoogleClientId);
        builder.UseSetting("GOOGLE_CLIENT_SECRET", "test-client-secret");
        builder.UseSetting("OWNER_EMAIL", OwnerEmail);
        builder.UseSetting("ALLOWED_ORIGIN", "http://testserver");
        builder.UseSetting("COOKIE_SECURE", "false");
        builder.UseSetting("READ_API_TOKEN", ReadToken);
        builder.ConfigureServices(services =>
            services.AddHttpClient<GoogleSignIn>().ConfigurePrimaryHttpMessageHandler(() => Google));
    }

    public async Task ResetAsync()
    {
        _ = Server; // Starts the app, which applies migrations.
        await using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        await connection.OpenAsync();
        await using var truncate = new NpgsqlCommand(
            "TRUNCATE history, variables, namespaces, apps, orgs, users RESTART IDENTITY CASCADE", connection);
        await truncate.ExecuteNonQueryAsync();
    }

    /// <summary>A client signed in as a user created directly in the database, bypassing Google.</summary>
    public async Task<HttpClient> SignedInClientAsync(string email = OwnerEmail, string name = "Test Owner")
    {
        await using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        await connection.OpenAsync();
        await using var insert = new NpgsqlCommand("""
            INSERT INTO users (google_sub, email, name, created_at) VALUES ('sub-' || @email, @email, @name, now())
            ON CONFLICT (google_sub) DO UPDATE SET name = excluded.name RETURNING id
            """, connection);
        insert.Parameters.AddWithValue("email", email);
        insert.Parameters.AddWithValue("name", name);
        var userId = (int)(await insert.ExecuteScalarAsync())!;

        var client = CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var session = Services.GetRequiredService<SessionTokens>().Create(userId);
        client.DefaultRequestHeaders.Add("Cookie", $"{SessionTokens.CookieName}={session}");
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        client.DefaultRequestHeaders.Add("X-CSRF-Token", me.GetProperty("csrf").GetString());
        return client;
    }
}

[CollectionDefinition("api")]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>;
