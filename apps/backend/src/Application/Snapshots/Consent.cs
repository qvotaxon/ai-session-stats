using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Common;

namespace SessionInsights.Application.Snapshots;

/// <summary>The state of one consent kind (issue #549, "The state of a kind"). These names are the only ones the API and the other sub-issues use.</summary>
public enum ConsentState
{
    RecordMissing,
    RecordUnreadable,
    NotAsked,
    Withdrawn,
    Given,
    NewTextPending,
    NewTextDeclined,
    Declined,
}

public enum ConsentAction
{
    Give,
    Decline,
    Withdraw,
}

/// <summary>The screen on which an answer was given.</summary>
public enum ConsentSurface
{
    Prompt,
    Settings,
}

/// <summary>
/// The strings that <c>consents.json</c> stores for the text variant, the form and the surface. An explicit map, never <c>ToString()</c>:
/// renaming an enum value must not change stored data.
/// </summary>
public static class ConsentLabels
{
    public static string Of(ConsentTextVariant variant) => variant switch
    {
        ConsentTextVariant.DefaultFolder => "default-folder",
        ConsentTextVariant.ConfiguredFolder => "configured-folder",
        ConsentTextVariant.SynchronisedFolder => "synchronised-folder",
        ConsentTextVariant.SynchronisedDefaultFolder => "synchronised-default-folder",
        ConsentTextVariant.NetworkFolder => "network-folder",
        ConsentTextVariant.NetworkDefaultFolder => "network-default-folder",
        _ => throw new ArgumentOutOfRangeException(nameof(variant)),
    };

    public static string Of(ConsentTextForm form) => form switch
    {
        ConsentTextForm.Normal => "normal",
        ConsentTextForm.StoredData => "stored-data",
        _ => throw new ArgumentOutOfRangeException(nameof(form)),
    };

    public static string Of(ConsentState state) => state switch
    {
        ConsentState.RecordMissing => "record-missing",
        ConsentState.RecordUnreadable => "record-unreadable",
        ConsentState.NotAsked => "not-asked",
        ConsentState.Withdrawn => "withdrawn",
        ConsentState.Given => "given",
        ConsentState.NewTextPending => "new-text-pending",
        ConsentState.NewTextDeclined => "new-text-declined",
        ConsentState.Declined => "declined",
        _ => throw new ArgumentOutOfRangeException(nameof(state)),
    };

    public static string Of(ConsentSurface surface) => surface switch
    {
        ConsentSurface.Prompt => "prompt",
        ConsentSurface.Settings => "settings",
        _ => throw new ArgumentOutOfRangeException(nameof(surface)),
    };

    // The reverse of the maps above, exact and case-sensitive: an answer sends back the label it was given (#555).
    public static bool TryParse(string? label, out ConsentTextVariant variant) => TryReverse(label, Of, out variant);

    public static bool TryParse(string? label, out ConsentTextForm form) => TryReverse(label, Of, out form);

    public static bool TryParse(string? label, out ConsentSurface surface) => TryReverse(label, Of, out surface);

    private static bool TryReverse<T>(string? label, Func<T, string> labelOf, out T value)
        where T : struct, Enum
    {
        foreach (var candidate in Enum.GetValues<T>())
        {
            if (string.Equals(labelOf(candidate), label, StringComparison.Ordinal))
            {
                value = candidate;
                return true;
            }
        }

        value = default;
        return false;
    }
}

/// <summary>
/// One entry of the append-only answer list of a kind in <c>consents.json</c>. The last four fields say which text was shown and where;
/// null means "not recorded" (an answer from a build before they existed). On a withdrawal no text is shown: <c>Revision</c> is then the
/// current revision of the current version at that time (the same meaning <c>TextVersion</c> has there), <c>TextVariant</c> and
/// <c>Form</c> are null, and <c>Surface</c> is where the withdrawal was made. The values are labels, read as written: a value from a
/// newer build is kept, not rejected.
/// </summary>
public sealed record ConsentAnswer(
    ConsentAction Action,
    int TextVersion,
    DateTimeOffset At,
    int? Revision = null,
    string? TextVariant = null,
    string? Surface = null,
    string? Form = null,
    FolderConfirmation? FolderConfirmation = null);

