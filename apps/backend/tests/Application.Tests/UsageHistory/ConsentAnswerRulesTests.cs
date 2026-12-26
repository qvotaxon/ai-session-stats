using System;
using System.Collections.Generic;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.UsageHistory;

/// <summary>The parsing and refusal rules of the consent answer (#555), one row per case.</summary>
public sealed class ConsentAnswerRulesTests
{
    private static readonly ConsentCatalogue Catalogue = new(
        new Dictionary<string, int> { [ConsentKinds.UsageHistory] = 2, [ConsentKinds.AgentNames] = 1 },
        new Dictionary<(string, int), int> { [(ConsentKinds.UsageHistory, 2)] = 2 });

    private static AnswerConsentCommand Give => new(
        "usage-history", "give", 2, 1, "default-folder", "normal", "prompt", null);

    private static ParsedConsentAnswer Parse(AnswerConsentCommand command) => ConsentAnswerRules.Parse(command, Catalogue);

    private static OwnSessionsChoiceDto?[] Choice(string? source, string? kind) => [new OwnSessionsChoiceDto(source, kind)];

    [Fact]
    public void Parse_Give_ReadsEveryLabel()
    {
        var parsed = Parse(Give with
        {
            TextRevision = 2,
            TextVariant = "network-folder",
            TextForm = "stored-data",
            Surface = "settings",
            OwnSessions = Choice("copilot", "owner-unknown"),
        });

        parsed.Kind.ShouldBe(ConsentKinds.UsageHistory);
        parsed.Action.ShouldBe(ConsentAction.Give);
        parsed.Surface.ShouldBe(ConsentSurface.Settings);
        var shown = parsed.Shown.ShouldNotBeNull();
        (shown.Version, shown.Revision, shown.Variant, shown.Form, shown.Surface)
            .ShouldBe((2, 2, ConsentTextVariant.NetworkFolder, ConsentTextForm.StoredData, ConsentSurface.Settings));
        shown.Confirmation.ShouldNotBeNull().Kinds.ShouldBe([new ConfirmedKind(OwnSessionsSource.Copilot, OwnFolderResult.OwnerUnknown)]);
    }

    [Theory]
    [InlineData("other-owner", OwnFolderResult.OtherOwner)]
    [InlineData("owner-unknown", OwnFolderResult.OwnerUnknown)]
    [InlineData("not-local", OwnFolderResult.NotLocal)]
    [InlineData("not-fully-qualified", OwnFolderResult.NotFullyQualified)]
    public void Parse_RaisingKind_IsRead(string label, OwnFolderResult kind) =>
        Parse(Give with { OwnSessions = Choice("claude", label) }).Shown!.Confirmation!.Kinds
            .ShouldBe([new ConfirmedKind(OwnSessionsSource.Claude, kind)]);

    [Theory]
    [InlineData("claude", "own")]
    [InlineData("claude", "missing")]
    [InlineData("claude", "outside-profile")]
    [InlineData("claude", "Other-Owner")]
    [InlineData("claude", "something")]
    [InlineData("claude", null)]
    [InlineData("gemini", "other-owner")]
    [InlineData("Claude", "other-owner")]
    [InlineData(null, "other-owner")]
    public void Parse_UnknownSourceOrKindOrKindThatDoesNotRaise_IsRefused(string? source, string? kind)
    {
        Should.Throw<RequestValidationException>(() => Parse(Give with { OwnSessions = Choice(source, kind) }));
        Should.Throw<RequestValidationException>(() => Parse(Give with { Action = "decline", OwnSessions = Choice(source, kind) }));
    }

    [Fact]
    public void Parse_NullOwnSessionsEntry_IsRefused() =>
        Should.Throw<RequestValidationException>(() => Parse(Give with { OwnSessions = [null] }));

