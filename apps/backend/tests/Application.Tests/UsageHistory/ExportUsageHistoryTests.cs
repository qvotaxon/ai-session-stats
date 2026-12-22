using System;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.UsageHistory;

/// <summary>The export download: the copy of #553 as an indented JSON file named after the local date (#554, D7).</summary>
public sealed class ExportUsageHistoryTests
{
    private readonly IUsageHistoryExport _export = Substitute.For<IUsageHistoryExport>();

    private ValueTask<UsageHistoryExportFile> HandleAsync(TimeProvider clock) =>
        new ExportUsageHistoryQueryHandler(_export, clock).Handle(new ExportUsageHistoryQuery(), CancellationToken.None);

    [Fact]
    public async Task ExportFileName_UsesLocalDate()
    {
        _export.BuildAsync(Arg.Any<CancellationToken>()).Returns(new JsonObject());
        // 23:30 on 2026-12-21 at UTC-05:00 is 04:30 on 2026-12-22 in UTC: the name must carry the local day.
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 22, 4, 30, 0, TimeSpan.Zero), TimeSpan.FromHours(-5));
        clock.GetLocalNow().Day.ShouldBe(21, "the local date differs from the UTC date");

        var file = await HandleAsync(clock);

        file.FileName.ShouldBe("usage-history-export-2026-12-21.json");
    }

    [Fact]
    public async Task Export_Content_IsTheIndentedUtf8CopyWithoutByteOrderMark()
    {
        _export.BuildAsync(Arg.Any<CancellationToken>()).Returns(new JsonObject { ["schemaVersion"] = 1, ["rows"] = new JsonArray() });
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero), TimeSpan.Zero);

        var file = await HandleAsync(clock);

        file.Content.Length.ShouldBeGreaterThan(0);
        file.Content[0].ShouldBe((byte)'{', "no byte order mark");
        var text = Encoding.UTF8.GetString(file.Content);
        text.ShouldContain(Environment.NewLine, customMessage: "the copy is indented, ADR-0021 decision 8");
        JsonNode.Parse(text)!["schemaVersion"]!.GetValue<int>().ShouldBe(1);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task Export_BuildThrowsIo_ThrowsConflictExportFailed(Type exception)
    {
        _export.BuildAsync(Arg.Any<CancellationToken>()).ThrowsAsync((Exception)Activator.CreateInstance(exception, "C:\\secret\\month.jsonl")!);
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero), TimeSpan.Zero);

        var thrown = await Should.ThrowAsync<ConflictException>(async () => await HandleAsync(clock));

        thrown.Code.ShouldBe(UsageHistoryCodes.ExportFailed);
        thrown.Message.ShouldBe("The copy could not be made. A file could not be read.");
        thrown.Message.ShouldNotContain("secret");
    }

    [Fact]
    public async Task Export_BuildThrowsOther_Escapes()
    {
        _export.BuildAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("boom"));
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero), TimeSpan.Zero);

        await Should.ThrowAsync<InvalidOperationException>(async () => await HandleAsync(clock));
    }

    private sealed class FixedClock(DateTimeOffset now, TimeSpan offset) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("test", offset, "test", "test");
    }
}