/// <summary>
/// One folder the user confirmed on a <c>usage-history</c> <c>give</c> (issue #657): the source and the kind of the raised flag, and the
/// keyed hash of the folder's final path. Fixed labels and a hash, never a path. The values are labels, read as written: a value from a
/// newer build, or a hash that is not 64 hex characters, is kept, not rejected (it then never matches).
/// </summary>
public sealed record ConfirmedFolder(string Source, string Kind, string Hash)
{
    /// <summary>Prints the labels only, never the hash.</summary>
    public override string ToString() => $"ConfirmedFolder {{ Source = {Source}, Kind = {Kind} }}";
}

/// <summary>The folders confirmed on one <c>give</c> (issue #657). Absent on an answer from before it existed and on a <c>give</c> while no flag was raised.</summary>
public sealed record FolderConfirmation(IReadOnlyList<ConfirmedFolder> Folders)
{
    /// <summary>Prints the number only.</summary>
    public override string ToString() => $"FolderConfirmation {{ Folders = {Folders.Count} }}";
}

/// <summary>The current text version of each consent kind. A new version of one kind asks again for that kind only.</summary>
/// <param name="versions">The current version of each kind.</param>
/// <param name="latestRevisions">The latest revision per kind and version; null, or a missing entry, means revision 1.</param>
public sealed class ConsentCatalogue(
    IReadOnlyDictionary<string, int> versions,
    IReadOnlyDictionary<(string Kind, int Version), int>? latestRevisions = null)
{
    /// <summary>The newest version of each kind, and the newest revision of each version, from <see cref="ConsentTexts.History"/>.</summary>
    public static ConsentCatalogue Default { get; } = FromHistory(ConsentTexts.History);

    private static ConsentCatalogue FromHistory(IReadOnlyList<ConsentTextEntry> history) => new(
        history.GroupBy(entry => entry.Kind).ToDictionary(kind => kind.Key, kind => kind.Max(entry => entry.Version)),
        history.GroupBy(entry => (entry.Kind, entry.Version)).ToDictionary(version => version.Key, version => version.Max(entry => entry.Revision)));

    public bool Knows(string kind) => versions.ContainsKey(kind);

    public int CurrentVersion(string kind) => versions[kind];

    /// <summary>The latest revision of a version of a kind; 1 when none is recorded.</summary>
    public int LatestRevision(string kind, int version) =>
        latestRevisions is not null && latestRevisions.TryGetValue((kind, version), out var revision) ? revision : 1;

    /// <summary>The latest revision of the current version of a kind.</summary>
    public int CurrentRevision(string kind) => LatestRevision(kind, CurrentVersion(kind));
}

/// <summary>The rules of the consent state machine. Pure: answers in, a state out.</summary>
public static class ConsentRules
{
    /// <summary>
    /// The state of a kind from its answers (rules 2 to 7, the first that matches decides). <paramref name="historyAnswers"/> is the
    /// answer list of <c>usage-history</c>: an <c>agent-names</c> answer from before its latest withdrawal does not count.
    /// </summary>
    public static ConsentState StateOf(string kind, IReadOnlyList<ConsentAnswer> answers, int currentVersion, IReadOnlyList<ConsentAnswer> historyAnswers)
    {
        var counted = answers;
        if (kind == ConsentKinds.AgentNames && WithdrawnAt(historyAnswers) is { } withdrawn)
        {
            counted = [.. answers.Where(a => a.At > withdrawn)];
        }

        if (counted.Count == 0)
        {
            return ConsentState.NotAsked;
        }

        var latest = counted[^1];
        if (latest.Action == ConsentAction.Withdraw)
        {
            return ConsentState.Withdrawn;
        }

        if (latest.Action == ConsentAction.Give)
        {
            return latest.TextVersion == currentVersion ? ConsentState.Given : ConsentState.NewTextPending;
        }

        var earlier = counted.Take(counted.Count - 1).LastOrDefault(a => a.Action != ConsentAction.Decline);
        if (earlier?.Action != ConsentAction.Give)
        {
            return ConsentState.Declined;
        }

        return latest.TextVersion == currentVersion ? ConsentState.NewTextDeclined : ConsentState.NewTextPending;
    }

    /// <summary>Whether the consent prompt asks: only in <c>not-asked</c> (for <c>usage-history</c>), <c>new-text-pending</c>, and a missing or unreadable record while data is held.</summary>
    public static bool PromptAsks(string kind, ConsentState state, bool dataHeld) => state switch
    {
        ConsentState.NotAsked => kind == ConsentKinds.UsageHistory,
        ConsentState.NewTextPending => true,
        ConsentState.RecordMissing or ConsentState.RecordUnreadable => dataHeld,
        _ => false,
    };

