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

    /// <summary>A configured data root on a network location.</summary>
    NetworkFolder,

    /// <summary>The default data folder, which is on a network location (for example a redirected profile folder).</summary>
    NetworkDefaultFolder,
}

/// <summary>One section of the second layer of a consent text, shown under "More information".</summary>
public sealed record ConsentTextSection(string Heading, string Text);

/// <summary>
/// One consent text, in the parts that every text must have (decision 11 of the ADR-0021 amendment of #543), in two layers: the prompt
/// and the "More information" sections. Both layers belong to the same version, revision, variant and form.
/// </summary>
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
    /// <summary>The line that shows the reader which version of the text this is.</summary>
    public string VersionLabel { get; init; } = string.Empty;

    /// <summary>The first words of the prompt: what is asked, and by whom.</summary>
    public string Opening { get; init; } = string.Empty;

    /// <summary>How long the data is kept.</summary>
    public string HowLong { get; init; } = string.Empty;

    /// <summary>The second layer. The app shows it on request, under "More information".</summary>
    public IReadOnlyList<ConsentTextSection> MoreInformation { get; init; } = [];

    /// <summary>The first layer: the text as the prompt shows it. An empty part is left out.</summary>
    public string Prompt => Join(
        [
            Title,
            VersionLabel,
            Opening,
            "What it covers: " + Covers,
            "Where it is kept: " + Where,
            HowLong.Length > 0 ? "How long it is kept: " + HowLong : string.Empty,
            "What it is used for: " + UsedFor,
            "The consequence of granting it: " + ConsequenceOfGranting,
            "The consequence of not granting it: " + ConsequenceOfNotGranting,
            "Switching it off: " + SwitchOff,
            Extra ?? string.Empty,
        ]);

    /// <summary>Both layers as one string: what the text pins hash, so that a change in either layer breaks a pin.</summary>
    public string Full => MoreInformation.Count == 0
        ? Prompt
        : Join([Prompt, "More information", .. MoreInformation.Select(section => $"{section.Heading}: {section.Text}")]);

    private static string Join(IEnumerable<string> parts) => string.Join("\n\n", parts.Where(part => part.Length > 0));
}

/// <summary>
/// The consent texts, one per kind, version, revision, location variant and form. A text is immutable from the first non-preview release
/// in which a screen shows it; until then it may be edited, with its pin updated. After that a material change is a new version and an
/// editorial change is a new revision (ADR-0021 amendment of #611). Nothing says the metric files are encrypted, and nothing says the
/// app never connects (it has an update check).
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
    private const string NetworkTail =
        " That folder is a network location: Session Insights writes the files to the computer or device that holds it and sends them nowhere else."
        + " If another program, such as a sync client, copies files from that folder, they also go where that program sends them.";
    private const string NetworkWhere = "in the folder you configured." + NetworkTail;
    private const string NetworkDefaultWhere = "in your own user folder." + NetworkTail;

    /// <summary>The variant for a data root: a network one, else a synchronised-looking one, else a configured one, else the default.</summary>
    public static ConsentTextVariant VariantFor(FolderFlags flags) =>
        flags.DataRootNetwork ? (flags.DataRootConfigured ? ConsentTextVariant.NetworkFolder : ConsentTextVariant.NetworkDefaultFolder)
        : flags.DataRootSynchronised ? (flags.DataRootConfigured ? ConsentTextVariant.SynchronisedFolder : ConsentTextVariant.SynchronisedDefaultFolder)
        : flags.DataRootConfigured ? ConsentTextVariant.ConfiguredFolder
        : ConsentTextVariant.DefaultFolder;

    private static string NotGranted(string text, ConsentTextVariant variant, bool storedDataExists)
    {
        if (!storedDataExists)
        {
            return text;
        }

        var place = variant is ConsentTextVariant.NetworkFolder or ConsentTextVariant.NetworkDefaultFolder ? "in that folder" : "on your computer";
        return $"{text} What is already stored stays {place} until you clear it or switch it off.";
    }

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
            ConsentTextVariant.NetworkFolder => NetworkWhere,
            ConsentTextVariant.NetworkDefaultFolder => NetworkDefaultWhere,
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
                NotGranted("The app works fully, and the trend pages show no history. Nothing new is stored.", variant, storedDataExists),
                "You can switch it off and delete everything it stored in one action.",
                "Switching it off also withdraws your consent to keep the names of agents, skills and plugins, and deletes those names."),
            ConsentKinds.AgentNames => new ConsentText(
                "Keep the names of agents, skills and plugins",
                "The names of the agents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, with how often each was used, stored for each session, transcript file, day and model, and exactly as written, "
                    + "including the names of your own custom agents and skills.",
                "To show which agents, skills and plugins you use, instead of only how many.",
                "It is kept " + where,
                "The trend pages can name the agents, skills and plugins. A name you chose yourself is stored as written, so a name that holds a personal or customer name is stored too.",
                NotGranted("Only counts are stored, without names. No new names are stored.", variant, storedDataExists),
                "You can switch it off and delete the names in one action.",
                "Do not use personal names, customer names or health, religious or similar terms in the names of your own agents and skills."),
            _ => throw new ArgumentOutOfRangeException(nameof(consentKind)),
        };
    }
}
