using MetadataComposer.Configuration;
using MetadataComposer.Contracts;
using MetadataComposer.Infrastructure;
using MetadataComposer.Security;

namespace MetadataComposer.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/health", () => new { Status = "ok" });

        var auth = routes.MapGroup("/api/auth");
        auth.MapPost("/login", Login);
        auth.MapGet("/me", (CurrentUser user) => user).RequireOwner();
        auth.MapPost("/logout", (CurrentUser _, HttpContext context) =>
        {
            context.Response.Cookies.Delete(SessionTokens.CookieName, new CookieOptions { Path = "/" });
            return new OkResponse();
        }).RequireOwner();
    }

    private static OkResponse Login(LoginRequest body, HttpContext context, LoginThrottle throttle,
        SessionTokens sessions, AppSettings settings)
    {
        var password = body.Validated();
        var address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (!throttle.TryRecordAttempt(address))
            throw new ApiException(StatusCodes.Status429TooManyRequests, "Too many attempts. Try again in one minute.");
        if (!PasswordHasher.Verify(password, settings.OwnerPasswordHash))
            throw new ApiException(StatusCodes.Status401Unauthorized, "Incorrect password");
        throttle.Reset(address);
        context.Response.Cookies.Append(SessionTokens.CookieName, sessions.Create(), new CookieOptions
        {
            HttpOnly = true,
            Secure = settings.CookieSecure,
            SameSite = SameSiteMode.Strict,
            MaxAge = SessionTokens.Lifetime,
            Path = "/",
        });
        return new OkResponse();
    }
}