    /// <summary>The time of the latest <c>give</c>.</summary>
    public static DateTimeOffset? GivenAt(IReadOnlyList<ConsentAnswer> answers) =>
        answers.Where(a => a.Action == ConsentAction.Give).Select(a => (DateTimeOffset?)a.At).LastOrDefault();

    /// <summary>The time of the latest <c>withdraw</c>.</summary>
    public static DateTimeOffset? WithdrawnAt(IReadOnlyList<ConsentAnswer> answers) =>
        answers.Where(a => a.Action == ConsentAction.Withdraw).Select(a => (DateTimeOffset?)a.At).LastOrDefault();

    /// <summary>The text version of the latest <c>give</c>.</summary>
    public static int? TextVersion(IReadOnlyList<ConsentAnswer> answers) =>
        answers.Where(a => a.Action == ConsentAction.Give).Select(a => (int?)a.TextVersion).LastOrDefault();
}

public enum ConsentChangeResult
{
    Done,

    /// <summary><c>agent-names</c> can be given only while <c>usage-history</c> is given.</summary>
    NamesNeedHistory,

    UnknownKind,

    /// <summary>The user-only access rule of <c>snapshots/</c> could not be set at a grant: nothing was written.</summary>
    FolderNotRestricted,

    /// <summary>The user-only access rule of <c>consents.json</c> could not be set: nothing was written.</summary>
    FileNotRestricted,

    /// <summary>
    /// A <c>usage-history</c> <c>give</c> while a source folder flag is raised, without a confirmation that covers every raised kind per
    /// source (issue #657). Nothing was written, and no lock or file was created.
    /// </summary>
    FolderConfirmationRequired,

    /// <summary>
    /// A <c>usage-history</c> <c>give</c> while a raised source folder cannot be confirmed (a network location, a folder that cannot be
    /// opened, a missing folder below a folder owned by someone else, an unresolved user profile, or a reading that failed). Nothing was
    /// written. A change of the folder setting can resolve a network location, an entry that cannot be opened by that setting and a folder below
    /// another owner's folder; it cannot resolve an unresolved user profile, and a failed reading may resolve on a later reading. It wins over <see cref="FolderConfirmationRequired"/>.
    /// </summary>
    FolderNotConfirmable,
}

/// <summary>Why <c>consents.json</c> cannot be used (issue #924).</summary>
public enum ConsentRecordProblem
{
    None,

    /// <summary>It was read and cannot be parsed or has an invalid form. The only case in which it is put aside.</summary>
    Damaged,

    /// <summary>An I/O or access error.</summary>
    CannotOpen,

    /// <summary>Its schema version is higher than this version's.</summary>
    Newer,
}

/// <summary>The source whose folders a confirmation covers (issue #657).</summary>
public enum OwnSessionsSource
{
    Claude,
    Copilot,
}

/// <summary>One raised folder kind the user ticked for one source. The kind is one of the results that raise the flag, never a path.</summary>
public sealed record ConfirmedKind(OwnSessionsSource Source, OwnFolderResult Kind);

/// <summary>The kinds the user confirmed, per source (issue #657). It is sent on every <c>usage-history</c> <c>give</c> while a flag is raised.</summary>
public sealed record OwnSessionsConfirmation(IReadOnlyList<ConfirmedKind> Kinds);

/// <summary>
/// The text a screen showed when the user answered: the version and revision, the location variant, the form and the screen itself. The
/// caller passes what it showed, not what the server would show now, so the record names the text the user saw.
/// </summary>
/// <param name="Confirmation">The own-sessions confirmation of this <c>give</c>; ignored when no flag is raised and by every other action and kind (issue #657).</param>
public sealed record ConsentShown(
    int Version, int Revision, ConsentTextVariant Variant, ConsentTextForm Form, ConsentSurface Surface, OwnSessionsConfirmation? Confirmation = null);

/// <summary>A recorded <c>give</c> or <c>withdraw</c> of one developer-insights kind (issue #620).</summary>
public sealed record ConsentChange(string ConsentKind, ConsentAction Action);

public enum ConsentTimeState
{
    /// <summary>No such time is recorded, or there is no <c>consents.json</c>.</summary>
    None,

