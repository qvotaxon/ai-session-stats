using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Scalar.AspNetCore;
using Serilog;
using SessionInsights.Application;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure;
using SessionInsights.Infrastructure.Claude;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Security;
using SessionInsights.ServiceDefaults;
using SessionInsights.Web;
using SessionInsights.Web.Middleware;

const string ServiceName = "SessionInsights";

var builder = WebApplication.CreateBuilder(args);

// Composition root: the only place that reads IConfiguration. Everything else receives IOptions<SessionInsightsOptions>.
var bootstrap = new SessionInsightsOptions();
builder.Configuration.GetSection(SessionInsightsOptions.SectionName).Bind(bootstrap);

// One-shot mode for the uninstaller (#597): no web host, no logger. It stands before the own-folder refusal, which is about the source
// folders: the removal reads none of them, and a refused one must not leave the user's data behind.
if (args.Contains(OwnDataRemovalCommand.Flag))
{
    return OwnDataRemovalCommand.Run(bootstrap, System.Console.Out);
}

// The limit of issue #511, on the bootstrap copy and before both modes: a configured folder that is not an own folder is never used.
// The uninstaller refuses with its fixed text when the Claude Code config folder is refused; the web host starts the small error host instead of the full one.
var ownFolderFailures = OwnSourceFolders.Validate(bootstrap);

// One-shot mode for the uninstaller: no web host, no logger, just the removal and an exit code.
if (args.Contains(ClaudeProtectionCommand.Flag))
{
    // The removal reads and writes only the settings.json of the resolved Claude Code config folder, so only a refusal of that folder
    // stops it (#658, owner decision of 2026-12-23). Fail closed: any refused folder that the removal could use blocks it.
    if (ClaudeProtectionCommand.BlocksUninstall(ownFolderFailures))
    {
        return ClaudeProtectionCommand.Refused(System.Console.Out);
    }

    return ClaudeProtectionCommand.Run(new FileSystem(), bootstrap, System.AppContext.BaseDirectory, System.Console.Out);
}

var staticFilesPath = ResolveStaticFilesPath(bootstrap.StaticFilesPath ?? builder.Configuration["Frontend:StaticFilesPath"], builder.Environment);

// A refused folder starts only the small error host, which says which setting to change (the options backstop below stays as the last guard).
if (ownFolderFailures.Count > 0)
{
    return ConfigurationErrorHost.Run(builder, bootstrap, ownFolderFailures, staticFilesPath, ServiceName);
}

builder.Services.Configure<SessionInsightsOptions>(builder.Configuration.GetSection(SessionInsightsOptions.SectionName));
builder.Services.AddOptions<SessionInsightsOptions>()
    .Validate(o => o.HasValidHarnessNames(), "HarnessPluginName and HarnessMarketplace must start with a letter or digit and contain only letters, digits, '.', '_' or '-'.")
    .ValidateOnStart();
builder.Services.AddOwnSourceFoldersBackstop();
builder.Services.PostConfigure<SessionInsightsOptions>(o =>
    o.StaticFilesPath ??= builder.Configuration["Frontend:StaticFilesPath"]);

builder.Host.UseWindowsService(options => options.ServiceName = ServiceName);
builder.Host.UseSerilog((context, services, logger) => logger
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
    // Each host keeps its own logger: the static Log.Logger is process-wide, so hosts that share a process (the web tests) would
    // otherwise route Microsoft.Extensions.Logging to whichever host was built last, and close it when that host is disposed.
    preserveStaticLogger: true);

// Loopback only: Kestrel never listens on another interface, whatever ASPNETCORE_URLS says.
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, bootstrap.Port));

builder.AddServiceDefaults();
builder.Services.AddSingleton(new StatusLineExpectation(
    typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "StatusLineScriptSha256").Value ?? string.Empty));
builder.Services.AddSingleton<IInstalledVersion>(new SessionInsights.Web.AssemblyInstalledVersion(typeof(Program).Assembly));
builder.Services.AddApplication();
builder.Services.AddInfrastructure();
builder.Services.AddControllers();
builder.Services.AddOpenApi();

builder.Services.AddSingleton(sp => new SpaIndexService(staticFilesPath, sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<SpaIndexService>>()));

var app = builder.Build();

app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<HostOriginMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseMiddleware<ApiTokenMiddleware>();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api")
        && context.RequestServices.GetRequiredService<ApplicationReadiness>().Status != "ready")
    {
        context.Response.Headers.RetryAfter = "1";
        await ProblemWriter.WriteAsync(context, StatusCodes.Status503ServiceUnavailable, "Service Unavailable", "Session Insights is still initializing. Check /startup for readiness.");
        return;
    }

    await next(context);
});
app.UseMiddleware<SpaIndexMiddleware>();

if (staticFilesPath is not null && Directory.Exists(staticFilesPath))
{
    app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(staticFilesPath) });
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapDefaultEndpoints();
app.MapGet("/startup", (HttpContext context, ApplicationReadiness readiness) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return new { status = readiness.Status };
});
app.MapGet("/version", (IInstalledVersion installed) => new { version = installed.Value });
app.MapControllers();

// SPA fallback (never for /api): unknown GET routes get index.html so client-side routing works.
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

static string? ResolveStaticFilesPath(string? configured, IHostEnvironment environment)
{
    if (!string.IsNullOrWhiteSpace(configured))
    {
        return Path.GetFullPath(configured, environment.ContentRootPath);
    }

    var published = Path.Combine(environment.ContentRootPath, "wwwroot");
    if (File.Exists(Path.Combine(published, "index.html")) || !environment.IsDevelopment())
    {
        return published;
    }

    // Development: apps/backend/src/Web -> apps/frontend/dist
    return Path.GetFullPath(Path.Combine(environment.ContentRootPath, "..", "..", "..", "frontend", "dist"));
}

public partial class Program;
