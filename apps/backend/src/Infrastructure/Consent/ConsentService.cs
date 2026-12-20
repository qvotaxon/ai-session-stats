using System;
using System.IO.Abstractions;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

internal sealed class ConsentService(
    ConsentStore store,
    ConsentStateReader reader,
    ISnapshotStore snapshots,
    ConsentCatalogue catalogue,
    TimeProvider clock) : IConsentService
{
    public ConsentState StateOf(string consentKind) => ConsentState.NotAsked;

    public bool PromptAsks(string consentKind) => false;

    public Task<ConsentChangeResult> GiveAsync(string consentKind, CancellationToken cancellationToken) => Task.FromResult(ConsentChangeResult.Done);

    public Task<ConsentChangeResult> DeclineAsync(string consentKind, CancellationToken cancellationToken) => Task.FromResult(ConsentChangeResult.Done);

    public Task<ConsentChangeResult> WithdrawAsync(string consentKind, CancellationToken cancellationToken) => Task.FromResult(ConsentChangeResult.Done);

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
