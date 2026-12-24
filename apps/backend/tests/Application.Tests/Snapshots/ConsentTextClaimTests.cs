using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Snapshots;

/// <summary>
/// One theory per claim of the version 1 consent texts (#634), over the kinds, variants and forms it affects. A claim of the prompt is
/// asserted on the part or on <see cref="ConsentText.Prompt"/>, never on <see cref="ConsentText.Full"/>, which also holds the second
/// layer: the claim could otherwise leave the prompt unnoticed.
/// </summary>
public sealed class ConsentTextClaimTests
{
    private const string History = ConsentKinds.UsageHistory;
    private const string Names = ConsentKinds.AgentNames;

    private const string Everything = "Everything that is kept";
    private const string TrendsShows = "What the Trends page shows";
    private const string HarnessPlugin = "The harness plugin";
    private const string WhichSessions = "Which sessions are included";
    private const string WhereKept = "Where it is kept";
    private const string HowLongKept = "How long it is kept";
    private const string SaveCopy = "Save a copy";
    private const string WhoReads = "Who can read the files";
    private const string UseAtWork = "Use at work";
    private const string WhatStays = "What stays after deleting";
    private const string WhyAsks = "Why Session Insights asks";

    public static TheoryData<string, ConsentTextVariant, ConsentTextForm> EveryText() => Texts(History, Names);

    public static TheoryData<string, ConsentTextVariant, ConsentTextForm> HistoryTexts() => Texts(History);

    public static TheoryData<string, ConsentTextVariant, ConsentTextForm> NameTexts() => Texts(Names);

    private static TheoryData<string, ConsentTextVariant, ConsentTextForm> Texts(params string[] kinds)
    {
        var data = new TheoryData<string, ConsentTextVariant, ConsentTextForm>();
        foreach (var kind in kinds)
        {
            foreach (var variant in Enum.GetValues<ConsentTextVariant>())
            {
                foreach (var form in Enum.GetValues<ConsentTextForm>())
                {
                    data.Add(kind, variant, form);
                }
            }
        }

        return data;
    }

    private static ConsentText Text(string kind, ConsentTextVariant variant, ConsentTextForm form) =>
        ConsentTexts.Get(kind, 1, 1, variant, form).ShouldNotBeNull();

    /// <summary>The text of a section of the second layer, or empty, so that a missing section fails on the claim itself.</summary>
    private static string Section(ConsentText text, string heading) =>
        text.MoreInformation.SingleOrDefault(section => section.Heading == heading)?.Text ?? string.Empty;

    private static void Says(string part, string sentence, bool expected = true) =>
        part.Contains(sentence, StringComparison.Ordinal)
            .ShouldBe(expected, $"{(expected ? "missing" : "must not appear")}: '{sentence}' in: '{part}'");

    private static bool IsNetwork(ConsentTextVariant variant) =>
        variant is ConsentTextVariant.NetworkFolder or ConsentTextVariant.NetworkDefaultFolder;

    private static bool IsSynchronised(ConsentTextVariant variant) =>
        variant is ConsentTextVariant.SynchronisedFolder or ConsentTextVariant.SynchronisedDefaultFolder;

    private static bool IsDefault(ConsentTextVariant variant) => variant is ConsentTextVariant.DefaultFolder
        or ConsentTextVariant.SynchronisedDefaultFolder or ConsentTextVariant.NetworkDefaultFolder;

    private static string Place(ConsentTextVariant variant) => IsNetwork(variant) ? "in that folder" : "on your computer";

    [Theory]
    [MemberData(nameof(EveryText))]
    public void Prompt_SaysWhoCanReadTheFiles_AndThatTakingBackChangesNothingEarlier(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);

