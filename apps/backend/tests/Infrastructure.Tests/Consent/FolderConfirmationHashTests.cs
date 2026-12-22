using System;
using System.Linq;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The keyed hash of a confirmed folder's final path (issue #657). Made-up volume and user only; the vector was computed apart from the code.</summary>
public sealed class FolderConfirmationHashTests
{
    private const string Final = @"\\?\Volume{00000000-0000-0000-0000-000000000001}\Users\example-user\.claude";

    private static readonly byte[] Key = [.. Enumerable.Range(0, 32).Select(i => (byte)i)];

    [Fact]
    public void Hash_SameInput_SameHash() =>
        FolderConfirmationHash.Compute(Key, "claude", Final).ShouldBe(FolderConfirmationHash.Compute(Key, "claude", Final));

    [Fact]
    public void Hash_CaseOnlyDifference_SameHash() =>
        FolderConfirmationHash.Compute(Key, "claude", Final.ToLowerInvariant()).ShouldBe(FolderConfirmationHash.Compute(Key, "claude", Final));

    [Fact]
    public void Hash_TrailingSeparator_SameHash() =>
        FolderConfirmationHash.Compute(Key, "claude", Final + @"\").ShouldBe(FolderConfirmationHash.Compute(Key, "claude", Final));

    [Fact]
    public void Hash_OtherFolder_OtherHash() =>
        FolderConfirmationHash.Compute(Key, "claude", Final + @"\projects").ShouldNotBe(FolderConfirmationHash.Compute(Key, "claude", Final));

    [Fact]
    public void Hash_OtherSource_OtherHash() =>
        FolderConfirmationHash.Compute(Key, "copilot", Final).ShouldNotBe(FolderConfirmationHash.Compute(Key, "claude", Final));

    [Fact]
    public void Hash_OtherKey_OtherHash()
    {
        var other = Key.Reverse().ToArray();

        FolderConfirmationHash.Compute(other, "claude", Final).ShouldNotBe(FolderConfirmationHash.Compute(Key, "claude", Final));
    }

    [Fact]
    public void Hash_KnownVector_Pinned() =>
        FolderConfirmationHash.Compute(Key, "claude", Final).ShouldBe("01cc990bb8e819c76a7cc73b52f326f70e01e33bc94c0f9cfeb0b6c68ba73094");

    [Fact]
    public void Hash_IsLowercaseHex64()
    {
        var hash = FolderConfirmationHash.Compute(Key, "claude", Final);

        hash.ShouldMatch("^[0-9a-f]{64}$");
    }

    [Fact]
    public void Matches_SameInput_True() =>
        FolderConfirmationHash.Matches(Key, "claude", Final, FolderConfirmationHash.Compute(Key, "claude", Final)).ShouldBeTrue();

    [Fact]
    public void Matches_ChangedFinalPath_False() =>
        FolderConfirmationHash.Matches(Key, "claude", Final + "2", FolderConfirmationHash.Compute(Key, "claude", Final)).ShouldBeFalse();

    [Theory]
    [InlineData("")]
    [InlineData("not-hex")]
    [InlineData("01cc990b")]
    [InlineData("zzcc990bb8e819c76a7cc73b52f326f70e01e33bc94c0f9cfeb0b6c68ba73094")]
    [InlineData("01cc990bb8e819c76a7cc73b52f326f70e01e33bc94c0f9cfeb0b6c68ba7309400")]
    public void Matches_MalformedStoredHash_FalseAndThrowsNothing(string stored) =>
        Should.NotThrow(() => FolderConfirmationHash.Matches(Key, "claude", Final, stored).ShouldBeFalse());
}
