using System.Linq;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Common;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>
/// The own-sessions status for the consent screens (issue #657). Read-only: it reads the folders, the consent record and the key, and
/// creates no file and no folder. Fixed kinds only. An exception the folder reader does not expect is a defect and propagates.
/// </summary>
internal sealed class OwnSessionsStatusReader(IOwnSessionsFolders folders, ConsentStore store, FolderConfirmationKey key) : IOwnSessionsStatus
{
    public OwnSessionsStatus Read()
    {
        var reading = folders.ReadSources();
        if (!reading.Flags.NeedsOwnSessionsConfirmation)
        {
            return new OwnSessionsStatus(false, true, false, []);
        }

        var kinds = reading.Raised
            .Select(r => new ConfirmedKind(r.Source == OwnFolderSource.Claude ? OwnSessionsSource.Claude : OwnSessionsSource.Copilot, r.Kind))
            .Distinct()
            .ToList();
        var latestGive = store.Load().Answers(ConsentKinds.UsageHistory).LastOrDefault(a => a.Action == ConsentAction.Give);
        var held = key.Read(out var bytes) == FolderConfirmationKeyState.Ok ? bytes : null;
        return new OwnSessionsStatus(true, reading.Confirmable, OwnSessionsCoverage.IsCovered(reading, latestGive, held), kinds);
    }
}
