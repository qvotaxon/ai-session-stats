using System.Threading;
using System.Threading.Tasks;

namespace SessionInsights.Infrastructure.Sessions;

internal enum EvolveSessionCleanupOutcome
{
    Removed,
    NotFound,
    InvalidId,
    OutsideRoot,
    ExistedBeforeRun,
    ReparsePoint,
    NoWorkspace,
    Unreadable,
    CwdMismatch,
    IdMismatch,
    Failed,
}

/// <summary>The working folder a cleanup expects the session to have been run in: a closed choice, never a path.</summary>
internal enum CleanupWorkingFolder
{
    Evolve,
    Report,
}

/// <summary>Removes the Copilot session folder that one Evolve analysis or one report run created, and nothing else.</summary>
internal interface IEvolveSessionCleanup
{
    /// <summary>True when something with this id already exists in the child's Copilot session-state folder.</summary>
    bool Exists(string sessionId);

    Task<EvolveSessionCleanupOutcome> RemoveAsync(string sessionId, CleanupWorkingFolder folder, bool existedBeforeRun, CancellationToken cancellationToken);

    /// <summary>
    /// The clean-up after a run that was killed and whose process has ended: removes the session with every check of
    /// <see cref="RemoveAsync"/> and looks once more shortly after, because a late write can bring the folder back. True when
    /// no session of the run is left, also when there never was one.
    /// </summary>
    Task<bool> RemoveAfterKillAsync(string sessionId, CleanupWorkingFolder folder, bool existedBeforeRun, CancellationToken cancellationToken);
}
