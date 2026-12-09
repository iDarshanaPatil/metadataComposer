using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace MetadataComposer.Tests;

/// <summary>Request/response behaviour the frontend and API clients rely on.</summary>
public sealed class HttpContractTests(ApiFactory factory) : ApiTest(factory)
{
    [DatabaseFact]
    public async Task Omitted_fields_keep_values_and_explicit_nulls_are_rejected()
    {
        await CreateWorkspaceAsync();
        await AssertStatus(200, Batch([new { op = "put", key = "PORT", value = "5432", type = "number", description = "db" }]));
        await AssertStatus(200, Batch([new { op = "put", key = "PORT", value = "6543" }]));
        var row = (await Get(Base)).GetProperty("variables")[0];
        Assert.Equal("number", row.GetProperty("type").GetString());
        Assert.Equal("db", row.GetProperty("description").GetString());

        var rejected = await AssertStatus(400, Batch([new { op = "put", key = "PORT", description = (string?)null }]));
        Assert.Equal("Updated fields cannot be null; omit them to keep the current value",
            (await Body(rejected)).GetProperty("error").GetString());
    }

    [DatabaseFact]
    public async Task Validation_errors_name_fields_without_echoing_values()
    {
        var invalid = await AssertStatus(400, Client.PostAsJsonAsync("/api/v1/orgs", new { name = "Bad Name" }));
        Assert.Equal("name: String should match pattern '^[a-z0-9][a-z0-9-]{0,62}$'",
            (await Body(invalid)).GetProperty("error").GetString());

        var extra = await AssertStatus(400, Client.PostAsJsonAsync("/api/v1/orgs", new { name = "acme", secret_value = "s3cr3t" }));
        var message = (await Body(extra)).GetProperty("error").GetString()!;
        Assert.Contains("secret_value", message);
        Assert.DoesNotContain("s3cr3t", message);

        var malformed = await AssertStatus(400, Client.PostAsync("/api/v1/orgs",
            new StringContent("{not json", Encoding.UTF8, "application/json")));
        Assert.True((await Body(malformed)).TryGetProperty("error", out _));
    }

    [DatabaseFact]
    public async Task Authentication_is_checked_before_the_body()
    {
        using var anonymous = Factory.CreateClient();
        var response = await AssertStatus(401, anonymous.PostAsJsonAsync("/api/v1/orgs", new { wrong = true }));
        Assert.Equal("Please sign in", (await Body(response)).GetProperty("error").GetString());
    }

    [DatabaseFact]
    public async Task Read_token_only_grants_config_reads()
    {
        await CreateWorkspaceAsync();
        await Batch([new { op = "put", key = "PASSWORD", value = "hidden-value", secret = true }]);
        using var reader = Factory.CreateClient();
        reader.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ApiFactory.ReadToken);

        var config = await Body(await AssertStatus(200,
            reader.GetAsync("/api/v1/config/acme/web-dev?refs=database.PASSWORD&reveal=true")));
        Assert.Equal("hidden-value", config.GetProperty("config").GetProperty("database").GetProperty("PASSWORD").GetString());
        var reveal = (await Get("/api/v1/history/acme"))[0];
        Assert.Equal(("reveal", "read-api"), (reveal.GetProperty("action").GetString(), reveal.GetProperty("changed_by").GetString()));

        await AssertStatus(401, reader.GetAsync("/api/v1/tree"));
        reader.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "wrong");
        await AssertStatus(401, reader.GetAsync("/api/v1/config/acme/web-dev"));
    }

    [DatabaseFact]
    public async Task Single_variable_put_and_delete()
    {
        await CreateWorkspaceAsync();
        var put = await AssertStatus(200, Client.PutAsJsonAsync(Base + "/HOST", new { revision = 0, value = "localhost" }));
        Assert.Equal("""{"changed":1,"revision":1}""", await put.Content.ReadAsStringAsync());
        await AssertStatus(400, Client.PutAsJsonAsync(Base + "/bad-key", new { revision = 1, value = "x" }));
        await AssertStatus(400, Client.DeleteAsync(Base + "/HOST"));
        await AssertStatus(409, Client.DeleteAsync(Base + "/HOST?revision=0"));
        await AssertStatus(200, Client.DeleteAsync(Base + "/HOST?revision=1"));
    }

    [DatabaseFact]
    public async Task Cross_origin_mutations_and_unknown_routes_get_json_errors()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orgs") { Content = JsonContent.Create(new { name = "acme" }) };
        request.Headers.Add("Origin", "http://evil.example");
        var blocked = await AssertStatus(403, Client.SendAsync(request));
        Assert.Equal("Origin not allowed", (await Body(blocked)).GetProperty("error").GetString());

        var missing = await AssertStatus(404, Client.GetAsync("/api/v1/nope"));
        Assert.Equal("no-store", missing.Headers.CacheControl?.ToString());
        Assert.Equal(JsonValueKind.String, (await Body(missing)).GetProperty("error").ValueKind);
    }

    [DatabaseFact]
    public async Task Response_shapes_match_the_frontend()
    {
        await CreateWorkspaceAsync();
        await Batch([new { op = "put", key = "HOST", value = "localhost", description = "Primary" }]);

        Assert.Equal("""[{"id":1,"name":"acme","app_count":2}]""", (await Get("/api/v1/orgs")).GetRawText());
        Assert.Equal("""[{"id":1,"name":"web-dev","namespace_count":2},{"id":2,"name":"web-prod","namespace_count":2}]""",
            (await Get("/api/v1/orgs/acme/apps")).GetRawText());
        Assert.Equal("""[{"id":1,"name":"default","revision":0,"count":0},{"id":2,"name":"database","revision":1,"count":1}]""",
            (await Get("/api/v1/namespaces/acme/web-dev")).GetRawText());

        var row = (await Get(Base)).GetProperty("variables")[0];
        Assert.Equal(["id", "key", "type", "value", "secret", "description", "updated_by", "updated_at"],
            row.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Test Owner", row.GetProperty("updated_by").GetString());

        var entry = (await Get("/api/v1/history/acme?app_name=web-dev&namespace=database"))[0];
        Assert.Equal(["id", "app", "namespace", "key", "action", "old_value", "secret", "changed_at", "changed_by"],
            entry.EnumerateObject().Select(p => p.Name));

        var tree = await Get("/api/v1/tree");
        var ns = tree.GetProperty("children")[0].GetProperty("children")[0].GetProperty("children")[1];
        Assert.Equal(1, ns.GetProperty("count").GetInt32());
        Assert.Equal("HOST = localhost", ns.GetProperty("children")[0].GetProperty("name").GetString());
        Assert.False(tree.TryGetProperty("count", out _));

        Assert.Equal("""["web-prod"]""", (await Get("/api/v1/copy-targets/acme/web-dev/database?key=HOST")).GetRawText());
        Assert.Equal("[]", (await Get("/api/v1/copy-targets/acme/web-dev/database")).GetRawText());
    }
}
