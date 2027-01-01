using System;
using Shouldly;
using SessionInsights.Application.Reports;
using SessionInsights.Domain.Reports;
using SessionInsights.Domain.Sessions;
using Xunit;

namespace SessionInsights.Application.Tests;

public sealed class ReportMappingsTests
{
    [Theory]
    [InlineData(SavedCopyState.NotStarted, "notStarted")]
    [InlineData(SavedCopyState.Deleted, "deleted")]
    [InlineData(SavedCopyState.NotConfirmed, "notConfirmed")]
    [InlineData(null, null)]
    public void ToDto_SavedCopy_GivesTheWordTheScreenReads(SavedCopyState? state, string? expected)
    {
        var run = new ReportRun { Id = "run", SessionId = "session", Version = 1, Cli = SessionSource.Copilot, SavedCopy = state };

        run.ToDto().SavedCopy.ShouldBe(expected);
    }
}
