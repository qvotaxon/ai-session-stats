using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Common;
using SessionInsights.ServiceDefaults;
using SessionInsights.Web.Middleware;

namespace SessionInsights.Web;

/// <summary>
/// What starts instead of the full host when a configured folder option or an inherited folder variable is not the user's own (issues #511 and #658): the same loopback port, the
/// same security middleware, <c>/health</c>, <c>/startup</c> with the refused option or variable names and fixed reasons, and the static SPA, so
/// the start-up screen can say which setting or variable to change. It has no controllers, no token, no session or consent service and no
/// hosted service, so nothing reads a session or writes a file beyond the log. It never holds a value, a path or a user name.
/// </summary>
internal static class ConfigurationErrorHost
{
    public static int Run(
        WebApplicationBuilder builder,
        SessionInsightsOptions bootstrap,
        IReadOnlyList<OwnFolderFailure> failures,
        string? staticFilesPath,
        string serviceName)
    {
        builder.Host.UseWindowsService(options => options.ServiceName = serviceName);
        builder.Host.UseSerilog((_, logger) => logger
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Warning)
            .Enrich.FromLogContext()
            // The content root is an absolute path, which on an installed app holds the profile name (ADR-0021 item 7).
            .Filter.ByExcluding(e => e.MessageTemplate.Text.Contains("{ContentRoot}", System.StringComparison.Ordinal))
            .WriteTo.Console()
            .WriteTo.File(
                Path.Combine(bootstrap.ResolveDataRoot(), "logs", "session-insights-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                shared: true),
            preserveStaticLogger: true);
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, bootstrap.Port));
        builder.AddServiceDefaults();
        builder.Services.AddSingleton(sp => new SpaIndexService(staticFilesPath, sp.GetRequiredService<ILogger<SpaIndexService>>()));

        var app = builder.Build();
        foreach (var failure in failures)
        {
            app.Logger.LogError("The setting or variable {Option} is not used: {Reason}. Only the error screen is served.", failure.Option, failure.Reason);
        }

        var refused = failures.Select(f => new { option = f.Option, reason = f.Reason }).ToArray();

        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseMiddleware<HostOriginMiddleware>();
        // As in the full host: a failed request is logged by exception type and top method, not by its message (ADR-0021 item 7).
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        app.UseMiddleware<SpaIndexMiddleware>();
        if (staticFilesPath is not null && Directory.Exists(staticFilesPath))
        {
            app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(staticFilesPath) });
        }

        app.MapDefaultEndpoints();
        app.MapGet("/startup", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return new { status = "configuration-error", refused };
        });

        // The SPA for client routes (GET only); the API and every other method are not served here.
        app.MapFallback(context =>
        {
            if (context.Request.Path.StartsWithSegments("/api") || !HttpMethods.IsGet(context.Request.Method))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            }

            return context.RequestServices.GetRequiredService<SpaIndexService>().WriteAsync(context);
        });

        app.Run();
        return 0;
    }
}
