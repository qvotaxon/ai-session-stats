using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>
/// Stops storing for this run of the app after a withdrawal that may not be saved (issue #924). Kept in memory only, so a restart ends
/// it. It is set before the withdrawal is saved and ends only when a withdrawal, or a new permission that began after the stop, is saved.
/// </summary>
internal sealed class WithdrawalStop
{
    private readonly object sync = new();
    private long sequence;

    /// <summary>When the stop of each kind was last set; zero when there is none.</summary>
    private long history;
    private long names;

    /// <summary>Taken when a give begins: that give ends only a stop set before this point.</summary>
    public long Mark
    {
        get
        {
            lock (sync)
            {
                return sequence;
            }
        }
    }

    public bool IsStopped(string consentKind)
    {
        lock (sync)
        {
            return consentKind switch
            {
                ConsentKinds.UsageHistory => history != 0,
                ConsentKinds.AgentNames => names != 0 || history != 0,
                _ => false,
            };
        }
    }

    /// <summary>A withdrawal of the usage history stops both kinds.</summary>
    public void Set(string consentKind)
    {
        lock (sync)
        {
            if (consentKind == ConsentKinds.UsageHistory)
            {
                history = names = ++sequence;
            }
            else if (consentKind == ConsentKinds.AgentNames)
            {
                names = ++sequence;
            }
        }
    }

    /// <summary>A saved withdrawal of the history ends both stops.</summary>
    public void Withdrawn(string consentKind)
    {
        lock (sync)
        {
            if (consentKind == ConsentKinds.UsageHistory)
            {
                history = names = 0;
            }
            else if (consentKind == ConsentKinds.AgentNames)
            {
                names = 0;
            }
        }
    }

    /// <summary>A saved give ends the stop of its own kind, unless that stop was set after the give began.</summary>
    public void Given(string consentKind, long mark)
    {
        lock (sync)
        {
            if (consentKind == ConsentKinds.UsageHistory && history <= mark)
            {
                history = 0;
            }
            else if (consentKind == ConsentKinds.AgentNames && names <= mark)
            {
                names = 0;
            }
        }
    }
}
