using System;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Terminals;
using SessionInsights.Domain.Reports;
using SessionInsights.Domain.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests;

public sealed class OpenInDesktopTests
{
    private const string Folder = @"C:\work\repo";
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private readonly ISessionIndex index = Substitute.For<ISessionIndex>();
    private readonly IReportCoordinator reports = Substitute.For<IReportCoordinator>();
    private readonly ITerminalLauncher folders = Substitute.For<ITerminalLauncher>();
    private readonly IClaudeDesktopLauncher desktop = Substitute.For<IClaudeDesktopLauncher>();

    public OpenInDesktopTests()
    {
        folders.FolderExists(Arg.Any<string>()).Returns(true);
        reports.List(Arg.Any<string>()).Returns([]);
    }

    private Session Make(SessionSource source = SessionSource.Claude, int idleMinutes = 60)
    {
        var session = new Session { Id = Guid.NewGuid().ToString("D"), Source = source, Cwd = Folder, LastActivityAt = Now.AddMinutes(-idleMinutes) };
        index.FindAsync(session.Id, Arg.Any<CancellationToken>()).Returns(new ValueTask<Session?>(session));
        return session;
    }

    private Task Run(string id, bool force = false) =>
        new OpenInDesktopCommandHandler(index, reports, folders, desktop, new FixedTime(Now))
            .Handle(new OpenInDesktopCommand(id, force), TestContext.Current.CancellationToken).AsTask();

    private void NothingOpened() => desktop.DidNotReceiveWithAnyArgs().OpenAsync(default!, default!, default);

    [Fact]
    public async Task Claude_session_opens_in_its_own_folder()
    {
        var session = Make();

        await Run(session.Id);

        await desktop.Received(1).OpenAsync(session.Id, Folder, Arg.Any<CancellationToken>());
        folders.DidNotReceiveWithAnyArgs().Launch(default!, default!, default!, default!);
    }

    [Fact]
    public async Task Copilot_session_is_refused_even_with_force()
    {
        var session = Make(SessionSource.Copilot);

        await Should.ThrowAsync<UnprocessableException>(() => Run(session.Id, force: true));

        NothingOpened();
    }

    [Fact]
    public async Task Recently_active_session_needs_force()
    {
        var session = Make(idleMinutes: 1);

        (await Should.ThrowAsync<ConflictException>(() => Run(session.Id))).Code.ShouldBe("session_active");
        NothingOpened();

        await Run(session.Id, force: true);
        await desktop.Received(1).OpenAsync(session.Id, Folder, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Running_report_blocks_even_with_force()
    {
        var session = Make();
        reports.List(session.Id).Returns([new ReportRun { Id = "r", SessionId = session.Id, Version = 1, Cli = SessionSource.Claude, Status = ReportStatus.Running }]);

        (await Should.ThrowAsync<ConflictException>(() => Run(session.Id, force: true))).Code.ShouldBeNull();

        NothingOpened();
    }

    [Fact]
    public async Task Missing_folder_is_unprocessable()
    {
        var session = Make();
        folders.FolderExists(Folder).Returns(false);

        await Should.ThrowAsync<UnprocessableException>(() => Run(session.Id));

        NothingOpened();
    }

    [Fact]
    public async Task Unknown_session_is_not_found() =>
        await Should.ThrowAsync<NotFoundException>(() => Run(Guid.NewGuid().ToString("D")));

    [Fact]
    public void Invalid_session_id_is_rejected() => new OpenInDesktopCommand("..\\x", false).Validate().ShouldNotBeNull();
}
