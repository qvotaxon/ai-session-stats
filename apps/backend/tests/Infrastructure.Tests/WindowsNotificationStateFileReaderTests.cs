using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;
using SessionInsights.Application.Notifications;
using SessionInsights.Infrastructure.Notifications;
using Xunit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

public sealed class WindowsNotificationStateFileReaderTests
{
    private const string Valid = """{"windowsState":"Enabled"}""";

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class TestStream(Stream content) : FileSystemStream(content, "state.json", false);

    private sealed class CountingStream(byte[] content) : MemoryStream(content)
    {
        public int BytesRead { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = base.Read(buffer, offset, count);
            BytesRead += read;
            return read;
        }
    }

    private static FileSystemStream Open(string content) => new TestStream(new MemoryStream(Encoding.UTF8.GetBytes(content)));

    private sealed class CapturingLogger : ILogger<WindowsNotificationStateFileReader>
    {
        public List<(LogLevel Level, string Text)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception) + " " + exception));
    }

    private readonly MockFileSystem fs = new();
    private readonly CapturingLogger logger = new();

    private string StatePath => fs.Path.Combine(Options().Value.ResolveDataRoot(), "notifications-state.json");

    private WindowsNotificationStateFileReader Reader(IFileSystem? system = null) =>
        new(system ?? fs, Options(), new FixedTimeProvider(Now), logger);

    private void Put(string content, TimeSpan? age = null) =>
        fs.AddFile(StatePath, new MockFileData(content) { LastWriteTime = Now - (age ?? TimeSpan.FromSeconds(1)) });

    private void PutBytes(byte[] content, TimeSpan? age = null) =>
        fs.AddFile(StatePath, new MockFileData(content) { LastWriteTime = Now - (age ?? TimeSpan.FromSeconds(1)) });

    [Theory]
    [InlineData("Enabled", WindowsNotificationState.Enabled)]
    [InlineData("DisabledForApplication", WindowsNotificationState.DisabledForApplication)]
    [InlineData("DisabledForUser", WindowsNotificationState.DisabledForUser)]
    [InlineData("DisabledByGroupPolicy", WindowsNotificationState.DisabledByGroupPolicy)]
    [InlineData("DisabledByManifest", WindowsNotificationState.DisabledByManifest)]
    [InlineData("NotRegistered", WindowsNotificationState.NotRegistered)]
    [InlineData("Unknown", WindowsNotificationState.Unknown)]
    public void Each_closed_value_maps_through(string value, WindowsNotificationState expected)
    {
        Put($$"""{"windowsState":"{{value}}"}""");

        Reader().Read().ShouldBe(expected);
    }

    [Theory]
    [InlineData("enabled")]
    [InlineData("ENABLED")]
    [InlineData("Enabled ")]
    [InlineData(" Enabled")]
    [InlineData("disabled-for-application")]
    [InlineData("1")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("Enabled,DisabledForUser")]
    [InlineData("Enabled\u0000")]
    [InlineData("")]
    [InlineData("Blocked")]
    public void A_value_outside_the_closed_list_gives_unknown(string value)
    {
        Put(new StringBuilder("{\"windowsState\":").Append(System.Text.Json.JsonSerializer.Serialize(value)).Append('}').ToString());

        Reader().Read().ShouldBe(WindowsNotificationState.Unknown);
    }

    [Fact]
    public void A_missing_file_gives_unknown_without_a_warning()
    {
        Reader().Read().ShouldBe(WindowsNotificationState.Unknown);

        logger.Entries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"Enabled\"")]
    [InlineData("{}")]
    [InlineData("""{"windowsState":1}""")]
    [InlineData("""{"windowsState":true}""")]
    [InlineData("""{"windowsState":null}""")]
    [InlineData("""{"windowsState":["Enabled"]}""")]
    [InlineData("""{"windowsState":{"value":"Enabled"}}""")]
    [InlineData("""{"windowsstate":"Enabled"}""")]
    [InlineData("""{"other":"Enabled"}""")]
    [InlineData("""{"windowsState":"Enabled","extra":1}""")]
    [InlineData("""{"windowsState":"Enabled","windowsState":"Enabled"}""")]
    [InlineData("""{"windowsState":"Enab""")]
    [InlineData("""{"windowsState":"Enabled"}{"windowsState":"Enabled"}""")]
    [InlineData("""{"windowsState":"Enabled"} trailing""")]
    [InlineData("[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[")]
    public void A_corrupt_or_wrongly_shaped_file_gives_unknown_and_a_warning(string content)
    {
        Put(content);

        Reader().Read().ShouldBe(WindowsNotificationState.Unknown);

        logger.Entries.ShouldContain(e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public void A_file_with_a_byte_order_mark_is_read()
    {
        PutBytes([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(Valid)]);

        Reader().Read().ShouldBe(WindowsNotificationState.Enabled);
    }

    [Fact]
    public void A_file_at_the_size_cap_is_read_and_one_byte_more_is_not()
    {
        var atCap = Valid + new string(' ', 1024 - Valid.Length);
        Put(atCap);
        Reader().Read().ShouldBe(WindowsNotificationState.Enabled);

        Put(atCap + " ");

        Reader().Read().ShouldBe(WindowsNotificationState.Unknown);
        logger.Entries.ShouldContain(e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public void A_huge_file_gives_unknown_without_reading_it_whole()
    {
        var hostile = new string('Z', 5_000_000);
        var source = new CountingStream(Encoding.UTF8.GetBytes($$"""{"windowsState":"{{hostile}}"}"""));
        var unbounded = Substitute.For<IFileSystem>();
        var info = Substitute.For<IFileInfo>();
        info.Exists.Returns(true);
        info.Length.Returns(10L); // the file grew after the size check, so only the bounded read protects
        info.LastWriteTimeUtc.Returns(Now.UtcDateTime);
        unbounded.Path.Combine(Arg.Any<string>(), Arg.Any<string>()).Returns("state.json");
        unbounded.FileInfo.New("state.json").Returns(info);
        unbounded.File.Open("state.json", Arg.Any<FileMode>(), Arg.Any<FileAccess>(), Arg.Any<FileShare>())
            .Returns(_ => new TestStream(source));

        Reader(unbounded).Read().ShouldBe(WindowsNotificationState.Unknown);

        source.BytesRead.ShouldBeLessThanOrEqualTo(1025);
    }

    [Theory]
    [InlineData(0, WindowsNotificationState.Enabled)]
    [InlineData(30, WindowsNotificationState.Enabled)]
    [InlineData(60, WindowsNotificationState.Enabled)]
    [InlineData(61, WindowsNotificationState.Unknown)]
    [InlineData(3600, WindowsNotificationState.Unknown)]
    [InlineData(-2, WindowsNotificationState.Enabled)]
    [InlineData(-10, WindowsNotificationState.Unknown)]
    [InlineData(-86400, WindowsNotificationState.Unknown)]
    public void A_state_is_only_trusted_while_it_is_fresh(int ageSeconds, WindowsNotificationState expected)
    {
        Put(Valid, TimeSpan.FromSeconds(ageSeconds));

        Reader().Read().ShouldBe(expected);
    }

    [Fact]
    public void A_stale_state_gives_unknown_without_a_warning()
    {
        Put(Valid, TimeSpan.FromMinutes(5));

        Reader().Read().ShouldBe(WindowsNotificationState.Unknown);

        logger.Entries.ShouldBeEmpty();
    }

    private static IFileSystem LockedFileSystem(int failures, Func<Exception> failure, out Func<int> calls)
    {
        var locked = Substitute.For<IFileSystem>();
        var info = Substitute.For<IFileInfo>();
        info.Exists.Returns(true);
        info.Length.Returns((long)Valid.Length);
        info.LastWriteTimeUtc.Returns(Now.UtcDateTime);
        locked.Path.Combine(Arg.Any<string>(), Arg.Any<string>()).Returns("state.json");
        locked.FileInfo.New("state.json").Returns(info);
        var count = 0;
        locked.File.Open("state.json", Arg.Any<FileMode>(), Arg.Any<FileAccess>(), Arg.Any<FileShare>())
            .Returns(_ => ++count <= failures ? throw failure() : Open(Valid));
        calls = () => count;
        return locked;
    }

    [Fact]
    public void A_file_that_is_locked_once_is_read_on_the_retry()
    {
        var locked = LockedFileSystem(1, () => new IOException("locked"), out var calls);

        Reader(locked).Read().ShouldBe(WindowsNotificationState.Enabled);

        calls().ShouldBe(2);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public void A_file_that_stays_locked_or_unreadable_gives_unknown_after_one_retry(Type failure)
    {
        var locked = LockedFileSystem(int.MaxValue, () => (Exception)Activator.CreateInstance(failure, "path-detail-that-must-not-be-logged")!, out var calls);

        Reader(locked).Read().ShouldBe(WindowsNotificationState.Unknown);

        calls().ShouldBe(2);
        logger.Entries.ShouldContain(e => e.Level == LogLevel.Warning);
        logger.Entries.ShouldNotContain(e => e.Text.Contains("path-detail-that-must-not-be-logged", StringComparison.Ordinal));
    }

    [Fact]
    public void The_file_is_opened_read_only_and_tolerating_a_writer_that_replaces_it()
    {
        var spy = Substitute.For<IFileSystem>();
        var info = Substitute.For<IFileInfo>();
        info.Exists.Returns(true);
        info.Length.Returns((long)Valid.Length);
        info.LastWriteTimeUtc.Returns(Now.UtcDateTime);
        spy.Path.Combine(Arg.Any<string>(), Arg.Any<string>()).Returns("state.json");
        spy.FileInfo.New("state.json").Returns(info);
        spy.File.Open("state.json", Arg.Any<FileMode>(), Arg.Any<FileAccess>(), Arg.Any<FileShare>())
            .Returns(_ => Open(Valid));

        Reader(spy).Read().ShouldBe(WindowsNotificationState.Enabled);

        spy.File.Received(1).Open("state.json", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }

    [Fact]
    public void A_file_that_disappears_while_it_is_read_gives_unknown()
    {
        var gone = Substitute.For<IFileSystem>();
        var info = Substitute.For<IFileInfo>();
        info.Exists.Returns(true);
        info.LastWriteTimeUtc.Returns(Now.UtcDateTime);
        info.Length.Returns(_ => throw new FileNotFoundException());
        gone.Path.Combine(Arg.Any<string>(), Arg.Any<string>()).Returns("state.json");
        gone.FileInfo.New("state.json").Returns(info);

        Reader(gone).Read().ShouldBe(WindowsNotificationState.Unknown);
    }

    [Fact]
    public void Nothing_from_the_file_reaches_the_log_or_the_result()
    {
        var hostile = "SECRET-" + new string('Q', 400);
        foreach (var content in new[] { $$"""{"windowsState":"{{hostile}}"}""", hostile, $$"""{"{{hostile}}":1}""" })
        {
            Put(content);

            Reader().Read().ShouldBe(WindowsNotificationState.Unknown);
        }

        logger.Entries.ShouldNotBeEmpty();
        logger.Entries.ShouldNotContain(e => e.Text.Contains("SECRET-", StringComparison.Ordinal));
    }

    [Fact]
    public void Time_comes_from_the_injected_provider()
    {
        Put(Valid, TimeSpan.FromSeconds(1));
        var later = new WindowsNotificationStateFileReader(fs, Options(), new FixedTimeProvider(Now.AddMinutes(10)), NullLogger<WindowsNotificationStateFileReader>.Instance);

        later.Read().ShouldBe(WindowsNotificationState.Unknown);
        Reader().Read().ShouldBe(WindowsNotificationState.Enabled);
    }
}
