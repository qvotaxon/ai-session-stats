using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Sessions;
using SessionInsights.Domain.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests;

public sealed class SessionPromptsTests
{
    private static readonly string Id = Guid.NewGuid().ToString("D");
    private static readonly DateTimeOffset Start = new(2026, 1, 10, 23, 30, 0, TimeSpan.Zero);
    private static readonly TimeZoneInfo Ahead = TimeZoneInfo.CreateCustomTimeZone("ahead", TimeSpan.FromHours(2), "ahead", "ahead");

    private static SessionPrompt Prompt(int index, DateTimeOffset? at, DateTimeOffset? turnEnded = null, long? context = null, bool queued = false) =>
        new($"p{index}", index, at, context, false, turnEnded, queued);

    private static Session Make(params SessionPrompt[] prompts) => new() { Id = Id, Source = SessionSource.Copilot, Prompts = prompts };

    [Fact]
    public void Compose_APrompt_GivesIndexTimeLocalDayContextAndReplyTime()
    {
        var dto = SessionPromptsComposer.Compose(
            Make(Prompt(0, Start, context: 120), Prompt(1, Start.AddMinutes(5), Start.AddMinutes(4))), Ahead);

        dto.SessionId.ShouldBe(Id);
        dto.Source.ShouldBe("copilot");
        dto.TranscriptPresent.ShouldBeTrue();
        dto.Prompts.ShouldBe([
            new SessionPromptDto(0, Start, new DateOnly(2026, 1, 11), 120, null) { AgentWorkingMs = null, Events = [] },
            new SessionPromptDto(1, Start.AddMinutes(5), new DateOnly(2026, 1, 11), null, 60_000) { AgentWorkingMs = null, Events = [] }]);
    }

    [Fact]
    public void Compose_Events_StandUnderTheLastPromptBeforeThem()
    {
        DateTimeOffset M(int minute) => Start.AddMinutes(minute);
        var session = new Session
        {
            Id = Id,
            Source = SessionSource.Claude,
            Prompts = [Prompt(0, M(0)), Prompt(1, M(5)), Prompt(2, null), Prompt(3, M(10))],
            Events =
            [
                new(SessionEventKind.Compaction, M(11)),
                new(SessionEventKind.Compaction, M(-1)),
                new(SessionEventKind.Interruption, M(0)), // not after the first prompt
                new(SessionEventKind.Question, M(1)),
                new(SessionEventKind.Interruption, M(5)), // at a prompt's time: the earlier prompt's
                new(SessionEventKind.Question, M(6)),
            ],
        };

        var events = SessionPromptsComposer.Compose(session, TimeZoneInfo.Utc).Prompts.Select(p => p.Events?.ToArray()).ToArray();

        events[0].ShouldBe([new PromptEventDto("question", M(1)), new PromptEventDto("interruption", M(5))]);
        events[1].ShouldBe([new PromptEventDto("question", M(6))]);
        events[2].ShouldBeNull();
        events[3].ShouldBe([new PromptEventDto("compaction", M(11))]);
    }

    [Theory]
    [InlineData(2, 1000L, null)]
    [InlineData(1, null, null)] // the two lists of prompts do not match
    [InlineData(3, null, null)]
    public void Compose_AgentWorkingTime_IsNullWhenItCannotBeTold(int values, long? first, long? second)
    {
        var session = new Session
        {
            Id = Id,
            Source = SessionSource.Claude,
            Prompts = [Prompt(0, Start), Prompt(1, null)], // the second has no time
            Timing = SessionTiming.Empty with { AgentWorkingMs = [.. Enumerable.Repeat<long?>(1000, values)] },
        };

        var dto = SessionPromptsComposer.Compose(session, TimeZoneInfo.Utc);

        dto.Prompts.Select(p => p.AgentWorkingMs).ToArray().ShouldBe([first, second]);
    }

