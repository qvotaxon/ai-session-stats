using System;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>The reader behind the folder flags: it fails closed and logs the exception type only (issue #511).</summary>
public sealed class FolderFlagsReaderTests
{
    private const string Secret = @"C:\Users\someone\secret-folder-name";

    private static FolderFlagsReader Reader(Func<string, OwnFolderResult> probe, ListLogger<FolderFlagsReader> log) =>
        new(Options.Create(new SessionInsightsOptions { ClaudeRoot = Secret }), probe, log);

    [Fact]
    public void FolderFlagsReader_OwnFolders_ReadsNoFlag()
    {
        var flags = Reader(_ => OwnFolderResult.Own, new ListLogger<FolderFlagsReader>()).Read();

        flags.NeedsOwnSessionsConfirmation.ShouldBeFalse();
        flags.SourceOrConfigFolderConfigured.ShouldBeTrue();
    }

    [Fact]
    public void FolderFlagsReader_OtherOwner_ReadsTheFlag() =>
        Reader(_ => OwnFolderResult.OtherOwner, new ListLogger<FolderFlagsReader>()).Read().NeedsOwnSessionsConfirmation.ShouldBeTrue();

    [Fact]
    public void FolderFlagsReader_ProbeThrows_NeedsConfirmation() =>
        Reader(_ => throw new InvalidOperationException(Secret), new ListLogger<FolderFlagsReader>()).Read().NeedsOwnSessionsConfirmation.ShouldBeTrue();

    [Fact]
    public void FolderFlagsReader_ProbeThrows_LogsNoPath()
    {
        var log = new ListLogger<FolderFlagsReader>();

        Reader(_ => throw new InvalidOperationException(Secret), log).Read();

        log.Entries.ShouldNotBeEmpty();
        log.Entries.ShouldAllBe(e => !e.Message.Contains("secret-folder-name") && !e.Message.Contains("someone") && e.Exception == null);
        log.Entries.ShouldContain(e => e.Message.Contains(nameof(InvalidOperationException)));
    }
}
