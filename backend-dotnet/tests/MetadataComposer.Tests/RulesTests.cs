using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace MetadataComposer.Tests;

/// <summary>Workspace rules: naming, revisions, refs, copying, CSRF and database guards.</summary>
public sealed class RulesTests(ApiFactory factory) : ApiTest(factory)
{
    [DatabaseFact]
    public async Task Batch_is_atomic_including_history()
    {
        await CreateWorkspaceAsync();
        var before = (await Get("/api/v1/history/acme")).GetRawText();
        await AssertStatus(400, Batch([
            new { op = "put", key = "HOST", value = "localhost" },
            new { op = "put", key = "PORT", value = "not-a-number", type = "number" },
        ]));
        Assert.Equal(0, (await Get(Base)).GetProperty("variables").GetArrayLength());
        Assert.Equal(before, (await Get("/api/v1/history/acme")).GetRawText());
    }

    [DatabaseFact]
    public async Task Secret_masking_reveal_and_audit()
    {
        await CreateWorkspaceAsync();
        await AssertStatus(200, Batch([new { op = "put", key = "PASSWORD", value = "hidden-value", secret = true }]));
        Assert.Equal(JsonValueKind.Null, (await Get(Base)).GetProperty("variables")[0].GetProperty("value").ValueKind);
        Assert.DoesNotContain("hidden-value", await Client.GetStringAsync("/api/v1/tree"));
        var config = await Get("/api/v1/config/acme/web-dev");
        Assert.Equal(JsonValueKind.Null, config.GetProperty("config").GetProperty("database").GetProperty("PASSWORD").ValueKind);

        var envelope = Assert.Single(await Query("SELECT value FROM variables WHERE key='PASSWORD'"));
        Assert.StartsWith("v1.", envelope);
        Assert.DoesNotContain("hidden-value", envelope);

        Assert.Equal("hidden-value", await Reveal(Base + "/PASSWORD"));
        Assert.Equal("reveal", (await Get("/api/v1/history/acme"))[0].GetProperty("action").GetString());
        await AssertStatus(200, Batch([new { op = "put", key = "PASSWORD", description = "Rotated quarterly" }]));
        Assert.Equal("hidden-value", await Reveal(Base + "/PASSWORD"));
        Assert.DoesNotContain("hidden-value", (await Get("/api/v1/history/acme")).GetRawText());
    }

    [DatabaseFact]
    public async Task Copy_reencrypts_and_never_overwrites()
    {
        await CreateWorkspaceAsync();
        await Batch([new { op = "put", key = "PASSWORD", value = "hidden-value", secret = true }]);
        var request = new { org = "acme", source_app = "web-dev", target_app = "web-prod", @namespace = "database", key = "PASSWORD" };
        await AssertStatus(200, Client.PostAsJsonAsync("/api/v1/copy", request));
        await AssertStatus(409, Client.PostAsJsonAsync("/api/v1/copy", request));

        var envelopes = await Query("SELECT value FROM variables WHERE key='PASSWORD' ORDER BY id");
        Assert.Equal(2, envelopes.Count);
        Assert.NotEqual(envelopes[0], envelopes[1]);
        Assert.Equal("hidden-value", await Reveal("/api/v1/variables/acme/web-prod/database/PASSWORD"));
    }

    [DatabaseFact]
    public async Task Stale_save_and_duplicate_keys_rejected()
    {
        await CreateWorkspaceAsync();
        await Batch([new { op = "put", key = "PORT", value = "5432", type = "number" }]);
        await AssertStatus(409, Batch([new { op = "put", key = "PORT", value = "5000" }], revision: 0));
        await AssertStatus(400, Batch([new { op = "put", key = "X", value = "one" }, new { op = "put", key = "X", value = "two" }]));
    }

