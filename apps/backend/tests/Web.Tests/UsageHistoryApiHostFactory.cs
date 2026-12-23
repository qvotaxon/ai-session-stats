using System.Linq;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Web.Tests;

/// <summary>
/// The base of every Web test host for the usage history endpoints (#554). It removes the usage history writer, so that no pass
/// rewrites a planted file, recreates state or sets the held count between a test's precondition and its act. The descriptor is found
/// with <c>Single</c>: a registration that changes form fails every usage history Web test loudly instead of letting the writer run.
/// The host proof of #551 keeps its own factory, which keeps the writer.
/// </summary>
public abstract class UsageHistoryApiHostFactory : IsolatedHostFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            var writer = services.Single(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(UsageHistoryWriter));
            services.Remove(writer);
        });
    }
}

/// <summary>The one host for the read-only tests on a fresh store.</summary>
public sealed class UsageHistoryReadHostFactory : UsageHistoryApiHostFactory;
