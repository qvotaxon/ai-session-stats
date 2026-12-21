using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>Runs the start-up invariant of the consent layer before the other hosted services start. A failure is logged and never stops the app; it leaves <see cref="ConsentStartupState"/> unfinished.</summary>
internal sealed class ConsentStartup(IConsentService consent, ConsentStartupState state, ILogger<ConsentStartup> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await consent.StartAsync(cancellationToken).ConfigureAwait(false);
            state.MarkFinished();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The consent start-up could not finish ({ExceptionType}); nothing more is written or deleted until the next start", ex.GetType().Name);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