    Ok,

    /// <summary>The value, or the whole of <c>consents.json</c>, cannot be read. It never means "none".</summary>
    Unreadable,
}

/// <summary>A time read from <c>consents.json</c>; <paramref name="At"/> is set only when <paramref name="State"/> is <see cref="ConsentTimeState.Ok"/>.</summary>
public sealed record ConsentTimeRead(ConsentTimeState State, DateTimeOffset? At);

/// <summary>
/// What the developer-insights store needs from the consent layer (issue #620). It is apart from <see cref="IConsentService"/>, so that
/// a store can subscribe and also be a caller of that service without a dependency cycle. Every member that takes a kind throws
/// <see cref="ArgumentOutOfRangeException"/> for a kind it does not serve.
/// </summary>
public interface IInsightsConsent
{
    /// <summary>
    /// Raised after a <c>give</c> or a withdrawal of one of the three kinds is stored, and after the consent lock is released. A repeated
    /// withdrawal raises it too, although nothing is appended. A handler returns at once and queues its work: the caller of the consent
    /// layer may hold a lock of the store, so a handler takes none inline. A handler that throws is logged and changes nothing; the
    /// notification is not repeated.
    /// </summary>
    event Action<ConsentChange>? Changed;

    /// <summary>The time of the latest withdrawal of one of the three kinds, also when a later <c>give</c> follows it.</summary>
    ConsentTimeRead ReadLatestWithdrawal(string consentKind);

    /// <summary>The delete watermark of <c>prompt-records</c> or <c>build-test-outcomes</c>.</summary>
    ConsentTimeRead ReadClearedAt(string consentKind);

    /// <summary>
    /// Stores the delete watermark, in every consent state; a later stored time stays. False when <c>consents.json</c> does not hold it:
    /// the file is missing or unreadable (it is then neither created nor renamed), or it could not be restricted to the current user.
    /// </summary>
    Task<bool> SetClearedAtAsync(string consentKind, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>Removes the delete watermark. False when it may still be stored: the file is unreadable or could not be restricted.</summary>
    Task<bool> RemoveClearedAtAsync(string consentKind, CancellationToken cancellationToken);
}

/// <summary>The consent layer that every screen and sub-issue uses.</summary>
public interface IConsentService
{
    ConsentState StateOf(string consentKind);

    /// <summary>Whether the consent prompt asks for this kind now.</summary>
    bool PromptAsks(string consentKind);

    /// <summary>Why the record of the answers cannot be used now.</summary>
    ConsentRecordProblem RecordProblem();

    /// <summary>Stops storing this kind for this run of the app, because a withdrawal of it may not be saved (#924).</summary>
    void StopStoring(string consentKind);

    /// <summary>Whether storing this kind is stopped for this run.</summary>
    bool IsStopped(string consentKind);

    /// <summary>Whether the start-up work of the consent layer is still to be done, so nothing is stored.</summary>
    bool StartupPending { get; }

    /// <summary>
    /// The form of the consent text to show for this kind: <see cref="ConsentTextForm.StoredData"/> when rows of this kind are on disk,
    /// in every consent state, else <see cref="ConsentTextForm.Normal"/>. A screen asks this and never derives the form from a state.
    /// </summary>
    Task<ConsentTextForm> FormForAsync(string consentKind, CancellationToken cancellationToken);

    /// <summary>Records a <c>give</c> of the shown text. Throws <see cref="ArgumentOutOfRangeException"/>, and writes nothing, when the version is not the current one or the revision does not exist.</summary>
    Task<ConsentChangeResult> GiveAsync(string consentKind, ConsentShown shown, CancellationToken cancellationToken);

    /// <summary>Records a <c>decline</c> (the prompt sends it when it is closed). Deletes nothing.</summary>
    Task<ConsentChangeResult> DeclineAsync(string consentKind, ConsentShown shown, CancellationToken cancellationToken);

    /// <summary>The only action that deletes. A withdrawal of <c>usage-history</c> also withdraws <c>agent-names</c>.</summary>
    Task<ConsentChangeResult> WithdrawAsync(string consentKind, ConsentSurface surface, CancellationToken cancellationToken);

    /// <summary>The start-up invariant, inside the store lock, before anything else is read or written.</summary>
    Task StartAsync(CancellationToken cancellationToken);
}
