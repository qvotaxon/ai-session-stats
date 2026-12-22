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

    private static FolderFlagsReader Reader(Func<string, OwnFolderResult> probe, ListLogger<FolderFlagsReader> log, bool network = false) =>
        new(Options.Create(new SessionInsightsOptions { ClaudeRoot = Secret }), probe, _ => network, log);

    [Fact]
    public void FolderFlagsReader_NetworkDataRoot_ReadsIt() =>
        Reader(_ => OwnFolderResult.Own, new ListLogger<FolderFlagsReader>(), network: true).Read().DataRootNetwork.ShouldBeTrue();

    [Fact]
    public void FolderFlagsReader_SourceProbeThrows_StillSaysTheDataRootIsOnTheNetwork() =>
        Reader(_ => throw new InvalidOperationException(Secret), new ListLogger<FolderFlagsReader>(), network: true)
            .Read().DataRootNetwork.ShouldBeTrue();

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

    public static TheoryData<Exception> Caught => new()
    {
        new System.IO.IOException(Secret),
        new UnauthorizedAccessException(Secret),
        new InvalidOperationException(Secret),
        new ArgumentException(Secret),
        new System.Runtime.InteropServices.ExternalException(Secret),
        new System.Security.SecurityException(Secret),
    };

    [Theory]
    [MemberData(nameof(Caught))]
    public void FolderFlagsReader_ExpectedProbeFailure_RaisesTheFlagAndLogsTheTypeOnly(Exception failure)
    {
        var log = new ListLogger<FolderFlagsReader>();

        Reader(_ => throw failure, log).Read().NeedsOwnSessionsConfirmation.ShouldBeTrue();

        log.Entries.ShouldContain(e => e.Message.Contains(failure.GetType().Name));
        log.Entries.ShouldAllBe(e => !e.Message.Contains("secret-folder-name"));
    }

    [Fact]
    public void FolderFlagsReader_UnexpectedExceptionType_Propagates()
    {
        // An exception type the filter does not name is a defect, not a refusal: it crashes at start, which is closed, and is never hidden.
        Should.Throw<FormatException>(() => Reader(_ => throw new FormatException(Secret), new ListLogger<FolderFlagsReader>()).Read());
    }
}
