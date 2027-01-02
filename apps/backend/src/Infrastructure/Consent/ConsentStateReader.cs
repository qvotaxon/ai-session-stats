using System;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>Reads the state of a kind from <c>consents.json</c>. It touches no store, so the store's own gate can use it.</summary>
internal sealed class ConsentStateReader(ConsentStore store, IFileSystem fs, ConsentCatalogue catalogue)
{
    /// <summary>The stop of an unsaved withdrawal. It is here because the gate and the consent service share this reader.</summary>
    public WithdrawalStop Stop { get; } = new();

    public ConsentState StateOf(string kind)
    {
        if (!catalogue.Knows(kind))
        {
            return ConsentState.NotAsked;
        }

        var record = store.Load();
        return record.Health switch
        {
            ConsentFileHealth.Unreadable => ConsentState.RecordUnreadable,
            ConsentFileHealth.Missing => HoldsGrantTestFiles() ? ConsentState.RecordMissing : ConsentState.NotAsked,
            _ => ConsentRules.StateOf(kind, record.Answers(kind), catalogue.CurrentVersion(kind), record.Answers(ConsentKinds.UsageHistory)),
        };
    }

    /// <summary>True when any file of the first-grant test exists, or a consent file was renamed aside.</summary>
    public bool HoldsGrantTestFiles() => DataHeld() || store.AsideFiles().Count > 0;

    /// <summary>
    /// True when stored data is held (a file of the first-grant test). It is for the prompt and grant tests and never chooses a text
    /// form: after a Clear the salt and the watermark are held with no usage stored (<see cref="HoldsRows"/>).
    /// </summary>
    public bool DataHeld() => SnapshotFiles.HoldsFirstGrantTestFiles(fs, store.Root);

    /// <summary>
    /// True when <c>snapshots/</c> holds something of ours (<see cref="SnapshotFiles.HoldsSnapshotsData"/>). By name only, so it opens no
    /// file without the store lock: with a file of somebody else's under one of our names the answer is yes too often, never no.
    /// </summary>
    public bool HasSnapshotsFolder() => SnapshotFiles.HoldsSnapshotsData(fs, store.Root, checkContent: false);

    /// <summary>True when rows of this kind are on disk; false for any other kind. Read it under the store lock.</summary>
    public bool HoldsRows(string kind) => kind switch
    {
        ConsentKinds.UsageHistory => SnapshotFiles.HoldsUsageRows(fs, store.Root),
        ConsentKinds.AgentNames => SnapshotFiles.HoldsNameRows(fs, store.Root),
        _ => false,
    };

    /// <summary>True when there is data of ours under <c>snapshots/</c>, a Clear marker or an aside consent file: the only things start-up may have to act on.</summary>
    public bool HasStartupWork() =>
        HasSnapshotsFolder()
        || fs.File.Exists(fs.Path.Combine(store.Root, SnapshotFiles.ClearMarkerFileName))
        || store.AsideFiles().Count > 0;
}

/// <summary>The real gate: a kind is given only in the state <see cref="ConsentState.Given"/>. Any failure to read means not given.</summary>
internal sealed class ConsentGate(ConsentStateReader reader) : IConsentGate
{
    public bool IsGiven(string consentKind)
    {
        try
        {
            return !reader.Stop.IsStopped(consentKind) && reader.StateOf(consentKind) == ConsentState.Given;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
