using MetadataComposer.Configuration;
using MetadataComposer.Infrastructure;

namespace MetadataComposer.Security;

/// <summary>The authenticated caller. Bind it as an endpoint parameter.</summary>
public sealed record CurrentUser(string Name, string? Csrf)
{
    public static ValueTask<CurrentUser?> BindAsync(HttpContext context) =>
        ValueTask.FromResult<CurrentUser?>(context.Items[typeof(CurrentUser)] as CurrentUser
            ?? throw new InvalidOperationException("Endpoint is missing RequireOwner()"));
}

/// <summary>Endpoint metadata: the owner must be signed in, or present the read API token if allowed.</summary>
public sealed record OwnerAccess(bool AllowReadToken);

public static class OwnerAccessExtensions
{
    public static TBuilder RequireOwner<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new OwnerAccess(AllowReadToken: false));

    public static TBuilder AllowReadToken<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new OwnerAccess(AllowReadToken: true));

    /// <summary>
    /// Authenticates before the endpoint binds its body, so unauthenticated callers get 401
    /// rather than validation errors.
    /// </summary>
    public static IApplicationBuilder UseOwnerAuthentication(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var access = context.GetEndpoint()?.Metadata.GetMetadata<OwnerAccess>();
        if (access is not null)
        {
            var auth = context.RequestServices.GetRequiredService<OwnerAuthentication>();
            context.Items[typeof(CurrentUser)] = access.AllowReadToken
                ? auth.AuthenticateReader(context.Request)
                : auth.Authenticate(context.Request);
        }
        await next(context);
    });
}

public sealed class OwnerAuthentication(AppSettings settings, SessionTokens sessions)
{
    public CurrentUser Authenticate(HttpRequest request)
    {
        var session = sessions.Read(request.Cookies[SessionTokens.CookieName])
            ?? throw new ApiException(StatusCodes.Status401Unauthorized, "Please sign in");
        var safe = HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method);
        if (!safe && !FixedTime.Equal(request.Headers["X-CSRF-Token"].ToString(), session.Csrf))
            throw new ApiException(StatusCodes.Status403Forbidden, "Invalid request token");
        return new CurrentUser(settings.OwnerName, session.Csrf);
    }

    public CurrentUser AuthenticateReader(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header["Bearer ".Length..] : header;
        if (settings.ReadApiToken.Length > 0 && FixedTime.Equal(token, settings.ReadApiToken))
            return new CurrentUser("read-api", null);
        return Authenticate(request);
    }
}