    [Fact]
    public async Task Handle_ASessionWithoutATranscript_HasNoEventsAndNoWorkingTime()
    {
        var stored = Substitute.For<IStoredSessionPrompts>();
        stored.ReadAsync(Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<StoredPrompt>?>(
            [new StoredPrompt("claude", 0, new DateOnly(2026, 1, 10), 7)]));

        var dto = await new GetSessionPromptsQueryHandler(Substitute.For<ISessionIndex>(), stored, TimeProvider.System)
            .Handle(new GetSessionPromptsQuery(Id), TestContext.Current.CancellationToken);

        dto.Prompts.Single().Events.ShouldBeNull();
        dto.Prompts.Single().AgentWorkingMs.ShouldBeNull();
    }

    [Theory]
    [InlineData(0, 5, 4, false, null)] // the first prompt has no reply time
    [InlineData(1, null, 4, false, null)] // no time
    [InlineData(1, 5, null, false, null)] // no end of a turn
    [InlineData(1, 5, 6, false, null)] // negative
    [InlineData(1, 5, 4, true, null)] // typed while the agent was working
    [InlineData(1, 5, 5, false, 0L)]
    [InlineData(1, 5, 3, false, 120_000L)]
    public void Compose_ReplyTime_IsNullUnlessItCanBeKnown(int index, int? at, int? ended, bool queued, long? expected)
    {
        static DateTimeOffset? Minute(int? minute) => minute is { } m ? Start.AddMinutes(m) : null;

        var dto = SessionPromptsComposer.Compose(Make(Prompt(index, Minute(at), Minute(ended), queued: queued)), TimeZoneInfo.Utc);

        dto.Prompts.Single().ReplyMs.ShouldBe(expected);
    }

    [Fact]
    public void Compose_APromptWithoutATime_HasNoDay()
    {
        SessionPromptsComposer.Compose(Make(Prompt(0, null)), TimeZoneInfo.Utc).Prompts.Single().Day.ShouldBeNull();
    }

    [Fact]
    public async Task Handle_AnUnknownSession_IsNotFound()
    {
        var handler = new GetSessionPromptsQueryHandler(Substitute.For<ISessionIndex>(), NothingStored(), TimeProvider.System);

        await Should.ThrowAsync<NotFoundException>(async () => await handler.Handle(new GetSessionPromptsQuery(Id), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Handle_AKnownSession_ReturnsItsPrompts()
    {
        var index = Substitute.For<ISessionIndex>();
        index.FindAsync(Id, Arg.Any<CancellationToken>()).Returns(new ValueTask<Session?>(Make(Prompt(0, Start))));

        var dto = await new GetSessionPromptsQueryHandler(index, NothingStored(), TimeProvider.System)
            .Handle(new GetSessionPromptsQuery(Id), TestContext.Current.CancellationToken);

        dto.Prompts.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Handle_ASessionWithStoredRowsOnly_ReturnsThemWithoutTimes()
    {
        var stored = Substitute.For<IStoredSessionPrompts>();
        stored.ReadAsync(Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<StoredPrompt>?>(
            [new StoredPrompt("claude", 2, new DateOnly(2026, 1, 10), 7)]));

        var dto = await new GetSessionPromptsQueryHandler(Substitute.For<ISessionIndex>(), stored, TimeProvider.System)
            .Handle(new GetSessionPromptsQuery(Id), TestContext.Current.CancellationToken);

        dto.SessionId.ShouldBe(Id);
        dto.Source.ShouldBe("claude");
        dto.TranscriptPresent.ShouldBeFalse();
        dto.Prompts.ShouldBe([new SessionPromptDto(2, null, new DateOnly(2026, 1, 10), 7, null)]);
    }

    private static IStoredSessionPrompts NothingStored()
    {
        var stored = Substitute.For<IStoredSessionPrompts>();
        stored.ReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<StoredPrompt>?>(null));
        return stored;
    }

    [Fact]
    public void Validate_AnIdThatIsNotAGuid_IsRefused()
    {
        new GetSessionPromptsQuery("nope").Validate().ShouldNotBeNull();
    }
}
