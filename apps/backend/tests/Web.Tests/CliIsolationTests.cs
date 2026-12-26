using System;
using System.IO;
using System.Linq;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using SessionInsights.Application.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

public sealed class CliIsolationHostFactory : IsolatedHostFactory;

/// <summary>
/// Guard of issue #770: no Web test host may be able to resolve a real <c>claude</c> or <c>copilot</c> CLI. The hosts built here run
/// none of the app's hosted services and get a substitute process runner, so these tests start no process, also when they fail. Only
/// hosts derived with <c>WithWebHostBuilder</c> are booted: the two base factories themselves are never started here.
/// </summary>
[Collection("IsolatedHost")]
public sealed class CliIsolationTests(CliIsolationHostFactory isolated) : IClassFixture<CliIsolationHostFactory>
{
    // The host's own registration, which starts the in-memory server; every other hosted service is removed.
    private const string WebServerService = "GenericWebHostService";

    [Fact]
    public void IsolatedHost_CliPaths_ResolveToNoExecutable() => AssertNoCliResolves(isolated);

    [Fact]
    public void SecurityHost_CliPaths_ResolveToNoExecutable()
    {
        using var security = new SecurityFixture();

        AssertNoCliResolves(security);
    }

    private static void AssertNoCliResolves(WebApplicationFactory<Program> factory)
    {
        var processes = Substitute.For<IProcessRunner>();
        using var app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            var hosted = services
                .Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType?.Name != WebServerService)
                .ToList();
            foreach (var descriptor in hosted)
            {
                services.Remove(descriptor);
            }

            services.RemoveAll<IProcessRunner>();
            services.AddSingleton(processes);
        }));

        app.Services.GetServices<IHostedService>().Select(s => s.GetType().Name).ShouldBe([WebServerService]);
        var options = app.Services.GetRequiredService<IOptions<SessionInsightsOptions>>().Value;
        var locator = app.Services.GetRequiredService<IExecutableLocator>();
        foreach (var path in new[] { options.ClaudeCliPath, options.CopilotCliPath })
        {
            // A bare name is searched for on PATH and in the install folders; only a full path skips that search.
            Path.IsPathFullyQualified(path).ShouldBeTrue("a test host must not get a CLI name that is searched for");
            locator.Locate(path).ShouldBeNull("the CLI path of a test host must not exist");
        }

        processes.ReceivedCalls().ShouldBeEmpty();
    }
}
