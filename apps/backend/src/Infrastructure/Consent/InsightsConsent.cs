using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>The delete watermarks, the withdrawal times and the change notification of the developer-insights kinds (issue #620).</summary>
internal sealed class InsightsConsent(ConsentStore store, ISnapshotStore snapshots, ILogger<InsightsConsent>? logger = null) : IInsightsConsent
{
    public event Action<ConsentChange>? Changed;

    public ConsentTimeRead ReadLatestWithdrawal(string consentKind)
    {
        if (!IsInsightsKind(consentKind))
        {
            throw new ArgumentOutOfRangeException(nameof(consentKind), "Not a developer-insights consent kind.");
        }

        var record = store.Load();
        if (record.Health == ConsentFileHealth.Unreadable)
        {
            return new ConsentTimeRead(ConsentTimeState.Unreadable, null);
        }

        return ConsentRules.WithdrawnAt(record.Answers(consentKind)) is { } at
            ? new ConsentTimeRead(ConsentTimeState.Ok, at)
            : new ConsentTimeRead(ConsentTimeState.None, null);
    }

    public ConsentTimeRead ReadClearedAt(string consentKind)
    {
        RequireWatermarkKind(consentKind);
        var record = store.Load();
        return record.Health == ConsentFileHealth.Unreadable
            ? new ConsentTimeRead(ConsentTimeState.Unreadable, null)
            : record.ReadClearedAt(consentKind);
    }

    public async Task<bool> SetClearedAtAsync(string consentKind, DateTimeOffset at, CancellationToken cancellationToken)
    {
        RequireWatermarkKind(consentKind);
        var stored = false;
        await snapshots.RunExclusiveAsync(
            steps =>
            {
                // As in a Clear: only into a readable record, which is never created or renamed aside for a watermark.
                var record = store.Load();
                if (record.Health != ConsentFileHealth.Ok)
                {
                    return;
                }

                record.SetClearedAt(ClearInstant.CeilToMillisecond(at), consentKind);
                stored = Write(record, steps);
            },
            cancellationToken).ConfigureAwait(false);
        return stored;
    }

    public async Task<bool> RemoveClearedAtAsync(string consentKind, CancellationToken cancellationToken)
    {
        RequireWatermarkKind(consentKind);
        var removed = false;
        await snapshots.RunExclusiveAsync(
            steps =>
            {
                var record = store.Load();
                removed = record.Health switch
                {
                    ConsentFileHealth.Missing => true,
                    ConsentFileHealth.Ok => !record.RemoveClearedAt(consentKind) || Write(record, steps),
                    _ => false,
                };
            },
            cancellationToken).ConfigureAwait(false);
        return removed;
    }

    /// <summary>Tells the subscribers of a recorded answer; does nothing for another kind. Call it only after the consent lock is released.</summary>
    public void Publish(string consentKind, ConsentAction action)
    {
        if (!IsInsightsKind(consentKind) || Changed is not { } handlers)
        {
            return;
        }

        var change = new ConsentChange(consentKind, action);
        foreach (var handler in handlers.GetInvocationList().Cast<Action<ConsentChange>>())
        {
            try
            {
                handler(change);
            }
            catch (Exception ex)
            {
                // Every type: the answer is stored, and no subscriber may turn that into a failed answer. By type only, never a message.
                logger?.LogWarning("A subscriber of a consent change failed ({ExceptionType})", ex.GetType().Name);
            }
        }
    }

    private bool Write(ConsentRecord record, IExclusiveSteps steps)
    {
        if (!store.Write(record))
        {
            return false;
        }

        steps.MarkWritten();
        return true;
    }

    private static bool IsInsightsKind(string consentKind) =>
        consentKind is InsightsConsentKinds.PromptRecords or InsightsConsentKinds.EffortRatings or InsightsConsentKinds.BuildTestOutcomes;

    private static void RequireWatermarkKind(string consentKind)
    {
        if (consentKind is not (InsightsConsentKinds.PromptRecords or InsightsConsentKinds.BuildTestOutcomes))
        {
            throw new ArgumentOutOfRangeException(nameof(consentKind), "This consent kind has no delete watermark here.");
        }
    }
}
