using System;
using System.Collections.Generic;
using System.Linq;

namespace SessionInsights.Application.Snapshots;

/// <summary>Where the data lives decides one sentence of a consent text (ADR-0021 amendment of #543, decision 9).</summary>
public enum ConsentTextVariant
{
    /// <summary>The default data folder, in the user's own profile.</summary>
    DefaultFolder,

    /// <summary>A data root the user configured.</summary>
    ConfiguredFolder,

    /// <summary>A configured data root that looks synchronised by a sync client.</summary>
    SynchronisedFolder,

    /// <summary>The default data folder, which looks synchronised (for example a redirected profile folder).</summary>
    SynchronisedDefaultFolder,
}

/// <summary>One consent text, in the parts that every text must have (decision 11 of the ADR-0021 amendment of #543).</summary>
public sealed record ConsentText(
    string Title,
    string Covers,
    string UsedFor,
    string Where,
    string ConsequenceOfGranting,
    string ConsequenceOfNotGranting,
    string SwitchOff,
    string? Extra)
{
    /// <summary>The whole text as the prompt shows it.</summary>
    public string Full => string.Join(
        "\n\n",
        new[]
        {
            Title,
            "What it covers: " + Covers,
            "Where it is kept: " + Where,
            "What it is used for: " + UsedFor,
            "The consequence of granting it: " + ConsequenceOfGranting,
            "The consequence of not granting it: " + ConsequenceOfNotGranting,
            "Switching it off: " + SwitchOff,
            Extra ?? string.Empty,
        }.Where(part => part.Length > 0));
}

/// <summary>
/// The consent texts. Every <c>textVersion</c> of every kind maps to one immutable text (per location variant); a changed wording is a
/// new version, never an edit. Each claim is true and testable: nothing says the metric files are encrypted, and nothing says the app
/// never connects (it has an update check).
/// </summary>
public static class ConsentTexts
{
    private const string NotSent = " Your usage history is not sent anywhere and not shared.";
    private const string DefaultWhere = "on your computer, in your own user folder." + NotSent;
    private const string ConfiguredWhere = "on your computer, in the folder you configured." + NotSent;
    private const string SynchronisedTail =
        " That folder looks synchronised: the sync client you use copies the files in it to its cloud. Session Insights sends none of these files.";
    private const string SynchronisedWhere = "on your computer, in the folder you configured." + SynchronisedTail;
    private const string SynchronisedDefaultWhere = "on your computer, in your own user folder." + SynchronisedTail;

    /// <summary>The variant for a data root: a synchronised-looking root, else a configured one, else the default.</summary>
    public static ConsentTextVariant VariantFor(FolderFlags flags) =>
        flags.DataRootSynchronised ? (flags.DataRootConfigured ? ConsentTextVariant.SynchronisedFolder : ConsentTextVariant.SynchronisedDefaultFolder)
        : flags.DataRootConfigured ? ConsentTextVariant.ConfiguredFolder
        : ConsentTextVariant.DefaultFolder;

    private static string NotGranted(string text, bool storedDataExists) =>
        storedDataExists ? text + " What is already stored stays on your computer until you clear it or switch it off." : text;

    /// <summary>Every text of every consent kind, oldest first. A kind has its own versions; a revision is an editorial wording of a version.</summary>
    public static IReadOnlyList<ConsentTextEntry> History { get; } =
    [
        new(ConsentKinds.UsageHistory, 1, 1, ConsentTextClass.Initial, "Initial text", null, null,
            (variant, form) => BuildV1(ConsentKinds.UsageHistory, variant, form == ConsentTextForm.StoredData)),
        new(ConsentKinds.AgentNames, 1, 1, ConsentTextClass.Initial, "Initial text", null, null,
            (variant, form) => BuildV1(ConsentKinds.AgentNames, variant, form == ConsentTextForm.StoredData)),
    ];

    /// <summary>The text of a kind at a version and revision, in a variant and form, or null when no such text exists.</summary>
    public static ConsentText? Get(string consentKind, int textVersion, int revision, ConsentTextVariant variant, ConsentTextForm form) =>
        History.FirstOrDefault(entry => entry.Kind == consentKind && entry.Version == textVersion && entry.Revision == revision)?.Text(variant, form);

    /// <summary>The latest revision of a kind at a version, or null when that version does not exist.</summary>
    /// <param name="storedDataExists">Data is already stored (for example in the re-ask after a missing or unreadable record): declining then keeps it.</param>
    public static ConsentText? Get(string consentKind, int textVersion, ConsentTextVariant variant, bool storedDataExists = false) =>
        History.Where(entry => entry.Kind == consentKind && entry.Version == textVersion).MaxBy(entry => entry.Revision)
            ?.Text(variant, storedDataExists ? ConsentTextForm.StoredData : ConsentTextForm.Normal);

    private static ConsentText BuildV1(string consentKind, ConsentTextVariant variant, bool storedDataExists)
    {
        var where = variant switch
        {
            ConsentTextVariant.ConfiguredFolder => ConfiguredWhere,
            ConsentTextVariant.SynchronisedFolder => SynchronisedWhere,
            ConsentTextVariant.SynchronisedDefaultFolder => SynchronisedDefaultWhere,
            _ => DefaultWhere,
        };

        return consentKind switch
        {
            ConsentKinds.UsageHistory => new ConsentText(
                "Keep your usage history",
                "Numbers for each session, transcript file, day and model from your own Claude Code and Copilot CLI transcripts: tokens, costs, turns, tool calls and failures, hooks, permission denials, how often skills and subagents ran, whether a harness plugin was in use on that day for that model and its version, and the version of the CLI. "
                    + "A session is stored with its id and a project as a code, not as its folder name or path. It never holds prompts, answers, file contents or paths.",
                "To show how your own usage changes over time on the trend pages.",
                "It is kept " + where,
                "The trend pages show figures about your own sessions that go back further than the transcripts that still exist.",
                NotGranted("The app works fully, and the trend pages show no history. Nothing new is stored.", storedDataExists),
                "You can switch it off and delete everything it stored in one action.",
                "Switching it off also withdraws your consent to keep the names of agents, skills and plugins, and deletes those names."),
            ConsentKinds.AgentNames => new ConsentText(
                "Keep the names of agents, skills and plugins",
                "The names of the agents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, with how often each was used, stored for each session, transcript file, day and model, and exactly as written, "
                    + "including the names of your own custom agents and skills.",
                "To show which agents, skills and plugins you use, instead of only how many.",
                "It is kept " + where,
                "The trend pages can name the agents, skills and plugins. A name you chose yourself is stored as written, so a name that holds a personal or customer name is stored too.",
                NotGranted("Only counts are stored, without names. No new names are stored.", storedDataExists),
                "You can switch it off and delete the names in one action.",
                "Do not use personal names, customer names or health, religious or similar terms in the names of your own agents and skills."),
            _ => throw new ArgumentOutOfRangeException(nameof(consentKind)),
        };
    }
}
