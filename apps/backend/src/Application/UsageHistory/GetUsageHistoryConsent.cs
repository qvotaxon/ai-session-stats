using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Mediator;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Application.UsageHistory;

/// <summary>The read of <c>GET /api/v1/usage-history/consent</c> (#555). It writes nothing.</summary>
public sealed record GetUsageHistoryConsentQuery : IQuery<ConsentViewDto>;

public sealed class GetUsageHistoryConsentQueryHandler(
    IConsentService consent,
    IOwnSessionsStatus ownSessions,
    IUsageHistoryFiles files,
    ConsentCatalogue catalogue) : IQueryHandler<GetUsageHistoryConsentQuery, ConsentViewDto>
{
    public async ValueTask<ConsentViewDto> Handle(GetUsageHistoryConsentQuery query, CancellationToken cancellationToken)
    {
        // The form takes the store lock. A lock that cannot be taken fails the whole read: a guessed form could put the name of a text
        // the user did not see into the record.
        var history = await ReadKindAsync(ConsentKinds.UsageHistory, cancellationToken);
        var names = await ReadKindAsync(ConsentKinds.AgentNames, cancellationToken);
        var facts = files.Read();
        var held = facts.StoreBytes > 0 || facts.NamesHeld || facts.AsideFiles.Count > 0 || facts.FolderKeyExists;

        return ConsentViewRules.Compose(
            new ConsentViewInputs(
                history,
                names,
                ownSessions.Read(),
                facts.UsageHistoryAnswers.Any(answer => answer.Action == ConsentAction.Give),
                facts.FolderFlags,
                facts.UsageHistoryAnswers.LastOrDefault(answer => answer.Action != ConsentAction.Decline)?.Action == ConsentAction.Withdraw,
                facts.AgentNamesAnswers.Any(answer => answer.Action != ConsentAction.Decline),
                consent.RecordProblem(),
                consent.IsStopped(ConsentKinds.UsageHistory),
                consent.IsStopped(ConsentKinds.AgentNames),
                consent.StartupPending,
                held,
                facts.HeldUnknown),
            catalogue);
    }

    private async Task<ConsentKindInputs> ReadKindAsync(string kind, CancellationToken cancellationToken) =>
        new(consent.StateOf(kind), consent.PromptAsks(kind), await consent.FormForAsync(kind, cancellationToken));
}
