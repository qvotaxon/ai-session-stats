using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace SessionInsights.Web.Middleware;

/// <summary>Adds browser hardening headers to every response, including static files, the SPA index, errors and short-circuits.</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    internal const string ContentSecurityPolicy =
        "default-src 'self'; img-src 'self' data:; connect-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'; style-src 'self' 'unsafe-inline'";

    public Task InvokeAsync(HttpContext context)
    {
        // Usage history figures must not stay in the browser's cache after a withdrawal or a Clear (#550, #554). Set here so that the
        // answers of the other middleware (401, 403, 500, 503) carry it too.
        var noStore = context.Request.Path.StartsWithSegments("/api/v1/trends", StringComparison.OrdinalIgnoreCase)
            || context.Request.Path.StartsWithSegments("/api/v1/usage-history", StringComparison.OrdinalIgnoreCase)
            || IsSessionReadTime(context.Request.Path);

        context.Response.OnStarting(static state =>
        {
            var (response, noStore) = ((HttpResponse, bool))state;
            var headers = response.Headers;
            headers["Content-Security-Policy"] = ContentSecurityPolicy;
            headers["Referrer-Policy"] = "no-referrer";
            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "DENY";
            if (noStore)
            {
                headers.CacheControl = "no-store";
            }

            return Task.CompletedTask;
        }, (context.Response, noStore));

        return next(context);
    }

    // The timeline per prompt holds reply times, and a session's time and live state are worked out at read time: none of them is
    // kept anywhere (#254, #256). Routing ignores a trailing slash, so this does too.
    private static bool IsSessionReadTime(PathString path) =>
        path.StartsWithSegments("/api/v1/sessions", StringComparison.OrdinalIgnoreCase, out var rest)
        && rest.Value?.TrimEnd('/') is { } tail
        && (tail.EndsWith("/prompts", StringComparison.OrdinalIgnoreCase)
            || tail.EndsWith("/time", StringComparison.OrdinalIgnoreCase)
            || tail.Equals("/live", StringComparison.OrdinalIgnoreCase));
}
