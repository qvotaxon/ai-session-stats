using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;
using SessionInsights.Application.AiCalls;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Tests.Consent;
using SessionInsights.Domain.Reports;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Reports;
using SessionInsights.Infrastructure.Sessions;
using Xunit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

public sealed class ForkExclusionTests
{
    private readonly MockFileSystem fs = new();

    private ExcludedSessionsStore Store() => new(fs, Options(), NullLogger<ExcludedSessionsStore>.Instance);

    private SessionIndex Index(IExcludedSessions excluded, IReportActivity activity, ISkillAnalysisActivity? skillAnalysis = null) => new(
        [new ClaudeSessionReader(fs, Options(), NullLogger<ClaudeSessionReader>.Instance, System.TimeProvider.System, new SessionInsights.Application.Snapshots.ContributionIdBuilder())],
        excluded,
        activity,
        skillAnalysis ?? Substitute.For<ISkillAnalysisActivity>(),
        Options(),
        TimeProvider.System,
        NullLogger<SessionIndex>.Instance);

    private void WriteClaude(string id, string firstMessage)
    {
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}.jsonl",
        [
            $$$"""{"type":"user","timestamp":"{{{Ts(0)}}}","cwd":"C:\\work","origin":{"kind":"human"},"message":{"content":"{{{firstMessage}}}"}}""",
            $$$"""{"type":"assistant","timestamp":"{{{Ts(1)}}}","message":{"id":"m","model":"x","usage":{"output_tokens":1},"content":[]}}""",
        ]);
    }

    [Fact]
    public void Excluded_ids_are_persisted_and_survive_a_restart()
    {
        var id = NewId();
        Store().Add(id);

        Store().Contains(id).ShouldBeTrue();
        Store().Contains(NewId()).ShouldBeFalse();
    }

    [Fact]
    public void Excluded_id_that_cannot_be_written_is_not_recorded_and_is_written_on_the_next_try()
    {
        var first = NewId();
        var second = NewId();
        var store = Store();
        store.Add(first);
        var file = fs.AllFiles.Single(f => f.EndsWith("excluded-sessions.json", StringComparison.Ordinal));
        fs.File.SetAttributes(file, FileAttributes.ReadOnly);

        Should.Throw<UnauthorizedAccessException>(() => store.Add(second));

        store.Contains(second).ShouldBeFalse();
        store.List().ShouldBe([first]);

        fs.File.SetAttributes(file, FileAttributes.Normal);
        store.Add(second);

        Store().List().ShouldBe([first, second], ignoreOrder: true);
    }

    [Fact]
    public async Task Persisted_exclusion_hides_a_session_from_list_and_lookup()
    {
        var visible = NewId();
        var forked = NewId();
        WriteClaude(visible, "work");
        WriteClaude(forked, "work too");
        var store = Store();
        store.Add(forked);
        var index = Index(store, Substitute.For<IReportActivity>());

        var all = await index.GetAllAsync(TestContext.Current.CancellationToken);

        all.Select(s => s.Id).ShouldBe([visible]);
        (await index.FindAsync(forked, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task First_message_heuristic_hides_a_fork_that_was_never_recorded()
    {
        var fork = NewId();
        WriteClaude(fork, ReportConstants.Prompt);
        var index = Index(Store(), Substitute.For<IReportActivity>());

        (await index.GetAllAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task New_sessions_are_held_back_while_a_report_run_is_active()
    {
        var existing = NewId();
        WriteClaude(existing, "work");
        var activity = Substitute.For<IReportActivity>();
        var index = Index(Store(), activity);
        (await index.GetAllAsync(TestContext.Current.CancellationToken)).Count.ShouldBe(1);

        var newcomer = NewId();
        WriteClaude(newcomer, "something that is not the prompt");
        activity.HasActiveRun.Returns(true);
        (await index.GetAllAsync(TestContext.Current.CancellationToken)).Select(s => s.Id).ShouldBe([existing]);

        activity.HasActiveRun.Returns(false);
        (await index.GetAllAsync(TestContext.Current.CancellationToken)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task Skill_analysis_sessions_are_held_back_while_running_and_excluded_afterward()
    {
        var options = Options();
        options.Value.CopilotRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "copilot-evolve-index-test");
        options.Value.ClaudeRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "claude-evolve-index-test");
        options.Value.DataRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "si-evolve-index-test");
        var id = NewId();
        var events = System.IO.Path.Combine(options.Value.CopilotRoot, id, "events.jsonl");
        var workspace = System.IO.Path.Combine(options.Value.CopilotRoot, id, "workspace.yaml");
        WriteLines(fs, events,
        [
            Json("session.start", Ts(0), $$"""{"startTime":"{{Ts(0)}}","copilotVersion":"1.0"}"""),
            Json("user.message", Ts(1), """{"content":"Analyze requests"}"""),
        ]);
        fs.AddFile(workspace, new($"cwd: {System.Text.Json.JsonSerializer.Serialize(SkillAnalysisActivity.WorkingDirectory)}"));
        var analysis = new SkillAnalysisActivity();
        var index = new SessionIndex(
            [
                new ClaudeSessionReader(fs, options, NullLogger<ClaudeSessionReader>.Instance, System.TimeProvider.System, new SessionInsights.Application.Snapshots.ContributionIdBuilder()),
                new CopilotSessionReader(fs, options, NullLogger<CopilotSessionReader>.Instance, TimeProvider.System, new SessionInsights.Application.Snapshots.ContributionIdBuilder()),
            ],
            Substitute.For<IExcludedSessions>(),
            Substitute.For<IReportActivity>(),
            analysis,
            options,
            TimeProvider.System,
            NullLogger<SessionIndex>.Instance);

        using (analysis.BeginAnalysis())
        {
            (await index.GetAllAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();
        }

        (await index.GetAllAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Copilot_report_sessions_are_excluded_by_their_working_folder_and_other_folders_stay()
    {
        var options = Options();
        options.Value.CopilotRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "copilot-report-index-test");
        options.Value.ClaudeRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "claude-report-index-test");
        options.Value.DataRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "si-report-index-test");
        var folder = ReportActivityTracker.WorkingDirectory;
        var cwds = new List<string> { folder, folder + System.IO.Path.DirectorySeparatorChar, folder + System.IO.Path.AltDirectorySeparatorChar };
        if (OperatingSystem.IsWindows())
        {
            cwds.Add(folder.ToUpperInvariant());
        }

        var dropped = cwds.Select(_ => NewId()).ToList();
        for (var i = 0; i < cwds.Count; i++)
        {
            WriteCopilotSession(options, dropped[i], cwds[i]);
        }

        var kept = NewId();
        WriteCopilotSession(options, kept, folder + "-other");
        var index = new SessionIndex(
            [new CopilotSessionReader(fs, options, NullLogger<CopilotSessionReader>.Instance, TimeProvider.System, new SessionInsights.Application.Snapshots.ContributionIdBuilder())],
            Substitute.For<IExcludedSessions>(),
            Substitute.For<IReportActivity>(),
            Substitute.For<ISkillAnalysisActivity>(),
            options,
            TimeProvider.System,
            NullLogger<SessionIndex>.Instance);

        var all = await index.GetAllAsync(TestContext.Current.CancellationToken);

        all.Select(s => s.Id).ShouldBe([kept]);
        foreach (var id in dropped)
        {
            (await index.FindAsync(id, TestContext.Current.CancellationToken)).ShouldBeNull();
        }
    }

    private void WriteCopilotSession(IOptions<SessionInsightsOptions> options, string id, string cwd)
    {
        WriteLines(fs, System.IO.Path.Combine(options.Value.ResolveCopilotRoot(), id, "events.jsonl"),
        [
            Json("session.start", Ts(0), $$"""{"startTime":"{{Ts(0)}}","copilotVersion":"1.0"}"""),
            Json("user.message", Ts(1), """{"content":"Write the report"}"""),
        ]);
        fs.AddFile(System.IO.Path.Combine(options.Value.ResolveCopilotRoot(), id, "workspace.yaml"), new($"cwd: {System.Text.Json.JsonSerializer.Serialize(cwd)}"));
    }
}

public sealed class ReportCoordinatorTests
{
    private const string Cwd = @"C:\work\demo";
    private const string SessionTitle = "Quarterly-billing-title";
    private const string SessionRecap = "Recap-about-invoices";
    private const string FirstPrompt = "first-prompt-about-invoices";
    private const string SecondPrompt = "second-prompt-with-@notes.txt";

    private sealed class FakeRunner : IProcessRunner
    {
        public List<ProcessSpec> Calls { get; } = [];
        public Func<ProcessSpec, CancellationToken, Task<ProcessResult>> Behaviour { get; set; } =
            (_, _) => Task.FromResult(new ProcessResult(0, "# Report", string.Empty));

        public Task<ProcessResult> RunAsync(ProcessSpec spec, CancellationToken cancellationToken)
        {
            Calls.Add(spec);
            return Behaviour(spec, cancellationToken);
        }
    }

    private readonly MockFileSystem fs = new();
    private readonly FakeRunner runner = new();
    private readonly IExcludedSessions excluded = Substitute.For<IExcludedSessions>();
    private readonly ISessionIndex index = Substitute.For<ISessionIndex>();
    private readonly IExecutableLocator locator = Substitute.For<IExecutableLocator>();
    private readonly ReportActivityTracker tracker = new();
    private readonly IEvolveSessionCleanup cleanup = Substitute.For<IEvolveSessionCleanup>();
    private ICopilotReportDigestBuilder digest = new CopilotReportDigestBuilder(NullLogger<CopilotReportDigestBuilder>.Instance);

    public ReportCoordinatorTests()
    {
        fs.AddDirectory(Cwd);
        locator.Locate(Arg.Any<string>()).Returns(ci => @"C:\bin\" + ci.Arg<string>() + ".exe");
    }

    private ReportCoordinator Coordinator(TimeSpan? timeout = null, IFileSystem? system = null, ILogger<ReportCoordinator>? logger = null, IAiCallPolicy? policy = null) =>
        new(system ?? fs, index, excluded, TestAiCalls.Gate(runner, policy), locator, tracker, cleanup, digest, Options(timeout), TimeProvider.System, logger ?? NullLogger<ReportCoordinator>.Instance);

    private Session Given(SessionSource source, string title = SessionTitle, string? project = null, string recap = SessionRecap, IReadOnlyList<SkillPrompt>? prompts = null)
    {
        var session = new Session
        {
            Id = NewId(),
            Source = source,
            Cwd = Cwd,
            Title = title,
            Project = project,
            Recap = recap,
            SkillPrompts = prompts ?? [new SkillPrompt(FirstPrompt, null), new SkillPrompt(SecondPrompt, null)],
        };
        index.FindAsync(session.Id, Arg.Any<CancellationToken>()).Returns(new ValueTask<Session?>(session));
        return session;
    }

    [Fact]
    public async Task Claude_run_forks_records_the_fork_and_never_uses_allow_all_flags()
    {
        var session = Given(SessionSource.Claude);
        var forkId = NewId();
        runner.Behaviour = (_, _) => Task.FromResult(new ProcessResult(0, $$"""{"result":"# Hello","session_id":"{{forkId}}","is_error":false}""", string.Empty));
        var coordinator = Coordinator();

        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);
        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Succeeded);
        run.ForkedSessionId.ShouldBe(forkId);
        excluded.Received().Add(forkId);
        var call = runner.Calls.Single();
        call.WorkingDirectory.ShouldBe(Cwd);
        call.Arguments.ShouldBe(["-p", ReportConstants.Prompt, "--resume", session.Id, "--fork-session", "--output-format", "json", "--tools", "", "--strict-mcp-config", "--no-session-persistence", "--settings", """{"disableAllHooks":true,"cleanupPeriodDays":36500}""", "--setting-sources", "user"]);
        call.Arguments.ShouldNotContain(a => a.Contains("dangerously") || a.Contains("allow-all"));
        call.Arguments.ShouldNotContain(a => a.Contains('\n') || a.Contains('\r'));
        (await coordinator.ReadContentAsync(run, TestContext.Current.CancellationToken)).ShouldBe("# Hello");
        tracker.HasActiveRun.ShouldBeFalse();
    }

    [Fact]
    public async Task Claude_run_passes_only_the_configured_claude_config_dir()
    {
        var session = Given(SessionSource.Claude);
        var options = Options();
        options.Value.ClaudeConfigDir = @"C:\cfg\claude";
        options.Value.CopilotHome = @"C:\cfg\copilot";

        await RunAsync(options, session);

        runner.Calls.Single().Environment.ShouldNotBeNull().ShouldBe(new Dictionary<string, string> { ["CLAUDE_CONFIG_DIR"] = @"C:\cfg\claude" });
    }

    [Fact]
    public async Task Copilot_run_passes_only_the_configured_copilot_home()
    {
        var session = Given(SessionSource.Copilot);
        var options = Options();
        options.Value.ClaudeConfigDir = @"C:\cfg\claude";
        options.Value.CopilotHome = @"C:\cfg\copilot";

        await RunAsync(options, session);

        runner.Calls.Single().Environment.ShouldNotBeNull().ShouldBe(new Dictionary<string, string> { ["COPILOT_HOME"] = @"C:\cfg\copilot" });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Run_leaves_the_environment_untouched_when_the_option_is_unset_or_blank(string? value)
    {
        var session = Given(SessionSource.Claude);
        var options = Options();
        options.Value.ClaudeConfigDir = value;

        await RunAsync(options, session);

        runner.Calls.Single().Environment.ShouldBeNull();
    }

    private async Task RunAsync(IOptions<SessionInsightsOptions> options, Session session)
    {
        var coordinator = new ReportCoordinator(fs, index, excluded, TestAiCalls.Gate(runner), locator, tracker, cleanup, digest, options, TimeProvider.System, NullLogger<ReportCoordinator>.Instance);
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);
        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(SessionSource.Claude)]
    [InlineData(SessionSource.Copilot)]
    public async Task Blocked_run_fails_and_leaves_no_trace(SessionSource source)
    {
        var session = Given(source);
        var coordinator = Coordinator(policy: TestAiCalls.Blocking());
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Failed);
        run.Error.ShouldBe("The report was not started because the app may not make this AI call.");
        runner.Calls.ShouldBeEmpty();
        excluded.DidNotReceive().Add(Arg.Any<string>());
    }

    [Fact]
    public async Task Run_blocked_directly_before_the_start_fails_and_starts_nothing()
    {
        var session = Given(SessionSource.Copilot);
        var coordinator = Coordinator(policy: TestAiCalls.BlockingFromTheSecondCheck());
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Failed);
        run.Error.ShouldBe("The report was not started because the app may not make this AI call.");
        run.SavedCopy.ShouldBe(SavedCopyState.NotStarted);
        runner.Calls.ShouldBeEmpty();
        // The window of ADR-0033: the id was recorded after the first check, and no session exists to remove.
        excluded.Received(1).Add(Arg.Any<string>());
        await cleanup.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CleanupWorkingFolder>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(SessionSource.Claude)]
    [InlineData(SessionSource.Copilot)]
    public async Task Run_starts_when_the_consent_file_cannot_be_read(SessionSource source)
    {
        var session = Given(source);
        var consent = new ConsentFixture();
        consent.WriteRoot("consents.json", "{not json");
        var coordinator = Coordinator(policy: TestAiCalls.Policy(consent.Gate, consent.Service));
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        runner.Calls.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(SessionSource.Claude)]
    [InlineData(SessionSource.Copilot)]
    public async Task Run_starts_with_analysis_consent_declined_and_a_folder_flag_raised(SessionSource source)
    {
        var session = Given(source);
        var own = new OwnSessionsFixture();
        own.Fx.Versions[AnalysisConsentKinds.AiPromptAnalysis] = 1;
        (await own.Service.DeclineAsync(AnalysisConsentKinds.AiPromptAnalysis, TestContext.Current.CancellationToken))
            .ShouldBe(SessionInsights.Application.Snapshots.ConsentChangeResult.Done);
        own.Folders.Reading = OwnSessionsFixture.Raised(OwnSessionsFixture.ClaudeOtherOwner());
        var gate = new OwnSessionsConsentGate(own.Fx.Gate, own.Fx.Store, own.Folders, own.Key, NullLogger<OwnSessionsConsentGate>.Instance);
        var coordinator = Coordinator(
            policy: TestAiCalls.Policy(gate, own.Service, new OwnSessionsStatusReader(own.Folders, own.Fx.Store, own.Key)));
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        runner.Calls.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Copilot_run_records_its_session_id_before_the_process_starts()
    {
        var session = Given(SessionSource.Copilot);
        var recorded = new List<string>();
        excluded.When(x => x.Add(Arg.Any<string>())).Do(call => recorded.Add(call.Arg<string>()));
        var onTheListAtStart = false;
        runner.Behaviour = (spec, _) =>
        {
            onTheListAtStart = recorded.Contains(spec.Arguments[spec.Arguments.ToList().IndexOf("--session-id") + 1]);
            return Task.FromResult(new ProcessResult(0, "# Report", string.Empty));
        };

        await RunAsync(Options(), session);

        onTheListAtStart.ShouldBeTrue();
        recorded.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task Copilot_run_does_not_start_when_its_session_id_cannot_be_recorded(Type failureType)
    {
        var session = Given(SessionSource.Copilot);
        excluded.When(x => x.Add(Arg.Any<string>())).Do(_ => throw (Exception)Activator.CreateInstance(failureType, "secret-path")!);
        var logger = new ListLogger<ReportCoordinator>();
        var coordinator = Coordinator(logger: logger);

        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);
        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Failed);
        run.Error.ShouldBe("Could not start the report. Try again.");
        runner.Calls.ShouldBeEmpty();
        tracker.HasActiveRun.ShouldBeFalse();
        logger.AllText().ShouldNotContain(text => text.Contains("secret-path"));
        logger.Entries.ShouldContain(entry => entry.Properties.ContainsKey("ExceptionType") && Equals(entry.Properties["ExceptionType"], failureType.Name));
    }

    [Fact]
    public async Task Copilot_run_names_the_list_of_own_sessions_when_it_cannot_be_read()
    {
        var session = Given(SessionSource.Copilot);
        excluded.When(x => x.Add(Arg.Any<string>())).Do(_ => throw new ExcludedSessionsUnreadableException());
        var coordinator = Coordinator();

        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);
        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Failed);
        run.Error.ShouldBe("Could not start the report because a file that Session Insights needs cannot be read. Nothing was deleted. Repair or remove the file excluded-sessions.json, then try again.");
        runner.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Copilot_run_with_an_existing_session_id_records_nothing()
    {
        var session = Given(SessionSource.Copilot);
        cleanup.Exists(Arg.Any<string>()).Returns(true);

        await RunAsync(Options(), session);

        runner.Calls.ShouldBeEmpty();
        excluded.DidNotReceive().Add(Arg.Any<string>());
    }

    private static readonly string[] ExpectedLockdownArguments =
    [
        "--silent", "--no-custom-instructions", "--disable-builtin-mcps",
        "--disable-mcp-server", "computer-use", "--no-ask-user",
        "--available-tools=view", "--sync-session=off", "--disallow-temp-dir",
        "--deny-tool", "shell", "--deny-tool", "write", "--deny-tool", "read",
        "--deny-tool", "url", "--deny-tool", "memory",
    ];

    private static readonly string[] ExpectedRemovedEnvironment =
    [
        "COPILOT_ALLOW_ALL", "COPILOT_ASSISTED_APPROVAL", "COPILOT_PLAN_THEN_AUTOPILOT",
        "GITHUB_COPILOT_PROMPT_MODE_EXTENSIONS", "GITHUB_COPILOT_PROMPT_MODE_REPO_HOOKS",
        "GITHUB_COPILOT_PROMPT_MODE_WORKSPACE_MCP", "COPILOT_SKILLS_DIRS", "COPILOT_CUSTOM_INSTRUCTIONS_DIRS",
        "COPILOT_OTEL_ENABLED", "COPILOT_OTEL_FILE_EXPORTER_PATH", "OTEL_EXPORTER_OTLP_ENDPOINT",
        "COPILOT_ENABLE_INTERRUPTED_SESSION_RESTORE",
    ];

    private void AssertNoCleanup() =>
        cleanup.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CleanupWorkingFolder>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());

    private async Task<(ReportRun Run, Session Session)> RunCopilotAsync()
    {
        var session = Given(SessionSource.Copilot);
        var coordinator = Coordinator();
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);
        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);
        return (run, session);
    }

    [Fact]
    public async Task Copilot_run_starts_a_fresh_session_with_the_lockdown_arguments_and_a_generated_id()
    {
        var (run, session) = await RunCopilotAsync();
        var call = runner.Calls.Single();

        run.Status.ShouldBe(ReportStatus.Succeeded);
        run.Forked.ShouldBeFalse();
        call.Arguments.Count.ShouldBe(21);
        call.Arguments.Take(19).ShouldBe(ExpectedLockdownArguments);
        call.Arguments[19].ShouldBe("--session-id");
        SessionIdFormat.IsValid(call.Arguments[20]).ShouldBeTrue();
        string.Equals(call.Arguments[20], session.Id, StringComparison.OrdinalIgnoreCase).ShouldBeFalse();
        call.Arguments.ShouldNotContain("-p");
        call.Arguments.ShouldNotContain("-s");
        call.Arguments.ShouldNotContain(argument => argument.StartsWith("--resume", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Copilot_run_arguments_hold_nothing_derived_from_the_session()
    {
        var (_, session) = await RunCopilotAsync();
        var call = runner.Calls.Single();

        foreach (var argument in call.Arguments)
        {
            argument.IndexOfAny(['&', '|', '^', '<', '>', '"', '%']).ShouldBe(-1);
            argument.Any(char.IsWhiteSpace).ShouldBeFalse();
            argument.ShouldNotContain(session.Id, Case.Insensitive);
            argument.ShouldNotContain(SessionTitle);
            argument.ShouldNotContain(SessionRecap);
            argument.ShouldNotContain(FirstPrompt);
            argument.ShouldNotContain(SecondPrompt);
            argument.ShouldNotContain(Cwd, Case.Insensitive);
            argument.ShouldNotContain(ReportConstants.Prompt);
        }
    }

    [Fact]
    public async Task Copilot_run_uses_the_report_folder_never_the_session_folder_and_creates_it()
    {
        fs.Directory.Exists(ReportActivityTracker.WorkingDirectory).ShouldBeFalse();

        var (_, session) = await RunCopilotAsync();
        var call = runner.Calls.Single();

        call.WorkingDirectory.ShouldBe(ReportActivityTracker.WorkingDirectory);
        call.WorkingDirectory.ShouldNotBe(session.Cwd.ShouldNotBeNull());
        call.WorkingDirectory.ShouldNotBe(SkillAnalysisActivity.WorkingDirectory);
        fs.Directory.Exists(ReportActivityTracker.WorkingDirectory).ShouldBeTrue();
    }

    [Fact]
    public async Task Copilot_run_removes_the_inherited_copilot_variables_and_keeps_copilot_home()
    {
        var session = Given(SessionSource.Copilot);
        var options = Options();
        options.Value.CopilotHome = @"C:\cfg\copilot";

        await RunAsync(options, session);

        var call = runner.Calls.Single();
        call.RemoveEnvironment.ShouldNotBeNull().ShouldBe(ExpectedRemovedEnvironment);
        call.RemoveEnvironment.ShouldNotContain("COPILOT_HOME");
        call.RemoveEnvironment.ShouldNotContain("COPILOT_GITHUB_TOKEN");
        call.RemoveEnvironment.ShouldNotContain("GH_TOKEN");
        call.RemoveEnvironment.ShouldNotContain("GITHUB_TOKEN");
        call.Environment.ShouldNotBeNull().ShouldBe(new Dictionary<string, string> { ["COPILOT_HOME"] = @"C:\cfg\copilot" });
    }

    [Fact]
    public async Task Claude_run_removes_no_environment_and_sends_no_standard_input()
    {
        var session = Given(SessionSource.Claude);

        await RunAsync(Options(), session);

        var call = runner.Calls.Single();
        call.RemoveEnvironment.ShouldBeNull();
        call.StandardInput.ShouldBeNull();
    }

    [Fact]
    public async Task Copilot_run_sends_the_instruction_and_the_digest_on_standard_input()
    {
        await RunCopilotAsync();
        var call = runner.Calls.Single();

        var input = call.StandardInput.ShouldNotBeNull();
        input.ShouldStartWith(CopilotReportDigestBuilder.Instruction);
        input.ShouldContain(FirstPrompt);
        input.ShouldContain(SessionRecap);
        input.ShouldNotContain("@");
        input.ShouldNotContain(Cwd, Case.Insensitive);
        input.Split('\n').ShouldNotContain(ReportConstants.Prompt);
    }

    // LF, CR, NEL, line separator, paragraph separator.
    private const string LineBreaks = "\n\r\u0085\u2028\u2029";

    [Fact]
    public async Task Copilot_run_standard_input_is_the_instruction_a_blank_line_and_one_json_object_line()
    {
        var hostile = $"a{LineBreaks}b";
        var session = Given(SessionSource.Copilot, title: hostile, project: hostile, recap: hostile, prompts: [new SkillPrompt(hostile, null), new SkillPrompt(LineBreaks, null)]);
        var coordinator = Coordinator();
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        var input = runner.Calls.Single().StandardInput.ShouldNotBeNull();
        CopilotReportDigestBuilder.Instruction.ShouldNotContain("\n");
        CopilotReportDigestBuilder.Instruction.ShouldNotContain("\r");
        var parts = input.Split('\n');
        parts.Length.ShouldBe(3);
        parts[0].ShouldBe(CopilotReportDigestBuilder.Instruction);
        parts[1].ShouldBeEmpty();
        input.ShouldBe(CopilotReportDigestBuilder.Instruction + "\n\n" + parts[2]);
        parts[2].ShouldStartWith("{");
        foreach (var lineBreak in new[] { "\n", "\r", "\u0085", "\u2028", "\u2029" })
        {
            parts[2].ShouldNotContain(lineBreak);
        }

        using var document = System.Text.Json.JsonDocument.Parse(parts[2]);
        document.RootElement.ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Object);
    }

    [Theory]
    [InlineData("\uff20", "uff20")]
    [InlineData("\ufe6b", "ufe6b")]
    public async Task Copilot_run_standard_input_holds_a_look_alike_in_the_title_project_and_recap_only_as_escapes(string lookAlike, string escape)
    {
        var session = Given(SessionSource.Copilot, title: $"t{lookAlike}title", project: $"p{lookAlike}project", recap: $"r{lookAlike}recap");
        var coordinator = Coordinator();
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        var input = runner.Calls.Single().StandardInput.ShouldNotBeNull();
        input.ShouldNotContain(lookAlike);
        input.ShouldNotContain("@");
        input.All(character => character <= 0x7F).ShouldBeTrue();
        input.ShouldContain("t\\" + escape + "title");
        input.ShouldContain("p\\" + escape + "project");
        input.ShouldContain("r\\" + escape + "recap");
    }

    [Theory]
    [InlineData(Field.Title)]
    [InlineData(Field.Project)]
    [InlineData(Field.Recap)]
    public async Task Copilot_run_with_a_character_that_slips_past_the_escape_fails_before_any_process_starts(Field field)
    {
        const string secret = "SECRET\uff20path";
        digest = new CopilotReportDigestBuilder(NullLogger<CopilotReportDigestBuilder>.Instance, json => json);
        var session = field switch
        {
            Field.Title => Given(SessionSource.Copilot, title: secret),
            Field.Project => Given(SessionSource.Copilot, project: secret),
            _ => Given(SessionSource.Copilot, recap: secret),
        };
        var coordinator = Coordinator();
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Failed);
        run.Error.ShouldNotBeNull().ShouldNotContain("SECRET");
        runner.Calls.ShouldBeEmpty();
        AssertNoCleanup();
        tracker.HasActiveRun.ShouldBeFalse();
    }

    public enum Field
    {
        Title,
        Project,
        Recap,
    }

    [Fact]
    public async Task Copilot_run_with_a_refused_digest_fails_before_any_process_starts()
    {
        digest = Substitute.For<ICopilotReportDigestBuilder>();
        digest.Build(Arg.Any<Session>()).Returns(CopilotReportInput.Refused);

        var (run, _) = await RunCopilotAsync();

        run.Status.ShouldBe(ReportStatus.Failed);
        run.Error.ShouldNotBeNull().ShouldNotContain(FirstPrompt);
        runner.Calls.ShouldBeEmpty();
        AssertNoCleanup();
        tracker.HasActiveRun.ShouldBeFalse();
    }

    private static string ReportFolder => ReportActivityTracker.WorkingDirectory;

    private static string RefusalMessage => "The report working folder is not empty or cannot be read. Delete the folder named 'ai-session-stats-report' inside the system temp folder and try again.";

    private async Task AssertCopilotRunRefusedAsync(IFileSystem? system = null, ListLogger<ReportCoordinator>? logger = null)
    {
        digest = Substitute.For<ICopilotReportDigestBuilder>();
        digest.Build(Arg.Any<Session>()).Returns(new CopilotReportInput("digest"));
        var session = Given(SessionSource.Copilot);
        var coordinator = Coordinator(system: system, logger: logger);
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Failed);
        run.Error.ShouldBe(RefusalMessage);
        runner.Calls.ShouldBeEmpty();
        digest.DidNotReceive().Build(Arg.Any<Session>());
        AssertNoCleanup();
        tracker.HasActiveRun.ShouldBeFalse();
    }

    [Fact]
    public async Task Copilot_run_in_an_existing_empty_report_folder_runs_normally()
    {
        fs.AddDirectory(ReportFolder);

        var (run, _) = await RunCopilotAsync();

        run.Status.ShouldBe(ReportStatus.Succeeded);
        runner.Calls.Single().WorkingDirectory.ShouldBe(ReportFolder);
    }

    [Fact]
    public async Task Copilot_run_creates_a_missing_report_folder_and_runs_normally()
    {
        fs.Directory.Exists(ReportFolder).ShouldBeFalse();

        var (run, _) = await RunCopilotAsync();

        run.Status.ShouldBe(ReportStatus.Succeeded);
        runner.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Copilot_run_refuses_a_report_folder_holding_a_file()
    {
        fs.AddFile(fs.Path.Combine(ReportFolder, "leftover.txt"), new MockFileData("x"));

        await AssertCopilotRunRefusedAsync();
    }

    [Fact]
    public async Task Copilot_run_refuses_a_report_folder_holding_only_a_hidden_style_directory()
    {
        fs.AddDirectory(fs.Path.Combine(ReportFolder, ".github"));

        await AssertCopilotRunRefusedAsync();
    }

    [Fact]
    public async Task Copilot_run_refuses_a_report_folder_holding_a_nested_entry()
    {
        fs.AddFile(fs.Path.Combine(ReportFolder, ".github", "hooks", "hook.json"), new MockFileData("{}"));

        await AssertCopilotRunRefusedAsync();
    }

    [Fact]
    public async Task Copilot_run_refuses_a_report_folder_that_is_a_reparse_point()
    {
        fs.AddDirectory(ReportFolder);
        fs.File.SetAttributes(ReportFolder, FileAttributes.Directory | FileAttributes.ReparsePoint);

        await AssertCopilotRunRefusedAsync();
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task Copilot_run_refuses_a_report_folder_that_cannot_be_enumerated(Type failureType)
    {
        var failure = (Exception)Activator.CreateInstance(failureType, @"denied for C:\Users\name\secret").ShouldNotBeNull();
        var directory = Substitute.For<IDirectory>();
        directory.Exists(Arg.Any<string?>()).Returns(call => fs.Directory.Exists(call.Arg<string?>()));
        directory.CreateDirectory(Arg.Any<string>()).Returns(call => fs.Directory.CreateDirectory(call.Arg<string>()));
        directory.EnumerateFileSystemEntries(Arg.Any<string>()).Throws(failure);
        var system = Substitute.For<IFileSystem>();
        system.Path.Returns(fs.Path);
        system.File.Returns(fs.File);
        system.FileInfo.Returns(fs.FileInfo);
        system.DirectoryInfo.Returns(fs.DirectoryInfo);
        system.Directory.Returns(directory);

        await AssertCopilotRunRefusedAsync(system);
    }

    [Fact]
    public async Task Copilot_run_logs_only_the_entry_count_when_it_refuses()
    {
        const string entryName = "planted-entry-name.json";
        fs.AddFile(fs.Path.Combine(ReportFolder, entryName), new MockFileData("secret-contents"));
        var logger = new ListLogger<ReportCoordinator>();

        await AssertCopilotRunRefusedAsync(logger: logger);

        logger.AllText().ShouldNotContain(text => text.Contains("planted-entry") || text.Contains("secret-contents"));
        logger.Entries.ShouldContain(entry => entry.Properties.ContainsKey("EntryCount") && Equals(entry.Properties["EntryCount"], 1));
        logger.Entries.Where(entry => entry.Template.StartsWith("Report working folder", StringComparison.Ordinal))
            .ShouldNotContain(entry => entry.Message.Contains(ReportFolder, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Copilot_run_keeps_the_folder_path_out_of_the_stored_error_and_the_failure_log()
    {
        fs.AddFile(fs.Path.Combine(ReportFolder, "leftover.txt"), new MockFileData("x"));
        var logger = new ListLogger<ReportCoordinator>();

        await AssertCopilotRunRefusedAsync(logger: logger);

        var failure = logger.Entries.Single(entry => entry.Template.Contains("failed: {Reason}"));
        failure.Properties["Reason"].ShouldBeOfType<string>().ShouldNotContain(Path.GetTempPath());
        failure.Message.ShouldNotContain(Path.GetTempPath());
    }

    [Fact]
    public async Task A_missing_cli_keeps_the_configured_path_out_of_the_stored_error_and_the_failure_log()
    {
        const string configured = @"C:\Users\sentinel-user\tools\claude.exe";
        locator.Locate(configured).Returns((string?)null);
        var options = Options();
        options.Value.ClaudeCliPath = configured;
        var logger = new ListLogger<ReportCoordinator>();
        var coordinator = new ReportCoordinator(fs, index, excluded, TestAiCalls.Gate(runner), locator, tracker, cleanup, digest, options, TimeProvider.System, logger);
        var session = Given(SessionSource.Claude);
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Failed);
        run.Error.ShouldBe("CLI 'claude.exe' was not found.");
        logger.Entries.Single(entry => entry.Template.Contains("failed: {Reason}")).Message.ShouldNotContain("sentinel-user");
    }

    [Fact]
    public async Task Claude_run_ignores_the_state_of_the_report_folder()
    {
        fs.AddFile(fs.Path.Combine(ReportFolder, "leftover.txt"), new MockFileData("x"));
        var session = Given(SessionSource.Claude);
        var coordinator = Coordinator();
        runner.Behaviour = (_, _) => Task.FromResult(new ProcessResult(0, """{"result":"# Hello","session_id":"","is_error":false}""", string.Empty));

        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);
        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Succeeded);
        runner.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Copilot_run_with_an_existing_session_id_fails_before_any_process_starts()
    {
        cleanup.Exists(Arg.Any<string>()).Returns(true);

        var (run, _) = await RunCopilotAsync();

        run.Status.ShouldBe(ReportStatus.Failed);
        runner.Calls.ShouldBeEmpty();
        AssertNoCleanup();
    }

    [Fact]
    public async Task Copilot_run_removes_its_own_session_once_after_the_process_and_before_the_run_is_finished()
    {
        var order = new List<string>();
        ReportRun? started = null;
        var statusDuringCleanup = ReportStatus.Queued;
        DateTimeOffset? finishedAtDuringCleanup = DateTimeOffset.MinValue;
        var activeDuringCleanup = false;
        runner.Behaviour = (_, _) =>
        {
            order.Add("process");
            return Task.FromResult(new ProcessResult(0, "# Report", string.Empty));
        };
        cleanup.RemoveAsync(Arg.Any<string>(), Arg.Any<CleanupWorkingFolder>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                order.Add("cleanup");
                statusDuringCleanup = started.ShouldNotBeNull().Status;
                finishedAtDuringCleanup = started.FinishedAt;
                activeDuringCleanup = tracker.HasActiveRun;
                return Task.FromResult(EvolveSessionCleanupOutcome.Removed);
            });

        var session = Given(SessionSource.Copilot);
        var coordinator = Coordinator();
        started = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);
        await coordinator.ExecuteAsync(started.Id, TestContext.Current.CancellationToken);

        order.ShouldBe(["process", "cleanup"]);
        statusDuringCleanup.ShouldBe(ReportStatus.Running);
        finishedAtDuringCleanup.ShouldBeNull();
        activeDuringCleanup.ShouldBeTrue();
        started.Status.ShouldBe(ReportStatus.Succeeded);
        var generatedId = runner.Calls.Single().Arguments[20];
        await cleanup.Received(1).RemoveAsync(generatedId, CleanupWorkingFolder.Report, false, Arg.Any<CancellationToken>());
        cleanup.Received(1).Exists(generatedId);
    }

    [Fact]
    public async Task Copilot_run_removes_its_session_after_a_non_zero_exit_and_fails_the_run()
    {
        runner.Behaviour = (_, _) => Task.FromResult(new ProcessResult(3, "partial", string.Empty));

        var (run, _) = await RunCopilotAsync();
        var call = runner.Calls.Single();

        run.Status.ShouldBe(ReportStatus.Failed);
        run.ExitCode.ShouldBe(3);
        await cleanup.Received(1).RemoveAsync(call.Arguments[20], CleanupWorkingFolder.Report, false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Copilot_run_does_not_clean_up_after_a_cancel()
    {
        var session = Given(SessionSource.Copilot);
        var started = new TaskCompletionSource();
        runner.Behaviour = async (_, ct) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return new ProcessResult(0, string.Empty, string.Empty);
        };
        var coordinator = Coordinator();
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        var execution = coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        coordinator.Cancel(session.Id, run.Id);
        await execution;

        run.Status.ShouldBe(ReportStatus.Cancelled);
        AssertNoCleanup();
    }

    [Fact]
    public async Task Copilot_run_does_not_clean_up_after_a_timeout()
    {
        var session = Given(SessionSource.Copilot);
        runner.Behaviour = async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new ProcessResult(0, string.Empty, string.Empty);
        };
        var coordinator = Coordinator(TimeSpan.FromMilliseconds(50));
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Failed);
        AssertNoCleanup();
    }

    [Fact]
    public async Task Copilot_run_does_not_clean_up_after_an_io_failure_while_the_process_may_still_run()
    {
        runner.Behaviour = (_, _) => throw new System.IO.IOException("pipe broke");

        var (run, _) = await RunCopilotAsync();

        run.Status.ShouldBe(ReportStatus.Failed);
        AssertNoCleanup();
    }

    // A run that is stopped after its CLI started; the end is what the runner reports about the process.
    private async Task<ReportRun> StopAsync(SessionSource source, bool cancel, ProcessEnd end, Exception? failure = null)
    {
        var session = Given(source);
        var started = new TaskCompletionSource();
        runner.Behaviour = async (spec, ct) =>
        {
            spec.EndWatch.ShouldNotBeNull().End = end;
            started.SetResult();
            if (failure is not null)
            {
                throw failure;
            }

            await Task.Delay(Timeout.Infinite, ct);
            return new ProcessResult(0, string.Empty, string.Empty);
        };
        var coordinator = Coordinator(cancel || failure is not null ? null : TimeSpan.FromMilliseconds(50));
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);
        var execution = coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        if (cancel)
        {
            coordinator.Cancel(session.Id, run.Id);
        }

        await execution;
        return run;
    }

    private void AfterKillTheCopyIsGone(bool gone) =>
        cleanup.RemoveAfterKillAsync(Arg.Any<string>(), Arg.Any<CleanupWorkingFolder>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(gone);

    [Theory]
    [InlineData(true, true, SavedCopyState.Deleted)]
    [InlineData(true, false, SavedCopyState.NotConfirmed)]
    [InlineData(false, true, SavedCopyState.Deleted)]
    [InlineData(false, false, SavedCopyState.NotConfirmed)]
    public async Task Copilot_run_that_was_stopped_and_has_ended_is_cleaned_up_before_it_is_finished(bool cancel, bool gone, SavedCopyState expected)
    {
        var activeDuringCleanup = false;
        cleanup.RemoveAfterKillAsync(Arg.Any<string>(), Arg.Any<CleanupWorkingFolder>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            activeDuringCleanup = tracker.HasActiveRun;
            return gone;
        });

        var run = await StopAsync(SessionSource.Copilot, cancel, ProcessEnd.Ended);

        run.Status.ShouldBe(cancel ? ReportStatus.Cancelled : ReportStatus.Failed);
        run.SavedCopy.ShouldBe(expected);
        activeDuringCleanup.ShouldBeTrue();
        await cleanup.Received(1).RemoveAfterKillAsync(runner.Calls.Single().Arguments[20], CleanupWorkingFolder.Report, false, Arg.Any<CancellationToken>());
        if (!cancel)
        {
            run.Error.ShouldBe("The report run timed out. What was already sent cannot be taken back.");
        }
    }

    [Fact]
    public async Task Copilot_run_with_a_broken_connection_is_cleaned_up_when_the_process_has_ended()
    {
        AfterKillTheCopyIsGone(true);

        var run = await StopAsync(SessionSource.Copilot, cancel: false, ProcessEnd.Ended, new System.IO.IOException("pipe broke"));

        run.Status.ShouldBe(ReportStatus.Failed);
        run.SavedCopy.ShouldBe(SavedCopyState.Deleted);
    }

    [Theory]
    [InlineData(ProcessEnd.Unknown, SavedCopyState.NotConfirmed)]
    [InlineData(ProcessEnd.NotStarted, SavedCopyState.NotStarted)]
    public async Task Copilot_run_that_may_still_run_or_never_started_deletes_nothing(ProcessEnd end, SavedCopyState expected)
    {
        AfterKillTheCopyIsGone(true);

        var run = await StopAsync(SessionSource.Copilot, cancel: true, end);

        run.Status.ShouldBe(ReportStatus.Cancelled);
        run.SavedCopy.ShouldBe(expected);
        await cleanup.DidNotReceive().RemoveAfterKillAsync(Arg.Any<string>(), Arg.Any<CleanupWorkingFolder>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        AssertNoCleanup();
    }

    [Theory]
    [InlineData(EvolveSessionCleanupOutcome.Removed, SavedCopyState.Deleted)]
    [InlineData(EvolveSessionCleanupOutcome.NotFound, SavedCopyState.NotConfirmed)]
    [InlineData(EvolveSessionCleanupOutcome.Failed, SavedCopyState.NotConfirmed)]
    internal async Task Copilot_run_that_ended_normally_records_what_happened_to_its_copy(EvolveSessionCleanupOutcome outcome, SavedCopyState expected)
    {
        cleanup.RemoveAsync(Arg.Any<string>(), Arg.Any<CleanupWorkingFolder>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(outcome);

        var (run, session) = await RunCopilotAsync();

        run.Status.ShouldBe(ReportStatus.Succeeded);
        run.SavedCopy.ShouldBe(expected);
        Coordinator().Find(session.Id, run.Id).ShouldNotBeNull().SavedCopy.ShouldBe(expected);
    }

    [Fact]
    public async Task Claude_run_that_started_records_no_copy()
    {
        (await StopAsync(SessionSource.Claude, cancel: true, ProcessEnd.Ended)).SavedCopy.ShouldBeNull();
        await cleanup.DidNotReceive().RemoveAfterKillAsync(Arg.Any<string>(), Arg.Any<CleanupWorkingFolder>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Run_that_was_cancelled_in_the_queue_never_started()
    {
        var session = Given(SessionSource.Copilot);
        var coordinator = Coordinator();
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);
        coordinator.Cancel(session.Id, run.Id);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Cancelled);
        run.SavedCopy.ShouldBe(SavedCopyState.NotStarted);
        runner.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task After_a_stop_of_the_app_only_a_copilot_run_that_was_running_can_have_left_a_copy()
    {
        var queued = Given(SessionSource.Copilot);
        var before = Coordinator();
        var queuedRun = await before.StartAsync(queued.Id, TestContext.Current.CancellationToken);
        var running = new List<(string SessionId, string RunId, SavedCopyState? Expected)>();
        foreach (var (source, expected) in new (SessionSource, SavedCopyState?)[] { (SessionSource.Copilot, SavedCopyState.NotConfirmed), (SessionSource.Claude, null) })
        {
            var session = Given(source);
            var run = await before.StartAsync(session.Id, TestContext.Current.CancellationToken);
            var file = fs.AllFiles.Single(path => path.Contains(session.Id) && path.EndsWith(".json", StringComparison.Ordinal));
            fs.File.WriteAllText(file, fs.File.ReadAllText(file).Replace("\"queued\"", "\"running\"", StringComparison.Ordinal));
            running.Add((session.Id, run.Id, expected));
        }

        var after = Coordinator();

        after.Find(queued.Id, queuedRun.Id).ShouldNotBeNull().SavedCopy.ShouldBe(SavedCopyState.NotStarted);
        foreach (var (sessionId, runId, expected) in running)
        {
            var run = after.Find(sessionId, runId).ShouldNotBeNull();
            run.Status.ShouldBe(ReportStatus.Failed);
            run.SavedCopy.ShouldBe(expected);
        }
    }

    [Fact]
    public async Task Report_stored_before_the_saved_copy_was_recorded_still_loads()
    {
        var session = Given(SessionSource.Copilot);
        var run = await Coordinator().StartAsync(session.Id, TestContext.Current.CancellationToken);
        var file = fs.AllFiles.Single(path => path.Contains(session.Id) && path.EndsWith(".json", StringComparison.Ordinal));
        fs.File.WriteAllText(file, $$"""
            {
              "id": "{{run.Id}}",
              "sessionId": "{{session.Id}}",
              "version": 1,
              "status": "succeeded",
              "cli": "copilot",
              "forked": false,
              "forkedSessionId": null,
              "startedAt": "2026-10-01T10:00:00+00:00",
              "finishedAt": "2026-10-01T10:01:00+00:00",
              "durationMs": 60000,
              "exitCode": 0,
              "error": null
            }
            """);

        var loaded = Coordinator().Find(session.Id, run.Id).ShouldNotBeNull();

        loaded.Status.ShouldBe(ReportStatus.Succeeded);
        loaded.SavedCopy.ShouldBeNull();
    }

    [Fact]
    public async Task Copilot_run_captures_stdout_as_the_report_even_when_the_session_folder_is_gone()
    {
        fs.Directory.Delete(Cwd, true);
        runner.Behaviour = (_, _) => Task.FromResult(new ProcessResult(0, "  # The report \n", string.Empty));

        var session = Given(SessionSource.Copilot);
        var coordinator = Coordinator();
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);
        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Succeeded);
        (await coordinator.ReadContentAsync(run, TestContext.Current.CancellationToken)).ShouldBe("# The report");
    }

    [Fact]
    public async Task Claude_run_still_fails_when_the_session_folder_is_gone()
    {
        fs.Directory.Delete(Cwd, true);

        var session = Given(SessionSource.Claude);
        var coordinator = Coordinator();
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);
        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Failed);
        runner.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Second_run_for_the_same_session_conflicts_while_the_first_is_active()
    {
        var session = Given(SessionSource.Copilot);
        var coordinator = Coordinator();
        await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        (await Should.ThrowAsync<ConflictException>(() => coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken)))
            .Code.ShouldBe(UpdateStartGateMessages.ReportRunningCode);
    }

    [Fact]
    public async Task Versions_increment_per_session_after_a_run_finishes()
    {
        var session = Given(SessionSource.Copilot);
        var coordinator = Coordinator();
        var first = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);
        await coordinator.ExecuteAsync(first.Id, TestContext.Current.CancellationToken);

        var second = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        second.Version.ShouldBe(2);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task Claude_run_succeeds_when_its_fork_id_cannot_be_recorded(Type failureType)
    {
        var session = Given(SessionSource.Claude);
        var forkId = NewId();
        runner.Behaviour = (_, _) => Task.FromResult(new ProcessResult(0, $$"""{"result":"# Hello","session_id":"{{forkId}}","is_error":false}""", string.Empty));
        excluded.When(x => x.Add(Arg.Any<string>())).Do(_ => throw (Exception)Activator.CreateInstance(failureType, "secret-path")!);
        var logger = new ListLogger<ReportCoordinator>();
        var coordinator = Coordinator(logger: logger);

        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);
        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Succeeded);
        run.ForkedSessionId.ShouldBe(forkId);
        logger.AllText().ShouldNotContain(text => text.Contains("secret-path"));
        logger.Entries.ShouldContain(entry => entry.Properties.ContainsKey("ExceptionType") && Equals(entry.Properties["ExceptionType"], failureType.Name));
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task Stored_runs_stay_listed_when_their_fork_id_cannot_be_recorded(Type failureType)
    {
        var session = Given(SessionSource.Claude);
        runner.Behaviour = (_, _) => Task.FromResult(new ProcessResult(0, $$"""{"result":"# Hello","session_id":"{{NewId()}}","is_error":false}""", string.Empty));
        var before = Coordinator();
        var first = await before.StartAsync(session.Id, TestContext.Current.CancellationToken);
        await before.ExecuteAsync(first.Id, TestContext.Current.CancellationToken);
        excluded.When(x => x.Add(Arg.Any<string>())).Do(_ => throw (Exception)Activator.CreateInstance(failureType, "secret-path")!);
        var logger = new ListLogger<ReportCoordinator>();

        var after = Coordinator(logger: logger);
        var next = await after.StartAsync(session.Id, TestContext.Current.CancellationToken);

        after.Find(session.Id, first.Id).ShouldNotBeNull();
        next.Version.ShouldBe(2);
        logger.AllText().ShouldNotContain(text => text.Contains("secret-path"));
    }

    [Fact]
    public async Task Cancelling_a_running_run_kills_it_and_marks_it_cancelled()
    {
        var session = Given(SessionSource.Copilot);
        var started = new TaskCompletionSource();
        runner.Behaviour = async (_, ct) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return new ProcessResult(0, string.Empty, string.Empty);
        };
        var coordinator = Coordinator();
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        var execution = coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        coordinator.Cancel(session.Id, run.Id);
        await execution;

        run.Status.ShouldBe(ReportStatus.Cancelled);
        tracker.HasActiveRun.ShouldBeFalse();
    }

    [Fact]
    public async Task Cancelling_a_finished_run_conflicts()
    {
        var session = Given(SessionSource.Copilot);
        var coordinator = Coordinator();
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);
        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        Should.Throw<ConflictException>(() => coordinator.Cancel(session.Id, run.Id));
    }

    [Fact]
    public async Task A_run_that_exceeds_the_timeout_fails()
    {
        var session = Given(SessionSource.Copilot);
        runner.Behaviour = async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new ProcessResult(0, string.Empty, string.Empty);
        };
        var coordinator = Coordinator(TimeSpan.FromMilliseconds(50));
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Failed);
        run.Error.ShouldNotBeNull().ShouldContain("timed out");
    }

    [Fact]
    public async Task Runs_active_at_shutdown_become_failed_interrupted_on_restart()
    {
        var session = Given(SessionSource.Copilot);
        var before = Coordinator();
        var run = await before.StartAsync(session.Id, TestContext.Current.CancellationToken);

        var after = Coordinator();

        var reloaded = after.Find(session.Id, run.Id).ShouldNotBeNull();
        reloaded.Status.ShouldBe(ReportStatus.Failed);
        reloaded.Error.ShouldBe("interrupted");
    }

    [Fact]
    public async Task Starting_a_run_for_an_unknown_or_excluded_session_is_not_found()
    {
        index.FindAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ValueTask<Session?>((Session?)null));

        await Should.ThrowAsync<NotFoundException>(() => Coordinator().StartAsync(NewId(), TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("1; calc.exe")]
    [InlineData("--resume")]
    public async Task Non_guid_session_ids_are_rejected_before_any_process_is_built(string id)
    {
        await Should.ThrowAsync<RequestValidationException>(() => Coordinator().StartAsync(id, TestContext.Current.CancellationToken));
        runner.Calls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task A_start_whose_status_cannot_be_saved_keeps_no_run_and_starts_no_cli(Type failureType)
    {
        var session = Given(SessionSource.Copilot);
        var files = new RefusingFiles(fs, failureType) { RefusesWrite = write => write == 1 };
        var coordinator = Coordinator(system: files.System);

        await Should.ThrowAsync(() => coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken), failureType);

        coordinator.List(session.Id).ShouldBeEmpty();
        coordinator.Queue.TryRead(out _).ShouldBeFalse();
        tracker.HasActiveRun.ShouldBeFalse();
        runner.Calls.ShouldBeEmpty();

        var next = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);
        await coordinator.ExecuteAsync(next.Id, TestContext.Current.CancellationToken);

        next.Version.ShouldBe(1);
        next.Status.ShouldBe(ReportStatus.Succeeded);
        tracker.HasActiveRun.ShouldBeFalse();
    }

    [Theory]
    [InlineData(typeof(IOException), 2)]
    [InlineData(typeof(UnauthorizedAccessException), 2)]
    [InlineData(typeof(IOException), 3)]
    [InlineData(typeof(UnauthorizedAccessException), 3)]
    public async Task A_run_keeps_its_result_when_a_later_status_write_fails(Type failureType, int refusedWrite)
    {
        var session = Given(SessionSource.Copilot);
        var files = new RefusingFiles(fs, failureType) { RefusesWrite = write => write == refusedWrite };
        var coordinator = Coordinator(system: files.System);
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Succeeded);
        (await coordinator.ReadContentAsync(run, TestContext.Current.CancellationToken)).ShouldBe("# Report");
        tracker.HasActiveRun.ShouldBeFalse();
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task A_failed_run_ends_as_failed_when_its_last_status_write_fails(Type failureType)
    {
        var session = Given(SessionSource.Copilot);
        runner.Behaviour = (_, _) => Task.FromResult(new ProcessResult(1, string.Empty, string.Empty));
        var files = new RefusingFiles(fs, failureType) { RefusesWrite = write => write == 3 };
        var coordinator = Coordinator(system: files.System);
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Failed);
        tracker.HasActiveRun.ShouldBeFalse();
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task A_cancelled_run_ends_as_cancelled_when_its_last_status_write_fails(Type failureType)
    {
        var session = Given(SessionSource.Copilot);
        var files = new RefusingFiles(fs, failureType) { RefusesWrite = write => write == 2 };
        var coordinator = Coordinator(system: files.System);
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);
        coordinator.Cancel(session.Id, run.Id);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        run.Status.ShouldBe(ReportStatus.Cancelled);
        tracker.HasActiveRun.ShouldBeFalse();
    }

    [Theory]
    [InlineData(typeof(IOException), 2)]
    [InlineData(typeof(UnauthorizedAccessException), 2)]
    [InlineData(typeof(IOException), 3)]
    [InlineData(typeof(UnauthorizedAccessException), 3)]
    public async Task The_worker_runs_the_next_queued_run_after_a_failed_status_write(Type failureType, int refusedWrite)
    {
        var first = Given(SessionSource.Copilot);
        var second = Given(SessionSource.Copilot);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.Behaviour = (_, _) =>
        {
            if (runner.Calls.Count == 2)
            {
                secondStarted.TrySetResult();
            }

            return Task.FromResult(new ProcessResult(0, "# Report", string.Empty));
        };
        // Writes 1 and 2 queue both runs, so the first run's "running" and "finished" writes are 3 and 4.
        var files = new RefusingFiles(fs, failureType) { RefusesWrite = write => write == refusedWrite + 1 };
        var coordinator = Coordinator(system: files.System);
        await coordinator.StartAsync(first.Id, TestContext.Current.CancellationToken);
        await coordinator.StartAsync(second.Id, TestContext.Current.CancellationToken);
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(ReportCoordinator)).Returns(coordinator);
        var readiness = new ApplicationReadiness();
        readiness.MarkReady();
        using var worker = new ReportWorker(services, readiness, NullLogger<ReportWorker>.Instance);

        await worker.StartAsync(TestContext.Current.CancellationToken);
        await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await worker.StopAsync(TestContext.Current.CancellationToken);

        runner.Calls.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task A_stored_run_that_cannot_be_updated_is_listed_as_interrupted(Type failureType)
    {
        var session = Given(SessionSource.Copilot);
        var run = await Coordinator().StartAsync(session.Id, TestContext.Current.CancellationToken);
        var files = new RefusingFiles(fs, failureType) { RefusesWrite = _ => true };

        var after = Coordinator(system: files.System);

        var reloaded = after.Find(session.Id, run.Id).ShouldNotBeNull();
        reloaded.Status.ShouldBe(ReportStatus.Failed);
        reloaded.Error.ShouldBe("interrupted");
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task A_stored_run_that_cannot_be_read_does_not_hide_the_other_runs(Type failureType)
    {
        var broken = Given(SessionSource.Copilot);
        var readable = Given(SessionSource.Copilot);
        var before = Coordinator();
        await before.StartAsync(broken.Id, TestContext.Current.CancellationToken);
        var run = await before.StartAsync(readable.Id, TestContext.Current.CancellationToken);
        var files = new RefusingFiles(fs, failureType) { RefusesRead = path => path.Contains(broken.Id, StringComparison.OrdinalIgnoreCase) };

        var after = Coordinator(system: files.System);

        after.Find(readable.Id, run.Id).ShouldNotBeNull();
        after.List(broken.Id).ShouldBeEmpty();
    }
}

