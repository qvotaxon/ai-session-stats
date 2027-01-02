using System;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Common;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>
/// The gate over the real gate that pauses consents on a raised folder flag. <c>usage-history</c> (issue #657) is given while the inner
/// gate says given and the flag is either not raised or covered by the latest give. The kinds of <see cref="AnalysisConsentKinds"/>
/// (issue #874) have no confirmation of their own yet, so any raised flag pauses them. Every other kind follows the inner gate and reads
/// no folder, so a journal that holds names is still applied. A pause deletes nothing and changes no file. Fail closed: a reading that
/// failed, a folder that cannot be confirmed, a missing or unreadable key and a record that cannot be read all mean paused. An exception the reader does
/// not expect is a defect and propagates, like the exceptions of <see cref="ConsentGate"/>. Entering and leaving the pause are logged
/// once each, with no path, user, SID or hash.
/// </summary>
internal sealed class OwnSessionsConsentGate(
    IConsentGate inner, ConsentStore store, IOwnSessionsFolders folders, FolderConfirmationKey key, ILogger<OwnSessionsConsentGate> logger) : IConsentGate
{
    private int paused;
    private int analysisPaused;

    public bool IsGiven(string consentKind)
    {
        if (!inner.IsGiven(consentKind))
        {
            return false;
        }

        if (AnalysisConsentKinds.Contains(consentKind))
        {
            return IsAnalysisOpen();
        }

        if (consentKind != ConsentKinds.UsageHistory)
        {
            return true;
        }

        var open = IsOpen();
        if (!open && Interlocked.Exchange(ref paused, 1) == 0)
        {
            logger.LogWarning("Usage history is paused: a source folder flag is raised and is not covered by the latest confirmation.");
        }
        else if (open && Interlocked.Exchange(ref paused, 0) == 1)
        {
            logger.LogInformation("Usage history is no longer paused.");
        }

        return open;
    }

    // One latch for the group, apart from that of usage-history: the flag alone decides, so the four kinds cannot differ.
    private bool IsAnalysisOpen()
    {
        var open = !folders.ReadSources().Flags.NeedsOwnSessionsConfirmation;
        if (!open && Interlocked.Exchange(ref analysisPaused, 1) == 0)
        {
            logger.LogWarning("The consents for AI analysis and data sources are paused: a source folder flag is raised.");
        }
        else if (open && Interlocked.Exchange(ref analysisPaused, 0) == 1)
        {
            logger.LogInformation("The consents for AI analysis and data sources are no longer paused.");
        }

        return open;
    }

    private bool IsOpen()
    {
        var reading = folders.ReadSources();
        if (!reading.Flags.NeedsOwnSessionsConfirmation)
        {
            return true;
        }

        try
        {
            var latestGive = store.Load().Answers(ConsentKinds.UsageHistory).LastOrDefault(a => a.Action == ConsentAction.Give);
            var held = key.Read(out var bytes) == FolderConfirmationKeyState.Ok ? bytes : null;
            return OwnSessionsCoverage.IsCovered(reading, latestGive, held);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
