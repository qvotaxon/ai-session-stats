using System;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>When the usage history writer parses a session again: pure, no file system and no clock.</summary>
public sealed class ReparsePolicyTests
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    private static readonly DateTimeOffset Written = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    private static bool Parse(ParsedEntry? entry, DateTimeOffset now, string signature = "sig") =>
        ReparsePolicy.ShouldParse(entry, signature, Written, now, Window);

    private static ParsedEntry Entry(bool incomplete = false, HoldReason? hold = null, bool afterWindow = false) =>
        new("sig", incomplete, hold, afterWindow);

    [Fact]
    public void Writer_FirstPassAfterStart_ParsesEveryGroup()
    {
        Parse(null, Written.AddHours(1)).ShouldBeTrue();
    }

    [Fact]
    public void Reparse_SignatureChanged_Parses()
    {
        Parse(Entry(), Written.AddHours(1), signature: "other").ShouldBeTrue();
        Parse(Entry(hold: HoldReason.FileMissing, afterWindow: true), Written.AddHours(1), signature: "other").ShouldBeTrue();
    }

    [Fact]
    public void Reparse_WrittenAndUnchanged_NotAgain()
    {
        Parse(Entry(afterWindow: true), Written.AddHours(1)).ShouldBeFalse();
        Parse(Entry(), Written.AddHours(1)).ShouldBeFalse();
    }

    [Fact]
    public void Reparse_InsideActiveWindow_NotYet()
    {
        Parse(Entry(incomplete: true), Written.AddMinutes(4)).ShouldBeFalse();
        Parse(Entry(hold: HoldReason.NotContinuation), Written.AddMinutes(4)).ShouldBeFalse();
    }

    [Theory]
    [InlineData(HoldReason.IncompleteWouldLower)]
    [InlineData(HoldReason.NotContinuation)]
    [InlineData(HoldReason.NamesKept)]
    public void Writer_HeldIncomplete_ReparsedAfterActiveWindowWithoutFileChange(HoldReason hold)
    {
        var entry = Entry(hold: hold);

        Parse(entry, Written.AddMinutes(5)).ShouldBeTrue();

        // The parse that follows records itself as made after the window, so the same unchanged session is not parsed twice.
        Parse(entry with { ParsedAfterWindow = true }, Written.AddMinutes(6)).ShouldBeFalse();
    }

    [Fact]
    public void Writer_HeldIncomplete_LastReadIncomplete_ReparsedOnce()
    {
        var entry = Entry(incomplete: true);

        Parse(entry, Written.AddMinutes(10)).ShouldBeTrue();
        Parse(entry with { ParsedAfterWindow = true }, Written.AddMinutes(11)).ShouldBeFalse();
    }

    [Fact]
    public void Writer_HeldFileMissing_NotReparsedWithoutSignatureChange()
    {
        Parse(Entry(hold: HoldReason.FileMissing), Written.AddDays(1)).ShouldBeFalse();
    }

    [Fact]
    public void Reparse_WindowEdge_AtExactlyTheWindowIsOutside()
    {
        ReparsePolicy.IsInsideWindow(Written, Written.AddMinutes(5), Window).ShouldBeFalse();
        ReparsePolicy.IsInsideWindow(Written, Written.AddMinutes(5).AddTicks(-1), Window).ShouldBeTrue();
    }
}