/// <summary>A file system over a <see cref="MockFileSystem"/> that refuses chosen status writes (counted from 1) and status reads.</summary>
internal sealed class RefusingFiles
{
    private int statusWrites;

    public RefusingFiles(MockFileSystem fs, Type failureType)
    {
        // The message names a path, as Windows does, so a test can show that it never reaches the log.
        Failure = (Exception)Activator.CreateInstance(failureType, @"Access to 'C:\Users\sentinel-user-4f2a\data\v1.json' is denied.")!;
        var file = Substitute.For<IFile>();
        file.Exists(Arg.Any<string?>()).Returns(call => fs.File.Exists(call.Arg<string?>()));
        file.GetAttributes(Arg.Any<string>()).Returns(call => fs.File.GetAttributes(call.Arg<string>()));
        file.ReadAllText(Arg.Any<string>()).Returns(call => RefusesRead(call.Arg<string>()) ? throw Failure : fs.File.ReadAllText(call.Arg<string>()));
        file.ReadAllTextAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => fs.File.ReadAllTextAsync(call.Arg<string>(), call.Arg<CancellationToken>()));
        file.WriteAllTextAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call => fs.File.WriteAllTextAsync(call.ArgAt<string>(0), call.ArgAt<string?>(1), call.Arg<CancellationToken>()));
        file.When(f => f.WriteAllText(Arg.Any<string>(), Arg.Any<string?>())).Do(call =>
        {
            if (RefusesWrite(Interlocked.Increment(ref statusWrites)))
            {
                throw Failure;
            }

            fs.File.WriteAllText(call.ArgAt<string>(0), call.ArgAt<string?>(1));
        });
        System = Substitute.For<IFileSystem>();
        System.Path.Returns(fs.Path);
        System.Directory.Returns(fs.Directory);
        System.File.Returns(file);
    }

    public IFileSystem System { get; }

    public Exception Failure { get; }

    public Func<int, bool> RefusesWrite { get; init; } = _ => false;

    public Func<string, bool> RefusesRead { get; init; } = _ => false;
}
