using System;
using System.Linq;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.OwnSessionsFixture;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>Whether the latest give covers the folders raised now (issue #657). Pure: a reading, an answer and a key in, a bool out.</summary>
public sealed class OwnSessionsCoverageTests
{
    private static readonly byte[] Key = [.. Enumerable.Range(0, 32).Select(i => (byte)(i + 1))];

    private static string HashOf(string source, string path) => FolderConfirmationHash.Compute(Key, source, path);

    private static ConsentAnswer Give(params ConfirmedFolder[] folders) =>
        new(ConsentAction.Give, 1, DateTimeOffset.UnixEpoch, FolderConfirmation: new FolderConfirmation(folders));

    private static ConfirmedFolder Claude(string kind = "other-owner", string path = ClaudeFinal) => new("claude", kind, HashOf("claude", path));

    [Fact]
    public void Coverage_EveryRaisedFolderMatched_Covered() =>
        OwnSessionsCoverage.IsCovered(Raised(ClaudeOtherOwner()), Give(Claude()), Key).ShouldBeTrue();

    [Fact]
    public void Coverage_FinalPathChanged_NotCovered() =>
        OwnSessionsCoverage.IsCovered(Raised(ClaudeOtherOwner(ClaudeFinal + "-moved")), Give(Claude()), Key).ShouldBeFalse();

    [Fact]
    public void Coverage_KindChangedForTheSameFolder_NotCovered() =>
        OwnSessionsCoverage.IsCovered(Raised(ClaudeOtherOwner()), Give(Claude("not-local")), Key).ShouldBeFalse();

    [Fact]
    public void Coverage_NewRaisedFolder_NotCovered() =>
        OwnSessionsCoverage.IsCovered(Raised(ClaudeOtherOwner(), CopilotOtherOwner()), Give(Claude()), Key).ShouldBeFalse();

    [Fact]
    public void Coverage_NotConfirmable_NeverCovered() =>
        OwnSessionsCoverage.IsCovered(Raised(ClaudeOtherOwner(path: null)), Give(Claude()), Key).ShouldBeFalse();

    [Fact]
    public void Coverage_KeyMissingOrUnreadable_NotCovered() =>
        OwnSessionsCoverage.IsCovered(Raised(ClaudeOtherOwner()), Give(Claude()), null).ShouldBeFalse();

    [Fact]
    public void Coverage_ConfirmationOnlyOnAnOlderGive_NotCovered()
    {
        var older = Give(Claude());
        var latest = new ConsentAnswer(ConsentAction.Give, 1, DateTimeOffset.UnixEpoch.AddMinutes(5));

        older.FolderConfirmation.ShouldNotBeNull();
        OwnSessionsCoverage.IsCovered(Raised(ClaudeOtherOwner()), latest, Key).ShouldBeFalse();
    }

    [Fact]
    public void Coverage_NoGiveAtAll_NotCovered() =>
        OwnSessionsCoverage.IsCovered(Raised(ClaudeOtherOwner()), null, Key).ShouldBeFalse();

    [Fact]
    public void Coverage_UnknownLabelsInRecord_NeverMatch() =>
        OwnSessionsCoverage.IsCovered(Raised(ClaudeOtherOwner()), Give(new ConfirmedFolder("future", "future-kind", HashOf("claude", ClaudeFinal))), Key).ShouldBeFalse();

    [Fact]
    public void Coverage_MalformedStoredHash_NotCovered() =>
        OwnSessionsCoverage.IsCovered(Raised(ClaudeOtherOwner()), Give(new ConfirmedFolder("claude", "other-owner", "not-hex")), Key).ShouldBeFalse();
}
