using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Npgsql;

namespace MetadataComposer.Infrastructure;

public sealed record ErrorResponse(string Error);

public static class ErrorHandling
{
    /// <summary>Turns exceptions into <c>{"error": ...}</c> responses without echoing request values.</summary>
    public static IApplicationBuilder UseApiErrors(this IApplicationBuilder app)
    {
        var logger = app.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger("MetadataComposer.Errors");
        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (Exception e) when (!context.Response.HasStarted)
            {
                var (status, message) = Describe(e);
                if (status >= 500) logger.LogError(e, "Unhandled error for {Method} {Path}", context.Request.Method, context.Request.Path);
                context.Response.Clear();
                context.Response.StatusCode = status;
                await context.Response.WriteAsJsonAsync(new ErrorResponse(message));
            }
        });
        // Bodies for 404/405 and other empty error responses produced by routing.
        app.UseStatusCodePages(async status =>
            await status.HttpContext.Response.WriteAsJsonAsync(
                new ErrorResponse(ReasonPhrases.GetReasonPhrase(status.HttpContext.Response.StatusCode))));
        return app;
    }

    private static (int Status, string Message) Describe(Exception e) => e switch
    {
        ApiException api => (api.StatusCode, api.Message),
        BadHttpRequestException { InnerException: JsonException json } bad =>
            (bad.StatusCode, json.Path is null ? "Invalid JSON in request body" : $"Invalid request body at {json.Path}"),
        BadHttpRequestException { StatusCode: StatusCodes.Status415UnsupportedMediaType } bad =>
            (bad.StatusCode, "Request body must be JSON"),
        BadHttpRequestException bad => (bad.StatusCode, "Invalid request"),
        _ when IsIntegrityViolation(e) =>
            (StatusCodes.Status409Conflict, "A database rule or concurrent change prevented this operation; nothing was saved."),
        _ => (StatusCodes.Status500InternalServerError, "Internal server error"),
    };

    private static bool IsIntegrityViolation(Exception e)
    {
        for (Exception? current = e; current is not null; current = current.InnerException)
            if (current is PostgresException { SqlState: var state } && state.StartsWith("23", StringComparison.Ordinal))
                return true;
        return false;
    }
}