        Says(text.Where, "If your employer or someone else manages your computer, administrators and backup tools can usually read the files.", !IsNetwork(variant));
        Says(text.Where, "The people who manage that computer or device, and its backup tools, can usually read the files.", IsNetwork(variant));
        Says(text.Where, "Whoever can open or manage the sync account can usually read the copies there.", IsSynchronised(variant));
        Says(text.SwitchOff, $"Taking back your permission does not change what was done with the {(kind == History ? "figures" : "names")} before that.");
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void EveryText_OpensWithOneStrongParagraph_ThatSaysWhereTheDataIsKeptAndWhenItLeaves(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);
        var subject = kind == History ? "your usage history is" : "these names are";
        var handed = kind == History ? "your prompts included" : "which includes your prompts and can include these names";
        var kept = IsNetwork(variant)
            ? "kept in files in a folder on a network location. Session Insights itself never sends your sessions anywhere, and sends these files nowhere else."
            : IsSynchronised(variant)
                ? "kept in local files on your computer, in a folder that looks synchronised. If a sync client manages it, that client copies these files to its cloud. Session Insights itself never sends your sessions or these files anywhere."
                : "kept in local files on your computer. Session Insights itself never sends your sessions or these files anywhere.";

        var first = text.Parts[0];

        first.Label.ShouldBeNull();
        first.Text.ShouldBe(
            $"If you say yes, {subject} {kept} It hands session data, {handed}, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.");
        text.Parts.Where(part => part.Strong).ShouldBe([first]);
        Says(text.Prompt, $"Version 1\n\n{first.Text}\n\nSession Insights asks for your permission");
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void MoreInformation_SaysOneFileAndWhereTheKeysAre(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);

