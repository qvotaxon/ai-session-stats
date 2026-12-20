using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

public sealed class ParseWithContributionsTests
{
    private readonly MockFileSystem fs = new();

    private ClaudeSessionReader ClaudeReader() => new(fs, Options(), NullLogger<ClaudeSessionReader>.Instance);

    private CopilotSessionReader CopilotReader() => new(fs, Options(), NullLogger<CopilotSessionReader>.Instance);

    private SessionFileGroup ClaudeGroup()
    {
        var path = Path.Combine(Path.GetTempPath(), "claude", $"{NewId()}.jsonl");
        WriteLines(fs, path, [
            $$$"""{"type":"user","timestamp":"{{{Ts(0)}}}","cwd":"C:\\work\\demo","origin":{"kind":"human"},"message":{"role":"user","content":"Hello"}}""",
            $$$"""{"type":"assistant","timestamp":"{{{Ts(1)}}}","message":{"id":"m1","model":"claude-x","usage":{"input_tokens":5,"output_tokens":10},"content":[]}}"""]);
        return new SessionFileGroup(NewId(), "", [path]);
    }

    private SessionFileGroup CopilotGroup()
    {
        var path = Path.Combine(Path.GetTempPath(), "copilot", "events.jsonl");
        WriteLines(fs, path, [
            Json("user.message", Ts(0), """{"content":"Hello"}"""),
            Json("assistant.message", Ts(1), """{"content":"Hi"}""")]);
        return new SessionFileGroup(NewId(), "", [path]);
    }

    [Fact]
    public void Parse_DefaultOptions_BuildsNoContributions()
    {
        var claude = ClaudeGroup();
        var copilot = CopilotGroup();

        var claudeResult = ClaudeReader().ParseWithContributions(claude, Now, ParseOptions.Default);
        var copilotResult = CopilotReader().ParseWithContributions(copilot, Now, ParseOptions.Default);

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
        var options = new ParseOptions { Contributions = true, Names = true };

        AssertSame(ClaudeReader().ParseWithContributions(claude, Now, options)!.Session, ClaudeReader().Parse(claude, Now)!);
        AssertSame(CopilotReader().ParseWithContributions(copilot, Now, options)!.Session, CopilotReader().Parse(copilot, Now)!);
    }

    // Session holds collections, so it has no value equality; the fields below show both calls read the same data.
    private static void AssertSame(Domain.Sessions.Session actual, Domain.Sessions.Session expected)
    {
        actual.Id.ShouldBe(expected.Id);
        actual.Tokens.ShouldBe(expected.Tokens);
        actual.UserTurns.ShouldBe(expected.UserTurns);
    }

    [Fact]
    public void ParseWithContributions_RequestedBeforeExtraction_ReturnsEmptyLists()
    {
        var result = ClaudeReader().ParseWithContributions(ClaudeGroup(), Now, new ParseOptions { Contributions = true, Names = true })!;

        result.Contributions!.ShouldBeEmpty();
        result.Names!.ShouldBeEmpty();
    }
}
