using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SessionInsights.Application.Common;

namespace SessionInsights.Web.Tests;

internal static class ReadinessExtensions
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Starts the host and returns a client only once startup indexing has finished. The host answers every /api request
    /// with 503 until then, so a test that builds its own host must not send its first /api request before this returns.
    /// </summary>
    public static async Task<HttpClient> CreateReadyClientAsync(this WebApplicationFactory<Program> app, CancellationToken cancellationToken)
    {
        var client = app.CreateClient();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Limit);
            await app.Services.GetRequiredService<ApplicationReadiness>().WaitAsync(timeout.Token);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }
}
