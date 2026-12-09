using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace MetadataComposer.Tests;

[Collection("api")]
public abstract class ApiTest(ApiFactory factory) : IAsyncLifetime
{
    protected const string Base = "/api/v1/variables/acme/web-dev/database";

    protected ApiFactory Factory => factory;
    protected HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        if (TestDatabase.Url is null) return;
        await factory.ResetAsync();
        Client = await factory.SignedInClientAsync();
    }

    public Task DisposeAsync()
    {
        Client?.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>Org <c>acme</c> with apps <c>web-dev</c> and <c>web-prod</c>, each with a <c>database</c> namespace.</summary>
    protected async Task CreateWorkspaceAsync()
    {
        await AssertStatus(201, Client.PostAsJsonAsync("/api/v1/orgs", new { name = "acme" }));
        foreach (var app in new[] { "web-dev", "web-prod" })
        {
            await AssertStatus(201, Client.PostAsJsonAsync("/api/v1/orgs/acme/apps", new { name = app }));
            await AssertStatus(201, Client.PostAsJsonAsync($"/api/v1/namespaces/acme/{app}", new { name = "database" }));
        }
    }

    protected async Task<HttpResponseMessage> Batch(object[] changes, int? revision = null, string path = Base)
    {
        revision ??= (await Get(path)).GetProperty("revision").GetInt32();
        return await Client.PostAsJsonAsync(path + "/batch", new { revision, changes });
    }

    protected async Task<JsonElement> Get(string url) => await Client.GetFromJsonAsync<JsonElement>(url);

    protected async Task<JsonElement> Body(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    protected async Task<string> Reveal(string path) =>
        (await Body(await Client.PostAsync(path + "/reveal", null))).GetProperty("value").GetString()!;

    protected Task<HttpResponseMessage> DeleteWithBody(string url, object body) =>
        Client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, url) { Content = JsonContent.Create(body) });

    protected static async Task<HttpResponseMessage> AssertStatus(int expected, Task<HttpResponseMessage> request)
    {
        var response = await request;
        Assert.True(expected == (int)response.StatusCode,
            $"Expected {expected}, got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return response;
    }

    protected static async Task<List<string>> Query(string sql)
    {
        await using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync()) values.Add(reader.GetString(0));
        return values;
    }
}
