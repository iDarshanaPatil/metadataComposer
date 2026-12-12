using MetadataComposer.Configuration;
using MetadataComposer.Data;
using MetadataComposer.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MetadataComposer.Security;

/// <summary>The authenticated caller. Bind it as an endpoint parameter.</summary>
public sealed record CurrentUser(int Id, string Name, string Email, string? PictureUrl, string? Csrf)
{
    public static ValueTask<CurrentUser?> BindAsync(HttpContext context) =>
        ValueTask.FromResult<CurrentUser?>(From(context));

    public static CurrentUser From(HttpContext context) =>
        context.Items[typeof(CurrentUser)] as CurrentUser
            ?? throw new InvalidOperationException("Endpoint is missing RequireUser()");
}

/// <summary>The signed-in user for services that are not endpoint handlers.</summary>
public sealed class CurrentUserAccessor(IHttpContextAccessor accessor)
{
    public CurrentUser User => CurrentUser.From(accessor.HttpContext
        ?? throw new InvalidOperationException("No current request"));
}

/// <summary>Endpoint metadata: a user must be signed in, or present the read API token if allowed.</summary>
public sealed record UserAccess(bool AllowReadToken);

public static class UserAccessExtensions
{
    public static TBuilder RequireUser<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new UserAccess(AllowReadToken: false));

    public static TBuilder AllowReadToken<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new UserAccess(AllowReadToken: true));

    /// <summary>
    /// Authenticates before the endpoint binds its body, so unauthenticated callers get 401
    /// rather than validation errors.
    /// </summary>
    public static IApplicationBuilder UseUserAuthentication(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var access = context.GetEndpoint()?.Metadata.GetMetadata<UserAccess>();
        if (access is not null)
        {
            var auth = context.RequestServices.GetRequiredService<UserAuthentication>();
            context.Items[typeof(CurrentUser)] = access.AllowReadToken
                ? await auth.AuthenticateReader(context.Request)
                : await auth.Authenticate(context.Request);
        }
        await next(context);
    });
}

public sealed class UserAuthentication(AppSettings settings, SessionTokens sessions, MetadataDbContext db)
{
    public async Task<CurrentUser> Authenticate(HttpRequest request)
    {
        var session = sessions.Read(request.Cookies[SessionTokens.CookieName])
            ?? throw new ApiException(StatusCodes.Status401Unauthorized, "Please sign in");
        var safe = HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method);
        if (!safe && !FixedTime.Equal(request.Headers["X-CSRF-Token"].ToString(), session.Csrf))
            throw new ApiException(StatusCodes.Status403Forbidden, "Invalid request token");
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == session.UserId)
            ?? throw new ApiException(StatusCodes.Status401Unauthorized, "Please sign in");
        return new CurrentUser(user.Id, user.Name, user.Email, user.PictureUrl, session.Csrf);
    }

    public async Task<CurrentUser> AuthenticateReader(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header["Bearer ".Length..] : header;
        if (settings.ReadApiToken.Length == 0 || !FixedTime.Equal(token, settings.ReadApiToken))
            return await Authenticate(request);
        var owner = settings.OwnerEmail.Length == 0 ? null
            : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == settings.OwnerEmail);
        if (owner is null)
            throw new ApiException(StatusCodes.Status401Unauthorized, "The read token works once the OWNER_EMAIL account has signed in");
        return new CurrentUser(owner.Id, "read-api", owner.Email, null, null);
    }
}
