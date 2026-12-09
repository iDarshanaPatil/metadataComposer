using MetadataComposer.Configuration;

namespace MetadataComposer.Infrastructure;

public static class RequestSafety
{
    /// <summary>Rejects cross-origin mutations and adds no-cache/no-sniff/no-referrer headers to every response.</summary>
    public static IApplicationBuilder UseRequestSafety(this IApplicationBuilder app, AppSettings settings) => app.Use(async (context, next) =>
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.CacheControl = "no-store";
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            return Task.CompletedTask;
        });

        var method = context.Request.Method;
        var safe = HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);
        var origin = context.Request.Headers.Origin.ToString();
        if (!safe && origin.Length > 0 && origin != settings.AllowedOrigin)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ErrorResponse("Origin not allowed"));
            return;
        }
        await next(context);
    });
}
