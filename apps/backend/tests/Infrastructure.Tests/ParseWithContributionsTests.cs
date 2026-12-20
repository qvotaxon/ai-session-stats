using System.IO;
using System.IO.Abstractions.TestingHelpers;
using Microsoft.Extensions.Logging.Abstractions;
using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

public sealed class ParseWithContributionsTests
{
    private static readonly ParseOptions s_requested = new() { Contributions = true, Names = true };

    private readonly MockFileSystem _fs = new();

    private ClaudeSessionReader ClaudeReader() => new(_fs, Options(), NullLogger<ClaudeSessionReader>.Instance, System.TimeProvider.System, new SessionInsights.Application.Snapshots.ContributionIdBuilder());

    private CopilotSessionReader CopilotReader() => new(_fs, Options(), NullLogger<CopilotSessionReader>.Instance, System.TimeProvider.System, new SessionInsights.Application.Snapshots.ContributionIdBuilder());

    private SessionFileGroup ClaudeGroup()
    {
        var path = Path.Combine(Path.GetTempPath(), "claude", $"{NewId()}.jsonl");
        WriteLines(_fs, path, [
            $$$"""{"type":"user","timestamp":"{{{Ts(0)}}}","cwd":"C:\\work\\demo","origin":{"kind":"human"},"message":{"role":"user","content":"Hello"}}""",
            $$$"""{"type":"assistant","timestamp":"{{{Ts(1)}}}","message":{"id":"m1","model":"claude-x","usage":{"input_tokens":5,"output_tokens":10},"content":[]}}"""]);
        return new SessionFileGroup(NewId(), "", [path]);
    }

    private SessionFileGroup CopilotGroup()
    {
        var path = Path.Combine(Path.GetTempPath(), "copilot", "events.jsonl");
        WriteLines(_fs, path, [
            Json("user.message", Ts(0), """{"content":"Hello"}"""),
            Json("assistant.message", Ts(1), """{"content":"Hi"}""")]);
        return new SessionFileGroup(NewId(), "", [path]);
    }

    [Fact]
    public void Parse_DefaultOptions_BuildsNoContributions()
    {
        var claudeResult = ClaudeReader().ParseWithContributions(ClaudeGroup(), Now, ParseOptions.Default);
        var copilotResult = CopilotReader().ParseWithContributions(CopilotGroup(), Now, ParseOptions.Default);

        claudeResult.ShouldNotBeNull();
        claudeResult.Contributions.ShouldBeNull();
        claudeResult.Names.ShouldBeNull();
        copilotResult.ShouldNotBeNull();
        copilotResult.Contributions.ShouldBeNull();
        copilotResult.Names.ShouldBeNull();
    }

    [Fact]
    public void Parse_AndParseWithContributions_ReturnTheSameSession()
    {
        var claude = ClaudeGroup();
        var copilot = CopilotGroup();

        var claudeResult = ClaudeReader().ParseWithContributions(claude, Now, s_requested);
        var claudeSession = ClaudeReader().Parse(claude, Now);
        var copilotResult = CopilotReader().ParseWithContributions(copilot, Now, s_requested);
        var copilotSession = CopilotReader().Parse(copilot, Now);

        claudeResult.ShouldNotBeNull();
        claudeSession.ShouldNotBeNull();
        copilotResult.ShouldNotBeNull();
        copilotSession.ShouldNotBeNull();
        AssertSame(claudeResult.Session, claudeSession);
        AssertSame(copilotResult.Session, copilotSession);
    }

    // Session holds collections, so it has no value equality; the fields below show both calls read the same data.
    private static void AssertSame(Domain.Sessions.Session actual, Domain.Sessions.Session expected)
    {
        actual.Id.ShouldBe(expected.Id);
        actual.Tokens.ShouldBe(expected.Tokens);
        actual.UserTurns.ShouldBe(expected.UserTurns);
    }

    [Fact]
    public void ParseWithContributions_Requested_ClaudeFillsTheListsAndFilesRead()
    {
        // Copilot extraction is in CopilotContributionTests, Claude's in ClaudeContributionTests; this shows that both lists come back.
        var result = ClaudeReader().ParseWithContributions(ClaudeGroup(), Now, s_requested);

        result.ShouldNotBeNull();
        result.Contributions.ShouldNotBeNull().ShouldNotBeEmpty();
        result.Names.ShouldNotBeNull();
        result.FilesRead.ShouldHaveSingleItem();
    }
}
