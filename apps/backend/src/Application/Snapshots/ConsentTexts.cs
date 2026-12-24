using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Application.Common;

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

/// <summary>One paragraph of the first layer of a consent text; <see cref="Label"/> is null for a paragraph without one.</summary>
public sealed record ConsentTextPart(string? Label, string Text);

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

    /// <summary>The paragraphs of the first layer below the title and the version label, in order. An empty paragraph is left out.</summary>
    public IReadOnlyList<ConsentTextPart> Parts => new ConsentTextPart[]
    {
        new(null, Opening),
        new("What it covers", Covers),
        new("Where it is kept", Where),
        new("How long it is kept", HowLong),
        new("What it is used for", UsedFor),
        new("The consequence of granting it", ConsequenceOfGranting),
        new("The consequence of not granting it", ConsequenceOfNotGranting),
        new("Switching it off", SwitchOff),
        new(null, Extra ?? string.Empty),
    }.Where(part => part.Text.Length > 0).ToList();

    /// <summary>The first layer: the text as the prompt shows it. An empty part is left out.</summary>
    public string Prompt => Join([Title, VersionLabel, .. Parts.Select(part => part.Label is null ? part.Text : $"{part.Label}: {part.Text}")]);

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
    private const string OwnChoice = "This is your own choice.";
    private const string BeforeYouAgreed =
        "Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.";
    private const string RecordIsKeptToo = "A record of your answers is kept too; \"What stays after deleting\" says what it holds.";

    /// <summary>The variant for a data root: a network one, else a synchronised-looking one, else a configured one, else the default.</summary>
    public static ConsentTextVariant VariantFor(FolderFlags flags) =>
        flags.DataRootNetwork ? (flags.DataRootConfigured ? ConsentTextVariant.NetworkFolder : ConsentTextVariant.NetworkDefaultFolder)
        : flags.DataRootSynchronised ? (flags.DataRootConfigured ? ConsentTextVariant.SynchronisedFolder : ConsentTextVariant.SynchronisedDefaultFolder)
        : flags.DataRootConfigured ? ConsentTextVariant.ConfiguredFolder
        : ConsentTextVariant.DefaultFolder;

    /// <summary>Every text of every consent kind, oldest first. A kind has its own versions; a revision is an editorial wording of a version.</summary>
    public static IReadOnlyList<ConsentTextEntry> History { get; } =
    [
        new(ConsentKinds.UsageHistory, 1, 1, ConsentTextClass.Initial, "Initial text", "#653 2026-12-24", "1.12.0",
            (variant, form) => BuildV1(ConsentKinds.UsageHistory, variant, form == ConsentTextForm.StoredData))
        {
            OwnSessions = OwnSessionsV1(),
        },
        new(ConsentKinds.AgentNames, 1, 1, ConsentTextClass.Initial, "Initial text", "#653 2026-12-24", "1.12.0",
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

    private static OwnSessionsText OwnSessionsV1() => new(
        "Are these your own sessions?",
        "Session Insights cannot tell that every session folder it reads is yours.",
        [
            new(OwnFolderResult.OtherOwner, "The folder, or the nearest folder above it that exists, belongs to another user or group."),
            new(OwnFolderResult.OwnerUnknown, "The owner of the folder, or of the nearest folder above it that exists, could not be read."),
            new(OwnFolderResult.NotLocal, "The folder is not on a built-in (fixed) drive, or Session Insights could not open or check it."),
            new(OwnFolderResult.NotFullyQualified, "Session Insights cannot use the path of the folder, because it is not a full path on a drive."),
        ],
        "The session folders Session Insights reads hold only my own sessions.",
        "Without this confirmation, Session Insights stores no new usage history. If a session folder changes later and Session Insights cannot tell that it is yours, storing pauses until it can tell or you confirm again. The pause deletes nothing.",
        "If you confirm, Session Insights adds to the record of your answers which CLI each folder it asked about belongs to, why it asked, and a code made from the folder's location, not the location itself. Switching usage history off deletes those details and the key that makes the codes. The record then still says that you confirmed, and when.");

    private const string PlainText = "The files are plain readable text.";

    private static bool IsNetwork(ConsentTextVariant variant) =>
        variant is ConsentTextVariant.NetworkFolder or ConsentTextVariant.NetworkDefaultFolder;

    private static bool IsSynchronised(ConsentTextVariant variant) =>
        variant is ConsentTextVariant.SynchronisedFolder or ConsentTextVariant.SynchronisedDefaultFolder;

    private static bool IsDefault(ConsentTextVariant variant) => variant is ConsentTextVariant.DefaultFolder
        or ConsentTextVariant.SynchronisedDefaultFolder or ConsentTextVariant.NetworkDefaultFolder;

    /// <summary>Where the stored data is, as a sentence says it. A network folder is not "on your computer".</summary>
    private static string Place(ConsentTextVariant variant) => IsNetwork(variant) ? "in that folder" : "on your computer";

    private static ConsentText BuildV1(string consentKind, ConsentTextVariant variant, bool storedDataExists) => consentKind switch
    {
        ConsentKinds.UsageHistory => UsageHistoryV1(variant, storedDataExists),
        ConsentKinds.AgentNames => AgentNamesV1(variant, storedDataExists),
        _ => throw new ArgumentOutOfRangeException(nameof(consentKind)),
    };

    private static ConsentText UsageHistoryV1(ConsentTextVariant variant, bool storedDataExists)
    {
        var nothingNew = storedDataExists
            ? "No new usage history is stored; only your answer is recorded."
            : "No usage history is stored; only your answer is recorded.";

        return new ConsentText(
            "Keep your usage history",
            "Numbers from your own Claude Code and Copilot CLI transcripts, for each session, transcript file, day and model: tokens by type, tool calls and failures, recorded hook runs and failures, how often skills and subagents ran, and whether a harness plugin was in use. "
                + "For Copilot CLI it also holds which models a session used. A session is stored with its id and a project as a code, not as its folder name or path. It never holds prompts, answers, file contents or paths. "
                + BeforeYouAgreed,
            "To show how your own usage changes over time on the Trends page, and how many runs and failures of the hooks in your setup were recorded each week. Session Insights does not use it to score or evaluate you.",
            Where(variant, "It is kept", "Session Insights sends it to nobody and shares it with nobody. Its makers do not receive it and have no online storage for it."),
            "The Trends page shows your figures per week. They stay there when Claude Code or Copilot CLI removes old transcripts.",
            NotGranted("The rest of the app works fully, and the Trends page shows no history. " + nothingNew, variant, storedDataExists),
            SwitchOff(variant, "history"),
            "Switching it off also withdraws your consent to keep the names of subagents, skills and plugins, and deletes those names.")
        {
            VersionLabel = "Version 1",
            Opening = "Session Insights asks for your permission to keep figures about your own usage. " + OwnChoice,
            HowLong = "There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.",
            MoreInformation =
            [
                new("Everything that is kept",
                    "For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), tool calls and failures, skill and subagent runs, hook runs and failures, and whether the harness plugin was in use. "
                        + "For each Copilot CLI session: which models it used, without figures. Technical fields keep a row from being counted twice, and say which format a row has and which key made the project's code. If you use Clear, the time of that Clear is kept. " + RecordIsKeptToo),
                new("What the Trends page shows",
                    "Tokens by type, models, sessions, tool calls and failures, recorded hook runs and failures, skills and subagents, and harness use. A hook is a command that Claude Code or Copilot CLI runs by itself at a set moment, because your setup or a plugin asks for it. "
                        + "A failed run is one that the CLI recorded as unsuccessful. For Claude Code that includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn. How often a hook blocked an action or stopped the turn is not kept as a separate figure."),
                new("The harness plugin",
                    "A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default."),
                .. CommonSections(
                    variant,
                    "figures",
                    "If you confirmed that session folders hold only your own sessions, it also says that you did, and when. While usage history is on, it holds for each folder that Session Insights asked about which CLI it belongs to, why it asked, and a code made from the folder's location, not the location itself. Switching usage history off deletes those details and the key that makes the codes. The record is deleted when you uninstall Session Insights.",
                    "The keys that make the codes are stored with the files, so whoever can read the files can check whether a code belongs to a folder they know."),
            ],
        };
    }

    private static ConsentText AgentNamesV1(ConsentTextVariant variant, bool storedDataExists)
    {
        return new ConsentText(
            "Keep the names of subagents, skills and plugins",
            "The names of the subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, with how often each was used, stored for each session, transcript file, day and model. "
                + "The names are stored exactly as written, including your own. A name that holds a personal or customer name is stored too, so do not use personal names, customer names or health, religious or similar terms in the names you choose. "
                + "Names already in your transcripts are stored too. "
                + (storedDataExists
                    ? "If one holds such a term, do not give this permission; if names are already kept, delete them in Settings. "
                    : "If one holds such a term, do not give this permission. Switching this off later deletes the names. ")
                + "Besides the names, no prompts, answers, file contents or paths are kept. "
                + BeforeYouAgreed,
            "To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.",
            Where(variant, "They are kept", "Session Insights sends these names to nobody and shares them with nobody. Its makers do not receive them and have no online storage for them."),
            "The Trends page can name the skills, subagents and plugins in your sessions.",
            NotGranted($"Only counts are stored, without names. No {(storedDataExists ? "new " : string.Empty)}names are stored.", variant, storedDataExists),
            SwitchOff(variant, "names"),
            "This works only while usage history is on. Switching usage history off also switches this off and deletes the names.")
        {
            VersionLabel = "Version 1",
            Opening = "Session Insights asks for your permission to keep the names of the subagents, skills and plugins you use. " + OwnChoice,
            HowLong = "There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.",
            MoreInformation =
            [
                new("Everything that is kept",
                    "The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Plugins are listed by name for Copilot CLI only. "
                        + "The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, \"unknown\" is stored. " + RecordIsKeptToo),
                .. CommonSections(variant, "names", "It is deleted when you uninstall Session Insights.", null),
            ],
        };
    }

    /// <summary>
    /// The "Where it is kept" sentences. The network and synchronised ones speak of the files, so they are the same for both kinds apart
    /// from the subject; <paramref name="stays"/> is what a folder on this computer says about sending.
    /// </summary>
    private static string Where(ConsentTextVariant variant, string subject, string stays) => $"{Location(variant, subject, stays)} {Readers(variant)}";

    /// <summary>Who can usually read the files; it is in the first layer.</summary>
    private static string Readers(ConsentTextVariant variant)
    {
        var readers = IsNetwork(variant)
            ? "The people who manage the computer or device that holds that folder, and its backup tools, can usually read the files."
            : "On a computer that your employer or someone else manages, administrators and backup tools can usually read the files.";

        return IsSynchronised(variant) ? readers + " Whoever can open or manage the sync account can usually read the copies there." : readers;
    }

    private static string Location(ConsentTextVariant variant, string subject, string stays)
    {
        var folder = IsDefault(variant) ? "in your own user folder." : "in the folder you configured.";

        if (IsNetwork(variant))
        {
            return $"{subject} {folder} That folder is a network location: Session Insights writes the files to the computer or device that holds it and sends them nowhere else."
                + " If another program, such as a sync client, copies files from that folder, they also go where that program sends them."
                + " The makers of Session Insights do not receive them and have no online storage for them.";
        }

        var local = $"{subject} on your computer, {folder} ";
        if (IsSynchronised(variant))
        {
            return local + "That folder looks synchronised. If a sync client manages it, that client copies the files in it to its cloud."
                + " Session Insights sends none of these files. Its makers do not receive them and have no online storage for them.";
        }

        return variant == ConsentTextVariant.ConfiguredFolder
            ? local + stays + " If another program copies or shares that folder, the files also go where that program sends them."
            : local + stays;
    }

    private static string NotGranted(string text, ConsentTextVariant variant, bool storedDataExists) => storedDataExists
        ? $"{text} What is already stored stays {Place(variant)} until you delete it in Settings."
        : text;

    private static string SwitchOff(ConsentTextVariant variant, string deleted) =>
        $"You can take back this permission at any time by switching it off in Settings. That deletes the stored {deleted} {Place(variant)} in one action."
        + " Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept."
        + $" Taking it back does not change what was done with the {(deleted == "history" ? "figures" : deleted)} before that.";

    /// <summary>
    /// The sections of the second layer that both kinds have. <paramref name="kept"/> names what is stored;
    /// <paramref name="recordStays"/> is what this kind says about the record of answers and how long it stays;
    /// <paramref name="keys"/> is what this kind says about the keys of its codes, or null when it stores none.
    /// </summary>
    private static IEnumerable<ConsentTextSection> CommonSections(ConsentTextVariant variant, string kept, string recordStays, string? keys)
    {
        var isDefault = IsDefault(variant);

        yield return new(
            "Which sessions are included",
            "If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again."
                + " Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.");

        var where = isDefault
            ? "The user folder is that of the Windows account that runs Session Insights."
            : "Session Insights uses the folder in its configuration.";
        if (variant == ConsentTextVariant.DefaultFolder)
        {
            where += " If another program copies files from that folder, they also go where that program sends them.";
        }

        yield return new("Where it is kept", where);

        var howLong = "Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.";
        if (!isDefault)
        {
            howLong += " Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.";
        }

        yield return new("How long it is kept", howLong);
        yield return new("Save a copy", "You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.");

        yield return new("Who can read the files", keys is null ? PlainText : $"{PlainText} {keys}");

        yield return new(
            "Use at work",
            "Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team."
                + " If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.");

        var stays = "Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. "
            + recordStays
            + " The list of the ids of the sessions that Session Insights started itself also stays"
            + (isDefault
                ? ", until you uninstall Session Insights."
                : ". Uninstalling Session Insights deletes both, unless it cannot reach the folder or delete a file.");

        yield return new("What stays after deleting", stays + " After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.");
        yield return new(
            "Why Session Insights asks",
            $"Session Insights keeps these {kept} only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.");
    }
}
