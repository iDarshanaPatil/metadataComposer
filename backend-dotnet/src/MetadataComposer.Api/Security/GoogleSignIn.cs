using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MetadataComposer.Configuration;

namespace MetadataComposer.Security;

public sealed record GoogleProfile(string Subject, string Email, string Name, string? PictureUrl);

public sealed class GoogleSignInException(string code) : Exception(code)
{
    /// <summary>Short code passed to the frontend as <c>?auth_error=</c>; never free text.</summary>
    public string Code { get; } = code;
}

/// <summary>
/// OAuth 2.0 authorization code flow with PKCE against Google. The <c>state</c> and PKCE
/// verifier travel in a short-lived cookie scoped to the callback path.
/// </summary>
public sealed class GoogleSignIn(AppSettings settings, HttpClient http, TimeProvider time)
{
    public const string StateCookieName = "metadata_oauth";
    public const string AuthorizeUrl = "https://accounts.google.com/o/oauth2/v2/auth";
    public const string TokenUrl = "https://oauth2.googleapis.com/token";
    private static readonly string[] Issuers = ["https://accounts.google.com", "accounts.google.com"];

    public string RedirectUri => settings.AllowedOrigin.TrimEnd('/') + "/api/auth/google/callback";

    public string Start(HttpResponse response)
    {
        var state = Random();
        var verifier = Random();
        response.Cookies.Append(StateCookieName, state + "." + verifier, new CookieOptions
        {
            HttpOnly = true,
            Secure = settings.CookieSecure,
            SameSite = SameSiteMode.Lax,
            MaxAge = TimeSpan.FromMinutes(10),
            Path = "/api/auth/google",
        });
        var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return AuthorizeUrl + QueryString.Create(new Dictionary<string, string?>
        {
            ["client_id"] = settings.GoogleClientId,
            ["redirect_uri"] = RedirectUri,
            ["response_type"] = "code",
            ["scope"] = "openid email profile",
            ["state"] = state,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["prompt"] = "select_account",
        });
    }

    public async Task<GoogleProfile> Complete(HttpRequest request, HttpResponse response)
    {
        var cookie = request.Cookies[StateCookieName];
        response.Cookies.Delete(StateCookieName, new CookieOptions { Path = "/api/auth/google" });
        if (request.Query.ContainsKey("error")) throw new GoogleSignInException("cancelled");

        var parts = (cookie ?? "").Split('.');
        var state = request.Query["state"].ToString();
        var code = request.Query["code"].ToString();
        if (parts.Length != 2 || state.Length == 0 || code.Length == 0 || !FixedTime.Equal(state, parts[0]))
            throw new GoogleSignInException("expired");

        using var token = await http.PostAsync(TokenUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = code,
            ["client_id"] = settings.GoogleClientId,
            ["client_secret"] = settings.GoogleClientSecret,
            ["redirect_uri"] = RedirectUri,
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = parts[1],
        }));
        if (!token.IsSuccessStatusCode) throw new GoogleSignInException("failed");
        using var body = JsonDocument.Parse(await token.Content.ReadAsStreamAsync());
        if (!body.RootElement.TryGetProperty("id_token", out var idToken) || idToken.GetString() is not { } jwt)
            throw new GoogleSignInException("failed");
        return ReadIdToken(jwt);
    }

    /// <summary>
    /// The ID token comes straight from Google's token endpoint over TLS, so its claims are
    /// trusted without verifying the signature (OpenID Connect Core 3.1.3.7).
    /// </summary>
    private GoogleProfile ReadIdToken(string jwt)
    {
        var segments = jwt.Split('.');
        if (segments.Length != 3) throw new GoogleSignInException("failed");
        JsonElement claims;
        try
        {
            claims = JsonDocument.Parse(Base64Url.DecodeFromChars(segments[1])).RootElement;
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            throw new GoogleSignInException("failed");
        }

        string? Text(string name) =>
            claims.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        var expires = claims.TryGetProperty("exp", out var exp) && exp.TryGetInt64(out var seconds) ? seconds : 0;
        var verified = claims.TryGetProperty("email_verified", out var flag)
            && (flag.ValueKind == JsonValueKind.True || (flag.ValueKind == JsonValueKind.String && flag.GetString() == "true"));

        if (!Issuers.Contains(Text("iss")) || Text("aud") != settings.GoogleClientId
            || expires < time.GetUtcNow().ToUnixTimeSeconds())
            throw new GoogleSignInException("failed");
        if (Text("sub") is not { Length: > 0 } subject || Text("email") is not { Length: > 0 } email || !verified)
            throw new GoogleSignInException("unverified");

        email = email.ToLowerInvariant();
        return new GoogleProfile(subject, email, Text("name") is { Length: > 0 } name ? name : email, Text("picture"));
    }

    private static string Random() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
}