    public static TheoryData<string, AnswerConsentCommand> Invalid => new()
    {
        { "kind", Give with { Kind = null } },
        { "unknown kind", Give with { Kind = "something" } },
        { "prompt records", Give with { Kind = "prompt-records" } },
        { "action", Give with { Action = null } },
        { "unknown action", Give with { Action = "Give" } },
        { "surface", Give with { Surface = null } },
        { "unknown surface", Give with { Surface = "tray" } },
        { "withdraw surface", Give with { Action = "withdraw", Surface = null } },
        { "withdraw unknown kind", Give with { Action = "withdraw", Kind = "prompt-records" } },
        { "version", Give with { TextVersion = null } },
        { "revision", Give with { TextRevision = null } },
        { "revision zero", Give with { TextRevision = 0 } },
        { "revision too high", Give with { TextRevision = 3 } },
        { "decline revision too high", Give with { Action = "decline", TextRevision = 3 } },
        { "variant", Give with { TextVariant = null } },
        { "unknown variant", Give with { TextVariant = "DefaultFolder" } },
        { "decline unknown variant", Give with { Action = "decline", TextVariant = "other" } },
        { "form", Give with { TextForm = null } },
        { "unknown form", Give with { TextForm = "storeddata" } },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Parse_Invalid_IsRefused(string reason, AnswerConsentCommand command) =>
        Should.Throw<RequestValidationException>(() => Parse(command), reason);

    [Fact]
    public void Parse_Withdraw_NeverChecksTheTextFields()
    {
        var parsed = Parse(new AnswerConsentCommand(
            "agent-names", "withdraw", 99, -1, "nonsense", "nonsense", "settings", Choice("nonsense", "own")));

        parsed.Kind.ShouldBe(ConsentKinds.AgentNames);
        parsed.Action.ShouldBe(ConsentAction.Withdraw);
        parsed.Shown.ShouldBeNull();
    }

    private static string? Refusal(
        AnswerConsentCommand command,
        ConsentState state,
        ConsentTextVariant variantNow = ConsentTextVariant.DefaultFolder) =>
        Record.Exception(() => ConsentAnswerRules.EnsureAllowed(Parse(command), Catalogue, variantNow, state)) switch
        {
            null => null,
            ConflictException conflict => conflict.Code,
            var other => other.GetType().Name,
        };

    [Theory]
    [InlineData("give", 1, "default-folder", ConsentState.NotAsked, "text-outdated")]
    [InlineData("decline", 1, "default-folder", ConsentState.NotAsked, "text-outdated")]
    [InlineData("give", 3, "default-folder", ConsentState.NotAsked, "text-outdated")]
    [InlineData("give", 1, "network-folder", ConsentState.NotAsked, "text-outdated")]
    [InlineData("give", 2, "network-folder", ConsentState.NotAsked, "text-outdated")]
    [InlineData("decline", 2, "network-folder", ConsentState.NotAsked, null)]
    [InlineData("decline", 1, "default-folder", ConsentState.Given, "text-outdated")]
    [InlineData("decline", 2, "default-folder", ConsentState.Given, "already-given")]
    [InlineData("decline", 2, "default-folder", ConsentState.NewTextPending, null)]
    [InlineData("decline", 2, "default-folder", ConsentState.RecordMissing, null)]
    [InlineData("give", 2, "default-folder", ConsentState.Given, null)]
    public void EnsureAllowed_Row(string action, int version, string variant, ConsentState state, string? code) =>
        Refusal(Give with { Action = action, TextVersion = version, TextVariant = variant }, state).ShouldBe(code);

    [Fact]
    public void EnsureAllowed_OutdatedForm_IsNotRefused() =>
        Refusal(Give with { TextForm = "stored-data" }, ConsentState.NotAsked).ShouldBeNull();

    [Theory]
    [InlineData(ConsentState.Given)]
    [InlineData(ConsentState.NotAsked)]
    [InlineData(ConsentState.Withdrawn)]
    public void EnsureAllowed_Withdraw_IsNeverRefused(ConsentState state) =>
        Refusal(Give with { Action = "withdraw", TextVersion = 1 }, state, ConsentTextVariant.NetworkFolder).ShouldBeNull();

    public static TheoryData<ConsentChangeResult, string?> Results => new()
    {
        { ConsentChangeResult.Done, null },
        { ConsentChangeResult.NamesNeedHistory, "consent-required" },
        { ConsentChangeResult.UnknownKind, nameof(RequestValidationException) },
        { ConsentChangeResult.FolderNotRestricted, "folder-not-restricted" },
        { ConsentChangeResult.FileNotRestricted, "answer-not-saved" },
        { ConsentChangeResult.FolderConfirmationRequired, "folder-confirmation-required" },
        { ConsentChangeResult.FolderNotConfirmable, "folder-not-confirmable" },
    };

    [Theory]
    [MemberData(nameof(Results))]
    public void EnsureDone_MapsEveryResult(ConsentChangeResult result, string? expected)
    {
        var thrown = Record.Exception(() => ConsentAnswerRules.EnsureDone(result));

        (thrown is ConflictException conflict ? conflict.Code : thrown?.GetType().Name).ShouldBe(expected);
    }

    [Fact]
    public void EnsureDone_Results_AreAllInTheTable()
    {
        var rows = new HashSet<ConsentChangeResult>();
        foreach (var row in Results)
        {
            rows.Add(row.Data.Item1);
        }

        rows.ShouldBe(Enum.GetValues<ConsentChangeResult>(), ignoreOrder: true);
    }
}
