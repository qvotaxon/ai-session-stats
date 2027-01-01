using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>
/// Stops storing for this run of the app after a withdrawal that may not be saved (issue #924). Kept in memory only, so a restart ends
/// it. It is set before the withdrawal is saved and ends only when a withdrawal or a new permission of the kind is saved.
/// </summary>
internal sealed class WithdrawalStop
{
    private volatile bool history;
    private volatile bool names;

    public bool IsStopped(string consentKind) => consentKind switch
    {
        ConsentKinds.UsageHistory => history,
        ConsentKinds.AgentNames => names || history,
        _ => false,
    };

    /// <summary>A withdrawal of the usage history stops both kinds.</summary>
    public void Set(string consentKind)
    {
        if (consentKind == ConsentKinds.UsageHistory)
        {
            history = true;
            names = true;
        }
        else if (consentKind == ConsentKinds.AgentNames)
        {
            names = true;
        }
    }

    /// <summary>A saved withdrawal of the history ends both stops; a saved give of it ends only its own.</summary>
    public void Saved(string consentKind, ConsentAction action)
    {
        if (consentKind == ConsentKinds.UsageHistory)
        {
            history = false;
            if (action == ConsentAction.Withdraw)
            {
                names = false;
            }
        }
        else if (consentKind == ConsentKinds.AgentNames)
        {
            names = false;
        }
    }
}
