using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The service records the text a screen showed, and refuses a text the catalogue does not know (#615, A3).</summary>
public sealed class ConsentServiceShownTextTests
{
    private const string History = ConsentKinds.UsageHistory;
    private const string Names = ConsentKinds.AgentNames;
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static ConsentShown Shown(
        int version = 1,
        int revision = 1,
        ConsentTextVariant variant = ConsentTextVariant.DefaultFolder,
        ConsentTextForm form = ConsentTextForm.Normal,
        ConsentSurface surface = ConsentSurface.Prompt) => new(version, revision, variant, form, surface);

    private static JsonObject Last(ConsentFixture f, string kind) =>
        JsonNode.Parse(f.ReadConsents())!["kinds"]![kind]!["answers"]!.AsArray().Last()!.AsObject();

    private static void NothingWritten(ConsentFixture f) => f.Fs.File.Exists(f.ConsentsPath).ShouldBeFalse();

    [Fact]
    public async Task ConsentStore_AnswerRecordsRevisionTextVariantAndSurface()
    {
        var f = new ConsentFixture();
        (await f.Service.GiveAsync(History, Shown(1, 1, ConsentTextVariant.SynchronisedFolder, ConsentTextForm.StoredData, ConsentSurface.Settings), Ct)).ShouldBeDone();

        var answer = Last(f, History);
        answer["textVersion"]!.GetValue<int>().ShouldBe(1);
        answer["revision"]!.GetValue<int>().ShouldBe(1);
        answer["textVariant"]!.GetValue<string>().ShouldBe("synchronised-folder");
        answer["form"]!.GetValue<string>().ShouldBe("stored-data");
        answer["surface"]!.GetValue<string>().ShouldBe("settings");
    }

    [Fact]
    public async Task ConsentStore_DeclineRecordsShownText()
    {
        var f = new ConsentFixture();
        (await f.Service.DeclineAsync(History, Shown(variant: ConsentTextVariant.ConfiguredFolder), Ct)).ShouldBeDone();

        var answer = Last(f, History);
        answer["action"]!.GetValue<string>().ShouldBe("decline");
        answer["textVariant"]!.GetValue<string>().ShouldBe("configured-folder");
        answer["surface"]!.GetValue<string>().ShouldBe("prompt");
    }

    [Fact]
    public async Task ConsentStore_WithdrawRecordsSurfaceAndCurrentRevisionNoVariant()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        f.Revisions[(History, 1)] = 2;
        (await f.Service.WithdrawAsync(History, ConsentSurface.Settings, Ct)).ShouldBeDone();

        var answer = Last(f, History);
        answer["action"]!.GetValue<string>().ShouldBe("withdraw");
        answer["revision"]!.GetValue<int>().ShouldBe(2);
        answer["surface"]!.GetValue<string>().ShouldBe("settings");
        answer.ContainsKey("textVariant").ShouldBeFalse();
        answer.ContainsKey("form").ShouldBeFalse();
    }

    [Fact]
    public async Task ConsentStore_WithdrawHistoryCascade_NamesAnswerTakesSameSurface()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        (await f.Service.WithdrawAsync(History, ConsentSurface.Settings, Ct)).ShouldBeDone();

        var names = Last(f, Names);
        names["action"]!.GetValue<string>().ShouldBe("withdraw");
        names["surface"]!.GetValue<string>().ShouldBe("settings");
        names["revision"]!.GetValue<int>().ShouldBe(1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(-1)]
    public async Task ConsentStore_UnknownRevision_ThrowsAndRecordsNothing(int revision)
    {
        var f = new ConsentFixture();
        await Should.ThrowAsync<ArgumentOutOfRangeException>(async () => await f.Service.GiveAsync(History, Shown(revision: revision), Ct));
        await Should.ThrowAsync<ArgumentOutOfRangeException>(async () => await f.Service.DeclineAsync(History, Shown(revision: revision), Ct));
        NothingWritten(f);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task ConsentStore_VersionNotCurrent_ThrowsAndRecordsNothing(int version)
    {
        var f = new ConsentFixture();
        await Should.ThrowAsync<ArgumentOutOfRangeException>(async () => await f.Service.GiveAsync(History, Shown(version: version), Ct));
        NothingWritten(f);
    }

    [Fact]
    public async Task ConsentStore_StaleVersionAfterBump_ThrowsAndRecordsNothing()
    {
        var f = new ConsentFixture();
        f.Versions[History] = 2;
        await Should.ThrowAsync<ArgumentOutOfRangeException>(async () => await f.Service.DeclineAsync(History, Shown(version: 1), Ct));
        NothingWritten(f);
    }

    [Fact]
    public async Task ConsentStore_VersionBumpThenDecline_ThroughExtension_Records()
    {
        var f = new ConsentFixture();
        f.Versions[History] = 2;
        (await f.Service.DeclineAsync(History, Ct)).ShouldBeDone();

        var answer = Last(f, History);
        answer["textVersion"]!.GetValue<int>().ShouldBe(2);
        answer["revision"]!.GetValue<int>().ShouldBe(1);
    }

    [Fact]
    public async Task ConsentStore_EditorialRevision_StateStaysGiven()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        f.Revisions[(History, 1)] = 2;
        f.Service.StateOf(History).ShouldBe(ConsentState.Given);

        // A screen that still shows r1 records r1, which is what the user saw; a screen with r2 records r2.
        (await f.Service.GiveAsync(History, Shown(revision: 1), Ct)).ShouldBeDone();
        Last(f, History)["revision"]!.GetValue<int>().ShouldBe(1);
        (await f.Service.GiveAsync(History, Shown(revision: 2), Ct)).ShouldBeDone();
        Last(f, History)["revision"]!.GetValue<int>().ShouldBe(2);
        f.Service.StateOf(History).ShouldBe(ConsentState.Given);
    }

    public static TheoryData<string, string> UndefinedValues() => new()
    {
        { History, "variant" },
        { History, "form" },
        { History, "surface" },
        { Names, "variant" },
        { Names, "form" },
        { Names, "surface" },
    };

    private static ConsentShown WithUndefined(string which) => which switch
    {
        "variant" => Shown(variant: (ConsentTextVariant)99),
        "form" => Shown(form: (ConsentTextForm)99),
        _ => Shown(surface: (ConsentSurface)99),
    };

    [Theory]
    [MemberData(nameof(UndefinedValues))]
    public async Task ConsentStore_UndefinedEnumValue_ThrowsAndWritesNothing(string kind, string which)
    {
        var f = new ConsentFixture();
        var shown = WithUndefined(which);
        await Should.ThrowAsync<ArgumentOutOfRangeException>(async () => await f.Service.GiveAsync(kind, shown, Ct));
        await Should.ThrowAsync<ArgumentOutOfRangeException>(async () => await f.Service.DeclineAsync(kind, shown, Ct));
        f.AllFiles().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(History)]
    [InlineData(Names)]
    public async Task ConsentStore_UndefinedWithdrawSurface_ThrowsAndWritesNothingMore(string kind)
    {
        var f = new ConsentFixture();
        await Should.ThrowAsync<ArgumentOutOfRangeException>(async () => await f.Service.WithdrawAsync(kind, (ConsentSurface)99, Ct));
        f.AllFiles().ShouldBeEmpty();
    }

    public static TheoryData<string, ConsentTextVariant, ConsentTextForm> EveryShownText()
    {
        var data = new TheoryData<string, ConsentTextVariant, ConsentTextForm>();
        foreach (var kind in new[] { History, Names })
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

    /// <summary>The text that a stored answer names, found from nothing but the stored fields; a label that two values share finds no one text.</summary>
    private static string TextNamedBy(string kind, ConsentAnswer answer)
    {
        var variant = Enum.GetValues<ConsentTextVariant>().Single(value => ConsentLabels.Of(value) == answer.TextVariant);
        var form = Enum.GetValues<ConsentTextForm>().Single(value => ConsentLabels.Of(value) == answer.Form);
        return ConsentTexts.Get(kind, answer.TextVersion, answer.Revision!.Value, variant, form)!.Full;
    }

    [Theory]
    [MemberData(nameof(EveryShownText))]
    public async Task ConsentStore_EveryVariantAndForm_StoredAnswerResolvesToTheShownText(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var f = new ConsentFixture();
        if (kind == Names)
        {
            await f.GiveHistoryAsync();
        }

        var shownText = ConsentTexts.Get(kind, 1, 1, variant, form)!.Full;
        (await f.Service.GiveAsync(kind, Shown(variant: variant, form: form), Ct)).ShouldBeDone();
        (await f.Service.DeclineAsync(kind, Shown(variant: variant, form: form), Ct)).ShouldBeDone();

        var answers = ConsentRecord.Parse(JsonNode.Parse(f.ReadConsents())).Answers(kind);
        answers.Select(answer => answer.Action).ShouldBe([ConsentAction.Give, ConsentAction.Decline]);
        foreach (var answer in answers)
        {
            TextNamedBy(kind, answer).ShouldBe(shownText);
        }
    }

    [Theory]
    [InlineData(History)]
    [InlineData(Names)]
    public void ConsentTexts_EveryVariantAndForm_IsADifferentText(string kind)
    {
        var texts = Enum.GetValues<ConsentTextVariant>()
            .SelectMany(variant => Enum.GetValues<ConsentTextForm>().Select(form => ConsentTexts.Get(kind, 1, 1, variant, form)!.Full))
            .ToList();

        texts.ShouldBeUnique();
    }

    [Fact]
    public async Task ConsentStore_UnknownKind_ReturnsUnknownKindWithoutThrowing()
    {
        var f = new ConsentFixture();
        (await f.Service.GiveAsync("no-such-kind", Shown(), Ct)).ShouldBe(ConsentChangeResult.UnknownKind);
        (await f.Service.WithdrawAsync("no-such-kind", ConsentSurface.Prompt, Ct)).ShouldBe(ConsentChangeResult.UnknownKind);
    }
}
