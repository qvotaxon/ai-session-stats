using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>
/// A consent record that cannot be opened or is from a newer version, and a withdrawal that cannot be saved (issue #924). Made-up
/// data only.
/// </summary>
public sealed class ConsentRecordProblemTests
{
    private const string History = ConsentKinds.UsageHistory;
    private const string Names = ConsentKinds.AgentNames;
    private static CancellationToken Ct => CancellationToken.None;

    public const string Locked = "locked";
    public const string Closed = "closed";
    public const string Newer = "newer";

    private static bool IsRecord(string path) => path.EndsWith("consents.json", StringComparison.Ordinal);

    /// <summary>Puts the record of the fixture in one of the three states this version may not touch. Returns the way back.</summary>
    internal static Action Break(ConsentFixture f, string how)
    {
        switch (how)
        {
            case Locked:
                f.Fs.File.Exists(f.ConsentsPath).ShouldBeTrue();
                f.Rows.Hooked!.BeforeReadAllText = path =>
                {
                    if (IsRecord(path))
                    {
                        throw new IOException("held by another program");
                    }
                };
                return () => f.Rows.Hooked.BeforeReadAllText = null;
            case Closed:
                f.Rows.Hooked!.BeforeReadAllText = path =>
                {
                    if (IsRecord(path))
                    {
                        throw new UnauthorizedAccessException("not for this account");
                    }
                };
                return () => f.Rows.Hooked.BeforeReadAllText = null;
            default:
                var before = f.ReadConsents();
                f.WriteRoot("consents.json", before.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 2").Replace("\"schemaVersion\":1", "\"schemaVersion\":2"));
                return () => f.WriteRoot("consents.json", before);
        }
    }

    /// <summary>The bytes on disk, read past the hook.</summary>
    private static byte[] Bytes(ConsentFixture f) => f.Fs.File.ReadAllBytes(f.ConsentsPath);

    [Theory]
    [InlineData(Locked)]
    [InlineData(Closed)]
    [InlineData(Newer)]
    public async Task RecordKept_ForAStartAndEveryAnswer(string how)
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        Break(f, how);
        var before = Bytes(f);

        await new ConsentStartup(f.Service, new ConsentStartupState(), new ListLogger<ConsentStartup>()).StartAsync(Ct);
        await Should.ThrowAsync<IOException>(() => f.Service.GiveAsync(History, Ct));
        await Should.ThrowAsync<IOException>(() => f.Service.DeclineAsync(History, Ct));
        await Should.ThrowAsync<IOException>(() => f.Service.WithdrawAsync(History, Ct));

        Bytes(f).ShouldBe(before);
        f.AsideFiles().ShouldBeEmpty();
        f.Gate.IsGiven(History).ShouldBeFalse();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("\"text\"")]
    [InlineData("3")]
    [InlineData("null")]
    public void AnswersThatIsNoList_UnreadableForAKnownKindOnly(string answers)
    {
        var f = new ConsentFixture();

        f.Seed("\"usage-history\":{\"answers\":" + answers + "}");
        f.Store.Load().Health.ShouldBe(ConsentFileHealth.Unreadable);

        f.Seed("\"later-kind\":{\"answers\":" + answers + "}");
        f.Store.Load().Health.ShouldBe(ConsentFileHealth.Ok);
    }

    [Fact]
    public void KindWithOnlyClearedAt_Readable()
    {
        var f = new ConsentFixture();
        f.Seed("\"usage-history\":{\"clearedAt\":\"2026-12-01T10:00:00Z\"}");

        f.Store.Load().Health.ShouldBe(ConsentFileHealth.Ok);
    }

    [Theory]
    [InlineData(History)]
    [InlineData(Names)]
    public async Task WithdrawalNotWritten_StopsStoring(string kind)
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        f.Files.Succeeds = false;

        (await f.Service.WithdrawAsync(kind, Ct)).ShouldBe(ConsentChangeResult.FileNotRestricted);

        f.Gate.IsGiven(kind).ShouldBeFalse();
        f.Gate.IsGiven(Names).ShouldBeFalse();
        f.Gate.IsGiven(History).ShouldBe(kind == Names);
        f.Service.StateOf(kind).ShouldBe(ConsentState.Given);
    }
}
