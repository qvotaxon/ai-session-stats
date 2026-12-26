using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.OwnSessionsFixture;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The refusal of a <c>usage-history</c> give without the own-sessions confirmation, and the record of it (issue #657). Made-up folders only.</summary>
public sealed class ConsentServiceFolderConfirmationTests
{
    private const string History = ConsentKinds.UsageHistory;
    private static CancellationToken Ct => CancellationToken.None;

    private static async Task<ConsentChangeResult> GiveAsync(OwnSessionsFixture o, ConsentShown shown, string kind = History) =>
        await o.Service.GiveAsync(kind, shown, Ct);

    private static void ShouldLeaveNoTrace(OwnSessionsFixture o)
    {
        o.Fx.AllFiles().ShouldBeEmpty();
        o.Fx.Fs.Directory.Exists(o.Fx.Root).ShouldBeFalse();
    }

    private static JsonObject LastGive(OwnSessionsFixture o) =>
        JsonNode.Parse(o.Fx.ReadConsents())!["kinds"]![History]!["answers"]!.AsArray().Last()!.AsObject();

    [Fact]
    public async Task Give_FlagRaisedWithoutConfirmation_FolderConfirmationRequiredAndNoTrace()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        (await GiveAsync(o, Shown())).ShouldBe(ConsentChangeResult.FolderConfirmationRequired);

        ShouldLeaveNoTrace(o);
    }

    private static (OwnSessionsFixture O, SessionInsights.Infrastructure.Tests.Snapshots.RecordingStore Counting) Counted()
    {
        var fx = new ConsentFixture();
        var counting = new SessionInsights.Infrastructure.Tests.Snapshots.RecordingStore(fx.Snapshots);
        return (new OwnSessionsFixture(fx, null, counting), counting);
    }

    [Fact]
    public async Task Give_FolderConfirmationRequired_TakesNoLock()
    {
        var (o, counting) = Counted();
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        (await GiveAsync(o, Shown())).ShouldBe(ConsentChangeResult.FolderConfirmationRequired);

        counting.ExclusiveCalls.ShouldBe(0);
        ShouldLeaveNoTrace(o);
    }

    [Fact]
    public async Task Give_FolderNotConfirmable_TakesNoLock()
    {
        var (o, counting) = Counted();
        o.Folders.Reading = Raised(ClaudeOtherOwner(path: null));

        (await GiveAsync(o, Shown(kinds: ClaudeKind()))).ShouldBe(ConsentChangeResult.FolderNotConfirmable);

        counting.ExclusiveCalls.ShouldBe(0);
        ShouldLeaveNoTrace(o);
    }

    [Fact]
    public void Give_UndefinedConfirmationValue_TakesNoLock()
    {
        var (o, counting) = Counted();
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        Should.Throw<ArgumentOutOfRangeException>(() => o.Service.GiveAsync(History, Shown(kinds: new ConfirmedKind((OwnSessionsSource)99, OwnFolderResult.OtherOwner)), Ct));

        counting.ExclusiveCalls.ShouldBe(0);
    }

    [Fact]
    public async Task Give_Accepted_TakesTheLockOnce()
    {
        var (o, counting) = Counted();
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        (await GiveAsync(o, Shown(kinds: ClaudeKind()))).ShouldBe(ConsentChangeResult.Done);

        counting.ExclusiveCalls.ShouldBe(1);
    }

    [Fact]
    public async Task Give_ConfirmationMissesAKind_FolderConfirmationRequired()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner(), new RaisedSourceFolder(OwnFolderSource.Claude, OwnFolderResult.OwnerUnknown, ClaudeFinal + "2"));

        (await GiveAsync(o, Shown(kinds: ClaudeKind()))).ShouldBe(ConsentChangeResult.FolderConfirmationRequired);

        ShouldLeaveNoTrace(o);
    }

    [Fact]
    public async Task Give_ConfirmationForTheOtherSource_FolderConfirmationRequired()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        (await GiveAsync(o, Shown(kinds: CopilotKind()))).ShouldBe(ConsentChangeResult.FolderConfirmationRequired);

        ShouldLeaveNoTrace(o);
    }

    [Fact]
    public async Task Give_UnconfirmableFolder_FolderNotConfirmableAndNoTrace()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner(path: null));

        (await GiveAsync(o, Shown(kinds: ClaudeKind()))).ShouldBe(ConsentChangeResult.FolderNotConfirmable);

        ShouldLeaveNoTrace(o);
    }

    [Fact]
    public async Task Give_ReadingFailed_FolderNotConfirmableAndNoTrace()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = new(new FolderFlags(false, false, false, false) { NeedsOwnSessionsConfirmation = true }, [], false);

        (await GiveAsync(o, Shown(kinds: ClaudeKind()))).ShouldBe(ConsentChangeResult.FolderNotConfirmable);

        ShouldLeaveNoTrace(o);
    }

    [Fact]
    public async Task Give_MissingBelowOtherOwnerAncestor_FolderNotConfirmable()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner(path: null));

        (await GiveAsync(o, Shown(kinds: ClaudeKind()))).ShouldBe(ConsentChangeResult.FolderNotConfirmable);
    }

    [Fact]
    public async Task Give_ProfileUnresolved_FolderNotConfirmable()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(
            new RaisedSourceFolder(OwnFolderSource.Claude, OwnFolderResult.NotLocal, null),
            new RaisedSourceFolder(OwnFolderSource.Copilot, OwnFolderResult.NotLocal, null));

        (await GiveAsync(o, Shown(kinds: [ClaudeKind(OwnFolderResult.NotLocal), CopilotKind(OwnFolderResult.NotLocal)])))
            .ShouldBe(ConsentChangeResult.FolderNotConfirmable);
    }

    [Fact]
    public async Task Give_UnconfirmableAndUnconfirmedKinds_FolderNotConfirmableWins()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner(), CopilotOtherOwner(path: null));

        (await GiveAsync(o, Shown())).ShouldBe(ConsentChangeResult.FolderNotConfirmable);
    }

    [Fact]
    public async Task Give_UnreadableRecordAndFlagRaised_RefusedAndNotRenamedAside()
    {
        var o = new OwnSessionsFixture();
        o.Fx.WriteRoot("consents.json", "not json");
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        (await GiveAsync(o, Shown())).ShouldBe(ConsentChangeResult.FolderConfirmationRequired);

        o.Fx.AsideFiles().ShouldBeEmpty();
        o.Fx.ReadConsents().ShouldBe("not json");
    }

    [Fact]
    public async Task Give_UnfinishedWithdrawalAndFlagRaised_RefusedAndNothingDeleted()
    {
        var o = new OwnSessionsFixture();
        o.Fx.Seed(ConsentFixture.Kind(History, ConsentFixture.Answer("give", 1, 1), ConsentFixture.Answer("withdraw", 1, 2)));
        o.Fx.WriteFolder("salt.json", "x");
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        (await GiveAsync(o, Shown())).ShouldBe(ConsentChangeResult.FolderConfirmationRequired);

        o.Fx.Fs.File.Exists(o.Fx.Rows.SaltPath).ShouldBeTrue();
    }

    [Fact]
    public async Task Give_FlagRaisedWithConfirmation_RecordsKindsAndHashesAndNoPath()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner(), CopilotOtherOwner());

        (await GiveAsync(o, Shown(kinds: [ClaudeKind(), CopilotKind()]))).ShouldBe(ConsentChangeResult.Done);

        o.Key.Read(out var key).ShouldBe(FolderConfirmationKeyState.Ok);
        var folders = LastGive(o)["folderConfirmation"]!["folders"]!.AsArray();
        folders.Count.ShouldBe(2);
        folders[0]!["source"]!.GetValue<string>().ShouldBe("claude");
        folders[0]!["kind"]!.GetValue<string>().ShouldBe("other-owner");
        folders[0]!["hash"]!.GetValue<string>().ShouldBe(FolderConfirmationHash.Compute(key!, "claude", ClaudeFinal));
        folders[1]!["hash"]!.GetValue<string>().ShouldBe(FolderConfirmationHash.Compute(key!, "copilot", CopilotFinal));
        var text = o.Fx.ReadConsents();
        text.ShouldNotContain("Volume");
        text.ShouldNotContain("example-user");
    }

    [Fact]
    public async Task Give_FlagRaisedWithConfirmation_KeyThenSaltThenAnswer()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        var seenAtKey = (Salt: true, Consents: true);
        o.Fx.Files.OnRestrict = file =>
        {
            if (file.EndsWith("folder-confirmation.key.tmp", StringComparison.Ordinal))
            {
                seenAtKey = (o.Fx.Fs.File.Exists(o.Fx.Rows.SaltPath), o.Fx.Fs.File.Exists(o.Fx.ConsentsPath));
            }
        };

        (await GiveAsync(o, Shown(kinds: ClaudeKind()))).ShouldBe(ConsentChangeResult.Done);

        seenAtKey.ShouldBe((false, false));
        o.Fx.Fs.File.Exists(o.Fx.Rows.SaltPath).ShouldBeTrue();
        o.Fx.Fs.File.Exists(o.Fx.ConsentsPath).ShouldBeTrue();
    }

    [Fact]
    public async Task Give_KeyAclFails_FileNotRestrictedAndNoSaltAndNoAnswer()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        o.Fx.Files.Succeeds = false;

        (await GiveAsync(o, Shown(kinds: ClaudeKind()))).ShouldBe(ConsentChangeResult.FileNotRestricted);

        o.Fx.Fs.File.Exists(o.Fx.Rows.SaltPath).ShouldBeFalse();
        o.Fx.Fs.File.Exists(o.Fx.ConsentsPath).ShouldBeFalse();
        o.Fx.Fs.File.Exists(o.Fx.Fs.Path.Combine(o.Fx.Root, "folder-confirmation.key")).ShouldBeFalse();
    }

    [Fact]
    public async Task Give_KeyCreatedThenSaltRefused_LockAndRootKept()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        o.Fx.Rows.Fake.Succeeds = false;

        (await GiveAsync(o, Shown(kinds: ClaudeKind()))).ShouldBe(ConsentChangeResult.FolderNotRestricted);

        o.Fx.Fs.File.Exists(o.Fx.Fs.Path.Combine(o.Fx.Root, "folder-confirmation.key")).ShouldBeTrue();
        o.Fx.Fs.File.Exists(o.Fx.Rows.LockPath).ShouldBeTrue();
        o.Fx.Fs.Directory.Exists(o.Fx.Root).ShouldBeTrue();
        o.Fx.Fs.File.Exists(o.Fx.ConsentsPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Give_HashesComeFromTheCheckedReading()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        o.Folders.Then(Raised(ClaudeOtherOwner(ClaudeFinal + "-changed")));

        (await GiveAsync(o, Shown(kinds: ClaudeKind()))).ShouldBe(ConsentChangeResult.Done);

        o.Key.Read(out var key);
        LastGive(o)["folderConfirmation"]!["folders"]![0]!["hash"]!.GetValue<string>().ShouldBe(FolderConfirmationHash.Compute(key!, "claude", ClaudeFinal));
        o.Folders.Reads.ShouldBe(1);
    }

    [Fact]
    public async Task Give_NoFlag_WorksWithoutConfirmationAndRecordsNoField()
    {
        var o = new OwnSessionsFixture();

        (await GiveAsync(o, Shown())).ShouldBe(ConsentChangeResult.Done);

        LastGive(o).ContainsKey("folderConfirmation").ShouldBeFalse();
        o.Fx.Fs.File.Exists(o.Fx.Fs.Path.Combine(o.Fx.Root, "folder-confirmation.key")).ShouldBeFalse();
    }

    [Fact]
    public async Task Give_NoFlagButConfirmationSent_RecordsNoField()
    {
        var o = new OwnSessionsFixture();

        (await GiveAsync(o, Shown(kinds: ClaudeKind()))).ShouldBe(ConsentChangeResult.Done);

        LastGive(o).ContainsKey("folderConfirmation").ShouldBeFalse();
    }

    [Fact]
    public async Task Reconfirm_IsAGiveWithTheConfirmationAndTheShownTextFields()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(o, Shown(kinds: ClaudeKind()));

        (await GiveAsync(o, Shown(ConsentTextVariant.SynchronisedFolder, kinds: ClaudeKind()))).ShouldBe(ConsentChangeResult.Done);

        var answer = LastGive(o);
        answer["action"]!.GetValue<string>().ShouldBe("give");
        answer["textVariant"]!.GetValue<string>().ShouldBe("synchronised-folder");
        answer["folderConfirmation"].ShouldNotBeNull();
        JsonNode.Parse(o.Fx.ReadConsents())!["kinds"]![History]!["answers"]!.AsArray().Count.ShouldBe(2);
    }

    [Fact]
    public async Task Reconfirm_WhileGivenAndPaused_KeepsTheSalt()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(o, Shown(kinds: ClaudeKind()));
        var salt = o.Fx.Fs.File.ReadAllText(o.Fx.Rows.SaltPath);
        o.Folders.Reading = Raised(ClaudeOtherOwner(ClaudeFinal + "-moved"));

        (await GiveAsync(o, Shown(kinds: ClaudeKind()))).ShouldBe(ConsentChangeResult.Done);

        o.Fx.Fs.File.ReadAllText(o.Fx.Rows.SaltPath).ShouldBe(salt);
    }

    [Fact]
    public async Task Reconfirm_WithoutConfirmation_FolderConfirmationRequiredAndNothingAppended()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(o, Shown(kinds: ClaudeKind()));
        var before = o.Fx.ReadConsents();

        (await GiveAsync(o, Shown())).ShouldBe(ConsentChangeResult.FolderConfirmationRequired);

        o.Fx.ReadConsents().ShouldBe(before);
    }

    [Fact]
    public async Task Give_NewTextWhileCoveredWithoutConfirmation_FolderConfirmationRequired()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(o, Shown(kinds: ClaudeKind()));
        o.Fx.Versions[History] = 2;

        (await GiveAsync(o, Shown(version: 2))).ShouldBe(ConsentChangeResult.FolderConfirmationRequired);
    }

    [Fact]
    public async Task GiveNames_FlagRaised_NotChecked()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(o, Shown(kinds: ClaudeKind()));
        var reads = o.Folders.Reads;

        (await GiveAsync(o, Shown(), ConsentKinds.AgentNames)).ShouldBe(ConsentChangeResult.Done);

        o.Folders.Reads.ShouldBe(reads);
    }

    [Fact]
    public async Task GiveNames_ConfirmationSent_RecordsNoField()
    {
        var o = new OwnSessionsFixture();
        await GiveAsync(o, Shown());

        await GiveAsync(o, Shown(kinds: ClaudeKind()), ConsentKinds.AgentNames);

        JsonNode.Parse(o.Fx.ReadConsents())!["kinds"]![ConsentKinds.AgentNames]!["answers"]!.AsArray().Last()!.AsObject().ContainsKey("folderConfirmation").ShouldBeFalse();
    }

    [Fact]
    public async Task Decline_FlagRaised_NeedsNoConfirmationAndReadsNoFlags()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        (await o.Service.DeclineAsync(History, Shown(), Ct)).ShouldBe(ConsentChangeResult.Done);

        o.Folders.Reads.ShouldBe(0);
    }

    [Fact]
    public async Task Decline_ConfirmationSent_RecordsNoField()
    {
        var o = new OwnSessionsFixture();

        await o.Service.DeclineAsync(History, Shown(kinds: ClaudeKind()), Ct);

        LastGive(o).ContainsKey("folderConfirmation").ShouldBeFalse();
    }

    [Fact]
    public async Task Withdraw_FlagRaised_NeedsNoConfirmationAndDeletes()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(o, Shown(kinds: ClaudeKind()));
        var reads = o.Folders.Reads;

        (await o.Service.WithdrawAsync(History, ConsentSurface.Settings, Ct)).ShouldBe(ConsentChangeResult.Done);

        o.Folders.Reads.ShouldBe(reads);
        o.Fx.Fs.File.Exists(o.Fx.Rows.SaltPath).ShouldBeFalse();
    }

    [Theory]
    [InlineData(99, OwnFolderResult.OtherOwner)]
    [InlineData(0, (OwnFolderResult)99)]
    [InlineData(0, OwnFolderResult.Own)]
    [InlineData(0, OwnFolderResult.OutsideProfile)]
    [InlineData(0, OwnFolderResult.Missing)]
    public void Give_UndefinedConfirmationValue_ThrowsBeforeTheLockAndWritesNothing(int source, OwnFolderResult kind)
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        Should.Throw<ArgumentOutOfRangeException>(() => o.Service.GiveAsync(History, Shown(kinds: new ConfirmedKind((OwnSessionsSource)source, kind)), Ct));

        o.Folders.Reads.ShouldBe(0);
        ShouldLeaveNoTrace(o);
    }

    [Fact]
    public void Confirmation_ToString_HoldsNoHashOrPath()
    {
        var folder = new ConfirmedFolder("claude", "other-owner", "0123456789abcdef");

        folder.ToString().ShouldNotContain("0123456789abcdef");
        new FolderConfirmation([folder]).ToString().ShouldNotContain("claude");
    }

    [Fact]
    public async Task ConsentService_FromTheContainer_UsesTheFolderCheck()
    {
        var root = Path.Combine(Path.GetTempPath(), "si-container-" + Guid.NewGuid().ToString("N"));
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(Options.Create(new SessionInsightsOptions { DataRoot = root }));
            services.AddInfrastructure();
            var folders = new FakeOwnFolders { Reading = Raised(ClaudeOtherOwner()) };
            services.AddSingleton<IOwnSessionsFolders>(folders);
            await using var provider = services.BuildServiceProvider();

            var result = await provider.GetRequiredService<ConsentService>().GiveAsync(History, Shown(), Ct);

            result.ShouldBe(ConsentChangeResult.FolderConfirmationRequired);
            folders.Reads.ShouldBe(1);
            Directory.Exists(root).ShouldBeFalse();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ConsentService_FromTheContainer_RecordsTheConfirmationWithTheKeyFile()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Real user-only files on Windows.");
        var root = Path.Combine(Path.GetTempPath(), "si-container-" + Guid.NewGuid().ToString("N"));
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(Options.Create(new SessionInsightsOptions { DataRoot = root }));
            services.AddInfrastructure();
            services.AddSingleton<IOwnSessionsFolders>(new FakeOwnFolders { Reading = Raised(ClaudeOtherOwner()) });
            await using var provider = services.BuildServiceProvider();

            var result = await provider.GetRequiredService<ConsentService>().GiveAsync(History, Shown(kinds: ClaudeKind()), Ct);

            result.ShouldBe(ConsentChangeResult.Done);
            File.Exists(Path.Combine(root, "folder-confirmation.key")).ShouldBeTrue();
            File.ReadAllText(Path.Combine(root, "consents.json")).ShouldContain("folderConfirmation");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ConsentService_FromTheContainer_AWithdrawalDeletesTheKeyFile()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Real user-only files on Windows.");
        var root = Path.Combine(Path.GetTempPath(), "si-container-" + Guid.NewGuid().ToString("N"));
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(Options.Create(new SessionInsightsOptions { DataRoot = root }));
            services.AddInfrastructure();
            services.AddSingleton<IOwnSessionsFolders>(new FakeOwnFolders { Reading = Raised(ClaudeOtherOwner()) });
            await using var provider = services.BuildServiceProvider();
            var service = provider.GetRequiredService<ConsentService>();
            (await service.GiveAsync(History, Shown(kinds: ClaudeKind()), Ct)).ShouldBe(ConsentChangeResult.Done);

            (await service.WithdrawAsync(History, ConsentSurface.Settings, Ct)).ShouldBe(ConsentChangeResult.Done);

            File.Exists(Path.Combine(root, "folder-confirmation.key")).ShouldBeFalse();
            File.ReadAllText(Path.Combine(root, "consents.json")).ShouldNotContain("hash");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