        Says(Section(text, SaveCopy), "You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings.");
        Says(
            Section(text, WhoReads),
            "The keys that make the codes are stored with the files, so whoever can read the files can check whether a code belongs to a folder they know.",
            kind == History);
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void MoreInformation_SaysUseAtWorkIsTheEmployersOwnProcessing(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var atWork = Section(Text(kind, variant, form), UseAtWork);

        Says(atWork, "Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team.");
        Says(atWork, "If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.");
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void MoreInformation_SaysTheOwnSessionIdsStay_AndWhatUninstallingDoesToThem(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var stays = Section(Text(kind, variant, form), WhatStays);
        const string Listed = "The list of the ids of the sessions that Session Insights started itself also stays";

        Says(stays, Listed + ", until you uninstall Session Insights.", IsDefault(variant));
        Says(stays, Listed + ". Uninstalling Session Insights deletes both, unless it cannot reach the folder or delete a file.", !IsDefault(variant));
    }

    [Theory]
    [MemberData(nameof(NameTexts))]
    public void AgentNames_AsksOnlyForWhatIsStored_AndSaysEarlierNamesAreStoredToo(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);

        text.Title.ShouldBe("Keep the names of subagents, skills and plugins");
        Says(text.Opening, "Session Insights asks for your permission to keep the names of the subagents, skills and plugins you use.");
        Says(text.Covers, "The names of the subagents, skills and plugins that appear");
        Says(text.Covers, "Names already in your transcripts are kept too.");
        Says(text.Covers, "Names already in your transcripts are kept too. If one holds such a term, it is better to say no.", form == ConsentTextForm.Normal);
        Says(
            text.Covers,
            "Names already in your transcripts are kept too. If one holds such a term, it is better to say no; if names are already kept, delete them in Settings.",
            form == ConsentTextForm.StoredData);
        Says(text.Covers, "Switching this off later deletes the names.", form == ConsentTextForm.Normal);
        Says(text.Covers, "If not, say no. Do not use", form == ConsentTextForm.Normal);
        Says(text.Covers, "If not, say no; if names are already kept, delete them in Settings.", form == ConsentTextForm.StoredData);
        Says(text.ConsequenceOfNotGranting, "Only counts are kept, without names.");
        Says(text.ConsequenceOfNotGranting, "No new names are kept.", form == ConsentTextForm.StoredData);
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void EveryText_ShowsItsVersion(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);
        var entry = ConsentTexts.History.Single(entry => entry.Kind == kind && entry.Version == 1);

        text.VersionLabel.ShouldBe($"Version {entry.Version}");
        Says(text.Prompt, "\n\nVersion 1\n\n");
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void EveryText_OpensAsAPermissionRequest(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var opening = Text(kind, variant, form).Opening;

        Says(opening, "Session Insights asks for your permission to keep figures about your own usage.", kind == History);
        Says(opening, "Session Insights asks for your permission to keep the names of the subagents, skills and plugins you use.", kind == Names);
        Says(opening, "This is your own choice.");
        Says(opening, "For use at work, see \"Using Session Insights at work\" in the user guide.", false);
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void EveryText_SaysEarlierSessionsAreIncluded(string kind, ConsentTextVariant variant, ConsentTextForm form) =>
        Says(Text(kind, variant, form).Covers, "Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them.");

    [Theory]
    [MemberData(nameof(EveryText))]
    public void EveryPrompt_PointsToTheClearRule_AndMoreInformationHoldsIt(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);

        Says(text.Prompt, "If you used Clear before, More information says what is included.");
        Says(
            Section(text, WhichSessions),
            "If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again.");
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void EveryText_SaysBothConsequences(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);
        var granting = text.ConsequenceOfGranting;
        var not = text.ConsequenceOfNotGranting;
        var history = kind == History;

        Says(granting, "The Trends page shows your figures per week, also after Claude Code or Copilot CLI removes old transcripts.", history);
        Says(granting, "The Trends page can show the names of the skills, subagents and plugins in your sessions.", !history);
        Says(not, "The Trends page shows no history. The rest of the app works fully.", history);
        Says(not, "No usage history is kept, only your answer.", history && form == ConsentTextForm.Normal);
        Says(not, "No new usage history is kept, only your answer.", history && form == ConsentTextForm.StoredData);
        Says(not, "Only counts are kept, without names.", !history);
        Says(not, "No new names are kept.", !history && form == ConsentTextForm.StoredData);
        Says(not, "What is already stored stays", form == ConsentTextForm.StoredData);
    }

    [Theory]
    [MemberData(nameof(HistoryTexts))]
    public void UsageHistory_SwitchingOffTakesTheNamesToo(string kind, ConsentTextVariant variant, ConsentTextForm form) =>
        Says(
            Text(kind, variant, form).Extra ?? string.Empty,
            "Switching it off also takes back your permission to keep the names of subagents, skills and plugins, and deletes those names.");

    [Theory]
    [MemberData(nameof(EveryText))]
    public void MoreInformation_HasTheSectionsOfItsKind(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var sections = Text(kind, variant, form).MoreInformation;
        string[] expected = kind == History
            ? [Everything, TrendsShows, HarnessPlugin, WhichSessions, WhereKept, HowLongKept, SaveCopy, WhoReads, UseAtWork, WhatStays, WhyAsks]
            : [Everything, WhichSessions, WhereKept, HowLongKept, SaveCopy, WhoReads, UseAtWork, WhatStays, WhyAsks];

        sections.Select(section => section.Heading).ShouldBe(expected);
        sections.ShouldAllBe(section => !string.IsNullOrWhiteSpace(section.Text));
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void MoreInformation_SaysOwnReportSessionsAreLeftOut(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var sessions = Section(Text(kind, variant, form), WhichSessions);

        Says(sessions, "Sessions that Session Insights itself starts to make a report or an analysis are not included.");
        Says(sessions, "If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays.");
        Says(sessions, "One whose transcript was gone before Session Insights could remove it can stay too.");
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void MoreInformation_NamesTheRecordOfAnswers(string kind, ConsentTextVariant variant, ConsentTextForm form) =>
        Section(Text(kind, variant, form), Everything)
            .ShouldEndWith("A record of your answers is kept too; \"What stays after deleting\" says what it holds.", Case.Sensitive);

    [Theory]
    [MemberData(nameof(NameTexts))]
    public void AgentNames_ListsEveryNameField(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var phrases = new Dictionary<string, string>
        {
            [nameof(NameRecord.ContributionId)] = "linked to the figures of that session, transcript file, day and model",
            [nameof(NameRecord.Kind)] = "whether it is a skill, a subagent or a plugin",
            [nameof(NameRecord.Name)] = ", the name, and how often",
            [nameof(NameRecord.Count)] = "how often it was used",
        };

        // A new stored field needs a text decision: it fails here until it has a phrase.
        typeof(NameRecord).GetProperties().Select(property => property.Name).Order().ShouldBe(phrases.Keys.Order());
        var listed = Section(Text(kind, variant, form), Everything);
        foreach (var phrase in phrases.Values)
        {
            Says(listed, phrase);
        }
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void EveryText_SaysMakersAndNoOnlineStorage(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var where = Text(kind, variant, form).Where;
        var local = !IsNetwork(variant) && !IsSynchronised(variant);

        Says(where, "Its makers do not receive them and have no online storage for them.", local);
        Says(where, "The makers of Session Insights do not receive the files and have no online storage for them.", !local);
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void Sending_NamesTheRightDataPerVariant(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);
        var local = !IsNetwork(variant) && !IsSynchronised(variant);

        text.Where.ShouldStartWith(IsDefault(variant) ? "In your own user folder." : "In the folder you configured.", Case.Sensitive);
        Says(text.Where, "Session Insights shares the files with nobody.", local);
        Says(text.Where, "Session Insights writes the files to the computer or device that holds that folder.", IsNetwork(variant));
        Says(text.Lead, "Session Insights itself never sends your sessions or these files anywhere.", !IsNetwork(variant));
        Says(text.Lead, "Session Insights itself never sends your sessions anywhere, and sends these files nowhere else.", IsNetwork(variant));
        Says(text.Full, "to nobody", expected: false);
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void ConfiguredFolder_SaysAnotherProgramCanCopyIt(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);

        Says(
            text.Where,
            "If another program copies or shares that folder, the files also go where that program sends them.",
            variant == ConsentTextVariant.ConfiguredFolder);
        Says(
            text.Where,
            "If another program, such as a sync client, copies files from that folder, they also go where that program sends them.",
            IsNetwork(variant));
        Says(
            Section(text, WhereKept),
            "If another program copies files from that folder, they also go where that program sends them.",
            variant == ConsentTextVariant.DefaultFolder);
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void SynchronisedFolder_IsConditional(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);

        Says(text.Lead, "in a folder that looks synchronised. If a sync client manages it, that client copies these files to its cloud.", IsSynchronised(variant));
        Says(text.Full, "the sync client you use", expected: false);
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void EveryText_SaysWhatIsNeverKept(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var covers = Text(kind, variant, form).Covers;

        Says(covers, "The usage history never holds prompts, answers, file contents or paths.", kind == History);
        Says(covers, "Besides the names, no prompts, answers, file contents or paths are kept.", kind == Names);
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void EveryText_SaysHowLong(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);
        var until = kind == History
            ? "It is kept until you clear it, switch this off or uninstall Session Insights."
            : "The names are kept until you clear your usage history, switch this off or uninstall Session Insights.";

        text.HowLong.ShouldBe("There is no time limit. " + until);
        Says(text.Prompt, "How long it is kept: There is no time limit.");
        var more = Section(text, HowLongKept);
        Says(more, "Nothing is deleted because of its age.");
        Says(
            more,
            "Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.",
            !IsDefault(variant));
        Says(text.Full, "does not delete the files in the folder", expected: false);
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void EveryText_SaysPermissionCanBeTakenBackAtAnyTime(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var off = Text(kind, variant, form).SwitchOff;
        var deleted = kind == History ? "history" : "names";

        Says(off, "You can change your mind at any time: switch it off in Settings.");
        Says(off, $"That takes back your permission and deletes the stored {deleted} {Place(variant)} in one step.");
        Says(off, "A record of your answers is kept.");
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void EveryText_SaysWhatDeletingLeaves(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);
        var stays = Section(text, WhatStays);

        Says(text.SwitchOff, "It does not delete copies you saved, backups, or copies that another program or a sync client made.");
        Says(stays, "Copies you saved, backups, and copies that another program or a sync client made.");
        Says(stays, "what you answered, when, on which screen and which text you saw");
        Says(stays, "It is deleted when you uninstall Session Insights.", kind == Names);
        Says(
            stays,
            "If you confirmed that session folders hold only your own sessions, it also says that you did, and when. While usage history is on, it holds for each folder that Session Insights asked about which CLI it belongs to, why it asked, and a code made from the folder's location, not the location itself. Switching usage history off deletes those details and the key that makes the codes. The record is deleted when you uninstall Session Insights.",
            kind == History);
        Says(stays, "The key that makes those codes stays too.", expected: false);
        Says(stays, "code made from", kind == History);
        Says(stays, "After a Clear, the time of that Clear stays");
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void StoredDataForm_SaysWhereAndHowToDelete(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var not = Text(kind, variant, form).ConsequenceOfNotGranting;
        var stored = form == ConsentTextForm.StoredData;

        Says(not, $"What is already stored stays {Place(variant)} until you delete it in Settings.", stored);
        Says(not, "until you delete it in Settings", stored);
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void EveryText_DoesNotScoreOrEvaluate(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var used = Text(kind, variant, form).UsedFor;

        Says(used, "Session Insights does not use it to score or evaluate you.", kind == History);
        Says(used, "Session Insights does not use the names to score or evaluate you.", kind == Names);
    }

    [Theory]
    [MemberData(nameof(HistoryTexts))]
    public void UsageHistory_SaysWhatTheTrendsPageShowsAndWhatItIsFor(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);
        var shows = Section(text, TrendsShows);

        Says(text.UsedFor, "To show on the Trends page how your own usage changes over time, and how many hook runs and failures in your setup were recorded each week.");
        Says(shows, "Tokens by type, models, sessions, tool calls and failures, recorded hook runs and failures, skills and subagents, and harness use.");
        Says(shows, "A hook is a command that Claude Code or Copilot CLI runs by itself at a set moment, because your setup or a plugin asks for it.");
        Says(shows, "A failed run is one that the CLI recorded as unsuccessful.");
        Says(shows, "For Claude Code that includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn.");
        Says(shows, "How often a hook blocked an action or stopped the turn is not kept as a separate figure.");
        Says(text.Full, "The other figures are kept too.", expected: false);
        Says(text.Full, "does not show every figure that is kept", expected: false);
    }

    [Theory]
    [MemberData(nameof(HistoryTexts))]
    public void UsageHistory_ListsEveryStoredField(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        // IsSessionTotal and FileKey are not written to a file: the first follows from the total's kind, the second stops double counting.
        const string CountedOnce = "Technical fields keep a row from being counted twice";
        const string Totals = "For each Copilot CLI session: which models it used, without figures.";
        var phrases = new Dictionary<string, string>
        {
            [nameof(ContributionRecord.ContributionId)] = CountedOnce,
            [nameof(ContributionRecord.Source)] = "day and model: the CLI,",
            [nameof(ContributionRecord.SessionId)] = "the session id",
            [nameof(ContributionRecord.Day)] = ", the day,",
            [nameof(ContributionRecord.Model)] = "the model name",
            [nameof(ContributionRecord.SessionTotalKind)] = Totals,
            [nameof(ContributionRecord.IsSessionTotal)] = Totals,
            [nameof(ContributionRecord.FileKey)] = CountedOnce,
            [nameof(ContributionRecord.InputTokens)] = "input",
            [nameof(ContributionRecord.OutputTokens)] = "output",
            [nameof(ContributionRecord.CacheReadTokens)] = "cache read",
            [nameof(ContributionRecord.CacheWriteTokens)] = "cache write",
            [nameof(ContributionRecord.ReasoningTokens)] = "reasoning",
            [nameof(ContributionRecord.ToolCalls)] = "tool calls",
            [nameof(ContributionRecord.ToolFailures)] = "tool calls and failures",
            [nameof(ContributionRecord.SkillInvocations)] = "skill and subagent runs",
            [nameof(ContributionRecord.SubagentInvocations)] = "skill and subagent runs",
            [nameof(ContributionRecord.Hooks)] = "hook runs",
            [nameof(ContributionRecord.HookFailures)] = "hook runs and failures",
            [nameof(ContributionRecord.ProjectHash)] = "the project as a code, the day",
            [nameof(ContributionRecord.SaltId)] = "which key made the project's code",
            [nameof(ContributionRecord.HarnessUsed)] = "whether the harness plugin was in use",
            [nameof(ContributionRecord.SchemaVersion)] = "which format a row has",
        };

        // The read kind is an input of the store's write only (#728). It needs no phrase only as long as it is not written to a file.
        const string InMemoryOnly = nameof(ContributionRecord.ReadKind);
        typeof(ContributionRecord).GetProperty(InMemoryOnly).ShouldNotBeNull().GetCustomAttribute<JsonIgnoreAttribute>().ShouldNotBeNull();

        // A new stored field needs a text decision: it fails here until it has a phrase.
        typeof(ContributionRecord).GetProperties().Select(property => property.Name).Where(name => name != InMemoryOnly).Order()
            .ShouldBe(phrases.Keys.Order());
        var listed = Section(Text(kind, variant, form), Everything);
        foreach (var phrase in phrases.Values.Distinct())
        {
            Says(listed, phrase);
        }
    }

    [Theory]
    [MemberData(nameof(HistoryTexts))]
    public void UsageHistory_CoversHooksModelsAndTheProjectCode(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var covers = Text(kind, variant, form).Covers;

        Says(covers, "tokens by type, tool calls and failures, recorded hook runs and failures,");
        Says(covers, " how often skills and subagents ran, and whether a harness plugin was in use.");
        Says(covers, "For Copilot CLI, also which models a session used.");
        Says(covers, "A session is kept with its id. Its project is kept as a code, not as a folder name or path.");
        SaysNothingDropped(covers);
    }

    [Theory]
    [MemberData(nameof(HistoryTexts))]
    public void UsageHistory_ListsHooksModelsAndTheTimeOfAClear(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var listed = Section(Text(kind, variant, form), Everything);

        Says(listed, "tool calls and failures, skill and subagent runs, hook runs and failures, and whether the harness plugin was in use.");
        Says(listed, "For each Copilot CLI session: which models it used, without figures.");
        Says(listed, "Technical fields keep a row from being counted twice, and say which format a row has and which key made the project's code.");
        Says(listed, "If you use Clear, the time of that Clear is kept.");
        SaysNothingDropped(listed);
    }

    /// <summary>The figures that are no longer stored (#728) are not claimed; no block figure is stored either.</summary>
    private static void SaysNothingDropped(string part)
    {
        foreach (var dropped in new[] { "turns", "denial", "premium requests", "usage units", "cost", "version of the CLI", "and its version", "read completely", "block" })
        {
            Says(part, dropped, expected: false);
        }
    }

    [Theory]
    [MemberData(nameof(HistoryTexts))]
    public void UsageHistory_NamesTheDefaultHarnessPlugin(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var plugin = Section(Text(kind, variant, form), HarnessPlugin);

        Says(plugin, "A plugin that adds instructions and checks to Claude Code or Copilot CLI.");
        Says(plugin, "Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.");
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void EveryText_SaysFiguresCanChangeAndTheProjectKeyStays(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);

        Says(Section(text, HowLongKept), "Figures can change when Session Insights reads a transcript again.");
        Says(
            Section(text, WhatStays),
            "After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.");
    }

    [Theory]
    [MemberData(nameof(NameTexts))]
    public void AgentNames_SaysWhatTheNamesAreUsedForAndWhatTheyCanHold(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);

        Says(text.UsedFor, "To show on the Trends page which skills, subagents and plugins you use.");
        Says(
            Section(text, Everything),
            "The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it.");
    }

    [Theory]
    [MemberData(nameof(HistoryTexts))]
    public void UsageHistory_ClaimsNoDollars(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var full = Text(kind, variant, form).Full.ToLowerInvariant();

        full.ShouldNotContain("dollar");
        full.ShouldNotContain("estimated");
    }

    [Theory]
    [MemberData(nameof(NameTexts))]
    public void AgentNames_SaysSubagentsOwnNamesAndAdvice(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);
        var listed = Section(text, Everything);

        Says(text.Covers, "The names of the subagents, skills and plugins");
        Says(text.Covers, "Names are kept exactly as written, including names you made up yourself.");
        Says(
            text.Covers,
            "A name that holds a person's or a customer's name is kept too. Think about whether you want that, and whether your employer is fine with it.");
        Says(text.Covers, "Do not use health, religious or similar terms in the names you choose.");
        Says(listed, "Agents are named only as subagents in this version.", false);
        Says(listed, "Plugins are listed by name for Copilot CLI only.");
        Says(listed, "When a CLI records no name, \"unknown\" is stored.");
    }

    [Theory]
    [MemberData(nameof(NameTexts))]
    public void AgentNames_DependsOnUsageHistory(string kind, ConsentTextVariant variant, ConsentTextForm form) =>
        Says(
            Text(kind, variant, form).Extra ?? string.Empty,
            "This works only while usage history is on. Switching usage history off also switches this off and deletes the names.");

    [Theory]
    [MemberData(nameof(EveryText))]
    public void MoreInformation_SaysCopyReadersAndConsent(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);
        var kept = kind == History ? "figures" : "names";
        var copy = Section(text, SaveCopy);
        var readers = Section(text, WhoReads);
        var why = Section(text, WhyAsks);

        Says(copy, "You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings.");
        Says(copy, "Session Insights does not delete that copy.");
        Says(readers, "The files are plain readable text.");
        Says(text.Where, "If your employer or someone else manages your computer, administrators and backup tools can usually read the files.", !IsNetwork(variant));
        Says(text.Where, "Whoever can open or manage the sync account can usually read the copies there.", IsSynchronised(variant));
        Says(text.Where, "The people who manage that computer or device, and its backup tools, can usually read the files.", IsNetwork(variant));
        Says(
            readers,
            "The keys that make the codes are stored with the files, so whoever can read the files can check whether a code belongs to a folder they know.",
            kind == History);
        Says(why, $"Session Insights keeps these {kept} only after you give your permission.");
        Says(why, "That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.");
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void DefaultFolder_SaysWhoseUserFolder(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var where = Section(Text(kind, variant, form), WhereKept);

        Says(where, "The user folder is that of the Windows account that runs Session Insights.", IsDefault(variant));
        Says(where, "Session Insights uses the folder in its configuration.", !IsDefault(variant));
    }

    /// <summary>The 8 network texts claim no local place; the other 16 are the controls that the matched words are the ones in use.</summary>
    [Theory]
    [MemberData(nameof(EveryText))]
    public void NetworkTexts_ClaimNoLocalPlace(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);
        if (!IsNetwork(variant))
        {
            Says(text.Prompt, "on your computer");
            return;
        }

        foreach (var claim in new[] { "on your computer", "on this computer", "not sent anywhere", "not shared", "to nobody", "sends your sessions or these files anywhere" })
        {
            text.Full.ShouldNotContain(claim);
        }
    }

    /// <summary>The forbidden words of the reviews that the given text holds, as whole words. "how often" is the one allowed use of "often".</summary>
    internal static List<string> ForbiddenIn(string text)
    {
        string[] forbidden =
        [
            "encrypted", "secure", "offline", "never connects", "only you can read", "anonymous", "anonymised", "salt", "watermark",
            "project key", "text version", "consent kind", "held sessions", "may", "might", "some", "often", "possible", "for example",
            "risk", "recommended", "start fresh", "object", "restriction", "compliant", "lawful", "sufficient",
        ];
        var searched = text.Replace("how often", string.Empty, StringComparison.OrdinalIgnoreCase);

        return
        [
            .. forbidden.Where(word => Regex.IsMatch(searched, $@"\b{Regex.Escape(word)}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
        ];
    }

    [Theory]
    [MemberData(nameof(EveryText))]
    public void NoText_HoldsAForbiddenWord(string kind, ConsentTextVariant variant, ConsentTextForm form) =>
        ForbiddenIn(Text(kind, variant, form).Full).ShouldBeEmpty();

    [Theory]
    [MemberData(nameof(EveryText))]
    public void Full_IsPromptThenMoreInformation(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var text = Text(kind, variant, form);

        text.MoreInformation.ShouldNotBeEmpty();
        text.Full.ShouldBe(string.Join(
            "\n\n",
            [text.Prompt, "More information", .. text.MoreInformation.Select(section => $"{section.Heading}: {section.Text}")]));
    }
}