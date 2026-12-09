using System.Net.Http.Json;
using System.Text.Json;
using MetadataComposer.Configuration;
using MetadataComposer.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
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

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string Password = "a-long-test-password";
    public const string ReadToken = "test-read-token-0123456789abcdef";
    public static readonly string MasterKey = Convert.ToBase64String(Enumerable.Repeat((byte)'t', 32).ToArray());
    private static readonly Lazy<string> PasswordHash = new(() => PasswordHasher.Hash(Password));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Override every setting so a developer's .env can never leak into tests.
        builder.UseSetting("DATABASE_URL", TestDatabase.ConnectionString);
        builder.UseSetting("MASTER_KEY", MasterKey);
        builder.UseSetting("SESSION_SECRET", string.Concat(Enumerable.Repeat("test-session-secret-", 3)));
        builder.UseSetting("OWNER_NAME", "Test Owner");
        builder.UseSetting("OWNER_PASSWORD_HASH", PasswordHash.Value);
        builder.UseSetting("ALLOWED_ORIGIN", "http://testserver");
        builder.UseSetting("COOKIE_SECURE", "false");
        builder.UseSetting("READ_API_TOKEN", ReadToken);
    }

    public async Task ResetAsync()
    {
        _ = Server; // Starts the app, which applies migrations.
        await using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        await connection.OpenAsync();
        await using var truncate = new NpgsqlCommand(
            "TRUNCATE history, variables, namespaces, apps, orgs RESTART IDENTITY CASCADE", connection);
        await truncate.ExecuteNonQueryAsync();
    }

    public async Task<HttpClient> SignedInClientAsync()
    {
        var client = CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { password = Password });
        Assert.Equal(200, (int)login.StatusCode);
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        client.DefaultRequestHeaders.Add("X-CSRF-Token", me.GetProperty("csrf").GetString());
        return client;
    }
}

[CollectionDefinition("api")]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>;
