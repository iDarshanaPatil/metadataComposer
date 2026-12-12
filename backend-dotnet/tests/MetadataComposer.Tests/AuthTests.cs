using System.Buffers.Text;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;

namespace MetadataComposer.Tests;

/// <summary>Google sign-in and per-user workspaces.</summary>
public sealed class AuthTests(ApiFactory factory) : ApiTest(factory)
{
    private HttpClient Browser() => Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>Starts sign-in and returns the query Google would have received.</summary>
    private static async Task<Dictionary<string, string>> StartAsync(HttpClient browser)
    {
        var start = await AssertStatus(302, browser.GetAsync("/api/auth/google"));
        var location = start.Headers.Location!;
        Assert.StartsWith("https://accounts.google.com/", location.ToString());
        return QueryHelpers.ParseQuery(location.Query).ToDictionary(p => p.Key, p => p.Value.ToString());
    }

    private static async Task<string> CallbackAsync(HttpClient browser, string query)
    {
        var callback = await AssertStatus(302, browser.GetAsync("/api/auth/google/callback?" + query));
        return callback.Headers.Location!.ToString();
    }

    private async Task<HttpClient> SignInWithGoogleAsync(string email, string sub)
    {
        Factory.Google.Claims = FakeGoogle.ClaimsFor(email, sub);
        var browser = Browser();
        var google = await StartAsync(browser);
        Assert.Equal("/", await CallbackAsync(browser, $"code=abc&state={google["state"]}"));
        return browser;
    }

    [DatabaseFact]
    public async Task Google_sign_in_creates_an_account_with_pkce()
    {
        Factory.Google.Claims = FakeGoogle.ClaimsFor("New.Person@Example.com", "google-123", "New Person");
        using var browser = Browser();
        var google = await StartAsync(browser);
        Assert.Equal(ApiFactory.GoogleClientId, google["client_id"]);
        Assert.Equal("http://testserver/api/auth/google/callback", google["redirect_uri"]);
        Assert.Equal("openid email profile", google["scope"]);

        Assert.Equal("/", await CallbackAsync(browser, $"code=the-code&state={google["state"]}"));
        var form = Factory.Google.LastForm;
        Assert.Equal("the-code", form["code"]);
        Assert.Equal(google["code_challenge"],
            Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]))));

        var me = await browser.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(("New Person", "new.person@example.com"),
            (me.GetProperty("name").GetString(), me.GetProperty("email").GetString()));
        Assert.Equal(["1"], await Query("SELECT count(*)::text FROM users WHERE google_sub = 'google-123'"));

        await SignInWithGoogleAsync("new.person@example.com", "google-123");
        Assert.Equal(["1"], await Query("SELECT count(*)::text FROM users WHERE google_sub = 'google-123'"));
    }

    [DatabaseFact]
    public async Task Callback_rejects_bad_state_and_untrusted_tokens()
    {
        using var browser = Browser();
        var google = await StartAsync(browser);
        Assert.Equal("/?auth_error=expired", await CallbackAsync(browser, "code=abc&state=forged"));
        Assert.Equal("/?auth_error=expired", await CallbackAsync(browser, $"code=abc&state={google["state"]}"));

        google = await StartAsync(browser);
        Assert.Equal("/?auth_error=cancelled", await CallbackAsync(browser, $"error=access_denied&state={google["state"]}"));

        var claims = FakeGoogle.ClaimsFor("x@example.com", "sub-x");
        claims["aud"] = "someone-else";
        Factory.Google.Claims = claims;
        google = await StartAsync(browser);
        Assert.Equal("/?auth_error=failed", await CallbackAsync(browser, $"code=abc&state={google["state"]}"));

        claims = FakeGoogle.ClaimsFor("x@example.com", "sub-x");
        claims["email_verified"] = false;
        Factory.Google.Claims = claims;
        google = await StartAsync(browser);
        Assert.Equal("/?auth_error=unverified", await CallbackAsync(browser, $"code=abc&state={google["state"]}"));

        await AssertStatus(401, browser.GetAsync("/api/auth/me"));
        Assert.Equal(["0"], await Query("SELECT count(*)::text FROM users WHERE google_sub = 'sub-x'"));
    }

    [DatabaseFact]
    public async Task Owner_claims_orgs_from_before_accounts()
    {
        await Query("INSERT INTO orgs (name, created_at) VALUES ('legacy', now()) RETURNING name");

        using var stranger = await SignInWithGoogleAsync("stranger@example.com", "sub-stranger");
        Assert.Equal("[]", (await stranger.GetFromJsonAsync<JsonElement>("/api/v1/orgs")).GetRawText());

        using var owner = await SignInWithGoogleAsync(ApiFactory.OwnerEmail, "sub-owner");
        var orgs = await owner.GetFromJsonAsync<JsonElement>("/api/v1/orgs");
        Assert.Equal(["legacy"], orgs.EnumerateArray().Select(o => o.GetProperty("name").GetString()));
    }

    [DatabaseFact]
    public async Task Workspaces_are_private()
    {
        await CreateWorkspaceAsync();
        await Batch([new { op = "put", key = "HOST", value = "owner-only" }]);
        using var other = await Factory.SignedInClientAsync("other@example.com", "Other User");

        Assert.Equal("[]", (await other.GetFromJsonAsync<JsonElement>("/api/v1/orgs")).GetRawText());
        Assert.Empty((await other.GetFromJsonAsync<JsonElement>("/api/v1/tree")).GetProperty("children").EnumerateArray());
        await AssertStatus(404, other.GetAsync(Base));
        await AssertStatus(404, other.GetAsync("/api/v1/history/acme"));
        await AssertStatus(404, other.PostAsJsonAsync("/api/v1/orgs/acme/apps", new { name = "intruder" }));

        await AssertStatus(201, other.PostAsJsonAsync("/api/v1/orgs", new { name = "acme" }));
        Assert.Equal("[]", (await other.GetFromJsonAsync<JsonElement>("/api/v1/orgs/acme/apps")).GetRawText());
        Assert.Equal(2, (await Get("/api/v1/orgs/acme/apps")).GetArrayLength());
        await AssertStatus(409, Client.PostAsJsonAsync("/api/v1/orgs", new { name = "acme" }));
    }
}
