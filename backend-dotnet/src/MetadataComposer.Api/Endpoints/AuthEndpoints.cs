using MetadataComposer.Configuration;
using MetadataComposer.Contracts;
using MetadataComposer.Data;
using MetadataComposer.Domain;
using MetadataComposer.Security;
using Microsoft.EntityFrameworkCore;

namespace MetadataComposer.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/health", () => new { Status = "ok" });

        var auth = routes.MapGroup("/api/auth");
        auth.MapGet("/google", (HttpContext context, GoogleSignIn google) => Results.Redirect(google.Start(context.Response)));
        auth.MapGet("/google/callback", GoogleCallback);
        auth.MapGet("/me", (CurrentUser user) => user).RequireUser();
        auth.MapPost("/logout", (CurrentUser _, HttpContext context) =>
        {
            context.Response.Cookies.Delete(SessionTokens.CookieName, new CookieOptions { Path = "/" });
            return new OkResponse();
        }).RequireUser();
    }

    private static async Task<IResult> GoogleCallback(HttpContext context, GoogleSignIn google, SessionTokens sessions,
        MetadataDbContext db, AppSettings settings, ILoggerFactory logs)
    {
        GoogleProfile profile;
        try
        {
            profile = await google.Complete(context.Request, context.Response);
        }
        catch (Exception e) when (e is GoogleSignInException or HttpRequestException or TaskCanceledException)
        {
            if (e is not GoogleSignInException)
                logs.CreateLogger("MetadataComposer.Auth").LogWarning(e, "Google token exchange failed");
            var code = e is GoogleSignInException g ? g.Code : "failed";
            return Results.Redirect("/?auth_error=" + code);
        }

        var user = await SaveUser(db, settings, profile);
        context.Response.Cookies.Append(SessionTokens.CookieName, sessions.Create(user.Id), new CookieOptions
        {
            HttpOnly = true,
            Secure = settings.CookieSecure,
            SameSite = SameSiteMode.Strict,
            MaxAge = SessionTokens.Lifetime,
            Path = "/",
        });
        return Results.Redirect("/");
    }

    /// <summary>Creates the account on first sign-in; the owner also claims orgs from before accounts existed.</summary>
    private static async Task<User> SaveUser(MetadataDbContext db, AppSettings settings, GoogleProfile profile)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var user = await db.Users.SingleOrDefaultAsync(u => u.GoogleSub == profile.Subject);
        if (user is null) db.Users.Add(user = new User { GoogleSub = profile.Subject });
        user.Email = profile.Email;
        user.Name = profile.Name;
        user.PictureUrl = profile.PictureUrl;
        await db.SaveChangesAsync();
        if (settings.OwnerEmail.Length > 0 && profile.Email == settings.OwnerEmail)
            await db.Database.ExecuteSqlAsync($"""
                UPDATE orgs SET user_id = {user.Id}
                WHERE user_id IS NULL AND name NOT IN (SELECT name FROM orgs WHERE user_id = {user.Id})
                """);
        await transaction.CommitAsync();
        return user;
    }
}
