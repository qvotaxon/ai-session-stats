using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The form of a consent text follows the rows of that kind on disk, not the files of a grant and not the consent state (#635, T25).</summary>
public sealed class ConsentTextFormTests
{
    private const string History = ConsentKinds.UsageHistory;
    private const string Names = ConsentKinds.AgentNames;
    private const string Month = "2026-12.jsonl";
    private const string Journal = "write-pending.json";
    private static readonly string NamesMonth = Path.Combine("names", Month);
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static async Task ShouldBeFormsAsync(ConsentFixture f, ConsentTextForm history, ConsentTextForm names)
    {
        (await f.Service.FormForAsync(History, Ct)).ShouldBe(history, History);
        (await f.Service.FormForAsync(Names, Ct)).ShouldBe(names, Names);
    }

    [Theory]
    [InlineData("salt.json")]
    [InlineData("cleared.json")]
    [InlineData("index.json")]
    public async Task FormFor_OnlySaltOrClearedLeft_NormalForBothKinds(string file)
    {
        var f = new ConsentFixture();
        f.WriteFolder(file, "{}");

        f.Reader.DataHeld().ShouldBeTrue("control: the condition of the prompt is true here, and is the wrong one for the form");
        await ShouldBeFormsAsync(f, ConsentTextForm.Normal, ConsentTextForm.Normal);
    }

    [Fact]
    public async Task FormFor_AfterClear_NormalForBothKinds()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        var slice = await f.SliceAsync();
        await f.Snapshots.UpsertAsync([slice], [new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 1)], StoreFixture.SessionsOf([slice]), StoreFixture.Built, Ct);
        await ShouldBeFormsAsync(f, ConsentTextForm.StoredData, ConsentTextForm.StoredData);

        (await f.NewClear().ClearAsync(Ct)).ShouldBe(ClearResult.Done);

        f.Reader.DataHeld().ShouldBeTrue("control: the salt and the watermark stay");
        await ShouldBeFormsAsync(f, ConsentTextForm.Normal, ConsentTextForm.Normal);
    }

    [Fact]
    public async Task FormFor_LostRecordHistoryAnsweredNamesStored_NamesStoredData()
    {
        var f = new ConsentFixture();
        f.WriteFolder(Month, "{}\n");
        f.WriteFolder(NamesMonth, "{}\n");
        await f.GiveHistoryAsync();

        f.Service.StateOf(Names).ShouldBe(ConsentState.NotAsked, "control: the state does not say that names are stored");
        (await f.Service.FormForAsync(Names, Ct)).ShouldBe(ConsentTextForm.StoredData);
    }

    [Fact]
    public async Task FormFor_UsageRowsOnly_HistoryStoredDataNamesNormal()
    {
        var f = new ConsentFixture();
        f.WriteFolder(Month, "{}\n");
        f.Fs.Directory.CreateDirectory(f.Rows.NamesFolder);

        await ShouldBeFormsAsync(f, ConsentTextForm.StoredData, ConsentTextForm.Normal);
    }

    [Fact]
    public async Task FormFor_UnknownKind_Normal()
    {
        var f = new ConsentFixture();
        f.WriteFolder(Month, "{}\n");
        f.WriteFolder(NamesMonth, "{}\n");

        (await f.Service.FormForAsync("something-else", Ct)).ShouldBe(ConsentTextForm.Normal);
    }

    [Theory]
    [InlineData(ConsentState.RecordMissing)]
    [InlineData(ConsentState.RecordUnreadable)]
    [InlineData(ConsentState.NotAsked)]
    [InlineData(ConsentState.Withdrawn)]
    [InlineData(ConsentState.Given)]
    [InlineData(ConsentState.NewTextPending)]
    [InlineData(ConsentState.NewTextDeclined)]
    [InlineData(ConsentState.Declined)]
    public async Task FormFor_EveryConsentState_FollowsRowsNotState(ConsentState state)
    {
        var f = new ConsentFixture();
        f.Versions[History] = 2;
        f.WriteFolder("salt.json", "{}");
        var answers = state switch
        {
            ConsentState.Withdrawn => new[] { ConsentFixture.Answer("give", 2, 1), ConsentFixture.Answer("withdraw", 2, 2) },
            ConsentState.Given => [ConsentFixture.Answer("give", 2, 1)],
            ConsentState.NewTextPending => [ConsentFixture.Answer("give", 1, 1)],
            ConsentState.NewTextDeclined => [ConsentFixture.Answer("give", 1, 1), ConsentFixture.Answer("decline", 2, 2)],
            ConsentState.Declined => [ConsentFixture.Answer("decline", 2, 1)],
            _ => [],
        };
        if (state == ConsentState.RecordUnreadable)
        {
            f.WriteRoot("consents.json", "not json");
        }
        else if (state != ConsentState.RecordMissing)
        {
            f.Seed(ConsentFixture.Kind(History, answers));
        }

        f.Service.StateOf(History).ShouldBe(state);
        await ShouldBeFormsAsync(f, ConsentTextForm.Normal, ConsentTextForm.Normal);

        f.WriteFolder(Month, "{}\n");
        f.WriteFolder(NamesMonth, "{}\n");

        f.Service.StateOf(History).ShouldBe(state);
        await ShouldBeFormsAsync(f, ConsentTextForm.StoredData, ConsentTextForm.StoredData);
    }

    /// <summary>A journal that the store itself left behind: the move of the month file fails, so no month or name file exists.</summary>
    private static async Task<ConsentFixture> WithPendingJournalAsync(bool withNames)
    {
        var f = new ConsentFixture();
        if (withNames)
        {
            await f.GiveBothAsync();
        }
        else
        {
            await f.GiveHistoryAsync();
        }

        var slice = await f.SliceAsync();
        f.Rows.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith(Month, StringComparison.Ordinal))
            {
                throw new IOException("The month file is held.");
            }
        };
        await Should.ThrowAsync<IOException>(() => f.Snapshots.UpsertAsync(
            [slice], [new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 1)], StoreFixture.SessionsOf([slice]), StoreFixture.Built, Ct));
        f.Rows.Hooked.BeforeMove = null;

        f.Fs.File.Exists(f.Rows.JournalPath).ShouldBeTrue("control: the journal is left");
        f.Fs.Directory.GetFiles(f.Folder, "*.jsonl", SearchOption.AllDirectories).ShouldBeEmpty("control: the rows are in the journal only");
        return f;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FormFor_PendingJournal_CountsItsRowsAndNames(bool withNames)
    {
        var f = await WithPendingJournalAsync(withNames);
        var journal = f.Fs.File.ReadAllText(f.Rows.JournalPath);

        await ShouldBeFormsAsync(f, ConsentTextForm.StoredData, withNames ? ConsentTextForm.StoredData : ConsentTextForm.Normal);
        f.Fs.File.ReadAllText(f.Rows.JournalPath).ShouldBe(journal, "asking for the form changes nothing");
    }

    [Fact]
    public async Task FormFor_LeftoverJournalTempFile_CountsItsRowsAndNames()
    {
        var f = await WithPendingJournalAsync(withNames: true);
        f.Fs.File.Move(f.Rows.JournalPath, f.Rows.JournalPath + ".tmp");

        await ShouldBeFormsAsync(f, ConsentTextForm.StoredData, ConsentTextForm.StoredData);
    }

    [Theory]
    [InlineData(Journal, "{ unreadable")]
    [InlineData(Journal + ".tmp", "{ unreadable")]
    [InlineData(Journal, "{}")]
    [InlineData(Journal, "[]")]
    [InlineData(Journal, "{\"rows\":1}")]
    [InlineData(Journal, "{\"rows\":[],\"names\":[{}]}")]
    public async Task FormFor_JournalThatCannotBeRead_StoredDataForBothKinds(string file, string text)
    {
        var f = new ConsentFixture();
        f.WriteFolder(file, text);

        await ShouldBeFormsAsync(f, ConsentTextForm.StoredData, ConsentTextForm.StoredData);
    }

    [Theory]
    [InlineData("{\"rows\":[],\"deleted\":[],\"sessions\":{}}")]
    [InlineData("{\"rows\":[],\"deleted\":[],\"sessions\":{},\"names\":[{\"month\":\"2026-12\",\"sliceId\":\"s\",\"names\":[]}]}")]
    public async Task FormFor_JournalWithoutRowsOrNames_Normal(string text)
    {
        var f = new ConsentFixture();
        f.WriteFolder(Journal, text);

        await ShouldBeFormsAsync(f, ConsentTextForm.Normal, ConsentTextForm.Normal);
    }

    [Fact]
    public async Task FormFor_FreshInstall_CreatesNothing()
    {
        var f = new ConsentFixture();

        await ShouldBeFormsAsync(f, ConsentTextForm.Normal, ConsentTextForm.Normal);

        f.Fs.Directory.Exists(f.Root).ShouldBeFalse();
    }

    [Fact]
    public async Task FormFor_SnapshotsFolderWithoutLockFile_LeavesNone()
    {
        var f = new ConsentFixture();
        f.WriteFolder(Month, "{}\n");
        var before = f.AllFiles();

        await ShouldBeFormsAsync(f, ConsentTextForm.StoredData, ConsentTextForm.Normal);

        f.AllFiles().ShouldBe(before);
    }
}