    [DatabaseFact]
    public async Task Ref_rules_and_one_level_expansion()
    {
        await CreateWorkspaceAsync();
        await AssertStatus(400, Batch([new { op = "put", key = "SELF", type = "ref", value = "database" }]));
        await AssertStatus(400, Batch([new { op = "put", key = "MISSING", type = "ref", value = "missing" }]));
        await AssertStatus(200, Batch([new { op = "put", key = "BACK", type = "ref", value = "default" }]));
        await AssertStatus(200, Batch([new { op = "put", key = "DB", type = "ref", value = "database" }],
            revision: 0, path: "/api/v1/variables/acme/web-dev/default"));
        await AssertStatus(400, Client.DeleteAsync("/api/v1/namespaces/acme/web-dev/database"));

        var config = await Get("/api/v1/config/acme/web-dev?expand=1&refs=DB,not_found");
        Assert.Equal("""{"BACK":{"$ref":"default"}}""",
            config.GetProperty("config").GetProperty("default").GetProperty("DB").GetRawText());
        Assert.Equal("""["default.not_found"]""", config.GetProperty("missing").GetRawText());
    }

    [DatabaseFact]
    public async Task History_survives_variable_and_namespace_deletion()
    {
        await CreateWorkspaceAsync();
        await Batch([new { op = "put", key = "HOST", value = "localhost" }]);
        await AssertStatus(200, Batch([new { op = "delete", key = "HOST" }]));
        await AssertStatus(200, Client.DeleteAsync("/api/v1/namespaces/acme/web-dev/database"));
        var history = await Get("/api/v1/history/acme?key=HOST");
        Assert.Equal(["delete", "create"], history.EnumerateArray().Select(h => h.GetProperty("action").GetString()));
    }

    [DatabaseFact]
    public async Task Default_cannot_be_deleted_and_app_cascade_works()
    {
        await CreateWorkspaceAsync();
        await AssertStatus(400, Client.DeleteAsync("/api/v1/namespaces/acme/web-dev/default"));
        await AssertStatus(200, Client.DeleteAsync("/api/v1/orgs/acme/apps/web-dev"));
        await AssertStatus(404, Client.GetAsync("/api/v1/orgs/acme/apps/web-dev"));
        await AssertStatus(400, DeleteWithBody("/api/v1/orgs/acme", new { confirmation = "wrong" }));
        await AssertStatus(200, DeleteWithBody("/api/v1/orgs/acme", new { confirmation = "acme" }));
    }

    [DatabaseFact]
    public async Task Csrf_and_session_required()
    {
        await CreateWorkspaceAsync();
        Client.DefaultRequestHeaders.Remove("X-CSRF-Token");
        await AssertStatus(403, Client.PostAsJsonAsync("/api/v1/orgs", new { name = "blocked" }));
        using var anonymous = Factory.CreateClient();
        await AssertStatus(401, anonymous.GetAsync(Base));
    }

    [DatabaseFact]
    public async Task Database_constraints_cannot_be_bypassed()
    {
        await CreateWorkspaceAsync();
        foreach (var sql in new[]
        {
            "INSERT INTO orgs(name,created_at) VALUES ('Bad Name',now())",
            "DELETE FROM namespaces WHERE name='default'",
            "DELETE FROM history",
        })
        {
            await using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.StartsWith("23", error.SqlState);
        }
    }

    [DatabaseFact]
    public async Task Secret_type_change_validates_current_value()
    {
        await CreateWorkspaceAsync();
        await Batch([new { op = "put", key = "TOKEN", value = "not-numeric", secret = true }]);
        await AssertStatus(400, Batch([new { op = "put", key = "TOKEN", type = "number" }]));
        Assert.Equal("not-numeric", await Reveal(Base + "/TOKEN"));
    }

    [DatabaseFact]
    public async Task Marking_secret_protects_previous_value()
    {
        await CreateWorkspaceAsync();
        await Batch([new { op = "put", key = "TOKEN", value = "sensitive" }]);
        await AssertStatus(200, Batch([new { op = "put", key = "TOKEN", secret = true }]));
        Assert.Equal("secret", (await Get("/api/v1/history/acme"))[0].GetProperty("old_value").GetString());
    }
}
