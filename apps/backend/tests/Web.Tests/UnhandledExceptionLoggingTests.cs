using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Extensions.Logging;
using SessionInsights.Web.Middleware;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary>What the exception handling middleware writes to the log for an unhandled exception: the type and the top frame, never the exception object (ADR-0008).</summary>
public sealed class UnhandledExceptionLoggingTests
{
    private const string Sentinel = "sentinel-user-4f2a";

    private static readonly string KnownFrame = $"{typeof(Thrower).FullName}.{nameof(Thrower.ThrowWithPath)}";

    [Fact]
    public async Task Unhandled_exception_logs_type_and_top_frame_without_the_exception_object()
    {
        var logger = new EntryLogger();
        var middleware = new ExceptionHandlingMiddleware(_ => Thrower.ThrowWithPath(), logger);
        var context = new DefaultHttpContext();

        await middleware.InvokeAsync(context);

        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Error);
        entry.Exception.ShouldBeNull(); // an exception object would put the message and the stack trace, with file paths, in the log
        entry.Properties["ExceptionType"].ShouldBe(nameof(InvalidOperationException));
        entry.Properties["TopFrame"].ShouldBe(KnownFrame);
        entry.Message.ShouldBe($"Unhandled exception while processing request ({nameof(InvalidOperationException)} at {KnownFrame})");
        context.Response.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        AssertNoPathOrSentinel(logger);
    }

    [Fact]
    public async Task Unhandled_exception_skips_frames_without_a_declaring_type()
    {
        var logger = new EntryLogger();
        var middleware = new ExceptionHandlingMiddleware(ThrowFromDynamicMethod(), logger);

        await middleware.InvokeAsync(new DefaultHttpContext());

        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Exception.ShouldBeNull();
        entry.Properties["TopFrame"].ShouldBeOfType<string>().ShouldStartWith(typeof(ExceptionHandlingMiddleware).FullName!);
        entry.Message.ShouldStartWith($"Unhandled exception while processing request ({nameof(InvalidOperationException)} at {typeof(ExceptionHandlingMiddleware).FullName}+");
        AssertNoPathOrSentinel(logger);
    }

    [Fact]
    public void Exception_without_a_stack_trace_logs_the_type_only()
    {
        var logger = new EntryLogger();

        UnhandledExceptionLog.Write(logger, new InvalidOperationException($@"C:\Users\{Sentinel}\data\file.json"));

        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Error);
        entry.Exception.ShouldBeNull();
        entry.Properties["ExceptionType"].ShouldBe(nameof(InvalidOperationException));
        entry.Properties.ShouldNotContainKey("TopFrame");
        entry.Message.ShouldBe($"Unhandled exception while processing request ({nameof(InvalidOperationException)})");
        AssertNoPathOrSentinel(logger);
    }

    [Fact]
    public async Task Rendered_by_the_apps_message_only_sink_the_type_and_top_frame_are_visible()
    {
        // The app's File sink (and its Console sink) use the default output template, which prints the rendered message and no properties.
        var path = Path.Combine(Path.GetTempPath(), $"si-unhandled-{Guid.NewGuid():N}.log");
        try
        {
            var serilog = new LoggerConfiguration().WriteTo.File(path).CreateLogger();
            using (var factory = new SerilogLoggerFactory(serilog, dispose: true))
            {
                var middleware = new ExceptionHandlingMiddleware(_ => Thrower.ThrowWithPath(), factory.CreateLogger<ExceptionHandlingMiddleware>());
                await middleware.InvokeAsync(new DefaultHttpContext());
            }

            var line = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            line.ShouldContain($"[ERR] Unhandled exception while processing request ({nameof(InvalidOperationException)} at {KnownFrame})");
        line.ShouldNotContain(Sentinel);
        line.ShouldNotContain(@":\");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Request_without_an_exception_logs_nothing()
    {
        var logger = new EntryLogger();
        var middleware = new ExceptionHandlingMiddleware(_ => Task.CompletedTask, logger);

        await middleware.InvokeAsync(new DefaultHttpContext());

        logger.Entries.ShouldBeEmpty();
    }

    private static void AssertNoPathOrSentinel(EntryLogger logger)
    {
        var text = logger.AllText().ToList();
        text.ShouldNotContain(item => item.Contains(Sentinel, StringComparison.Ordinal));
        text.ShouldNotContain(item => item.Contains(@":\", StringComparison.Ordinal) || item.Contains(":/", StringComparison.Ordinal));
        text.ShouldNotContain(item => item.Contains(".cs", StringComparison.OrdinalIgnoreCase) || item.Contains("line ", StringComparison.Ordinal));
    }

    private static RequestDelegate ThrowFromDynamicMethod()
    {
        var method = new DynamicMethod("ThrowFromDynamicMethod", typeof(Task), [typeof(HttpContext)]);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldstr, $@"C:\Users\{Sentinel}\data\file.json");
        il.Emit(OpCodes.Newobj, typeof(InvalidOperationException).GetConstructor([typeof(string)])!);
        il.Emit(OpCodes.Throw);
        return (RequestDelegate)method.CreateDelegate(typeof(RequestDelegate));
    }

    private static class Thrower
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Task ThrowWithPath() =>
            throw new InvalidOperationException($@"C:\Users\{Sentinel}\data\file.json");
    }

    private sealed record Entry(LogLevel Level, IReadOnlyDictionary<string, object?> Properties, string Message, Exception? Exception);

    private sealed class EntryLogger : ILogger<ExceptionHandlingMiddleware>
    {
        public List<Entry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var properties = new Dictionary<string, object?>();
            if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
            {
                foreach (var pair in pairs)
                {
                    properties[pair.Key] = pair.Value;
                }
            }

            properties.Remove("{OriginalFormat}");
            Entries.Add(new Entry(logLevel, properties, formatter(state, exception), exception));
        }

        public IEnumerable<string> AllText() =>
            Entries.SelectMany(entry => new[] { entry.Message }.Concat(entry.Properties.Values.Select(value => value?.ToString() ?? string.Empty)));
    }
}
