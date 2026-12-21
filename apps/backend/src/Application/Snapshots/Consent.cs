using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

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

/// <summary>One entry of the append-only answer list of a kind in <c>consents.json</c>.</summary>
public sealed record ConsentAnswer(ConsentAction Action, int TextVersion, DateTimeOffset At);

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
}

/// <summary>The consent layer that every screen and sub-issue uses.</summary>
public interface IConsentService
{
    ConsentState StateOf(string consentKind);

    /// <summary>Whether the consent prompt asks for this kind now.</summary>
    bool PromptAsks(string consentKind);

    Task<ConsentChangeResult> GiveAsync(string consentKind, CancellationToken cancellationToken);

    /// <summary>Records a <c>decline</c> (the prompt sends it when it is closed). Deletes nothing.</summary>
    Task<ConsentChangeResult> DeclineAsync(string consentKind, CancellationToken cancellationToken);

    /// <summary>The only action that deletes. A withdrawal of <c>usage-history</c> also withdraws <c>agent-names</c>.</summary>
    Task<ConsentChangeResult> WithdrawAsync(string consentKind, CancellationToken cancellationToken);

    /// <summary>The start-up invariant, inside the store lock, before anything else is read or written.</summary>
    Task StartAsync(CancellationToken cancellationToken);
}
