using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

public sealed class InsightsNoticesTests
{
    private const string Folder = @"D:\data\insights";
    private const string NoticesPath = Folder + @"\notices.json";
    private const string Copy = "insights.corrupt-20261229T101500Z.db";
    private static readonly DateTimeOffset Start = new(2026, 12, 29, 10, 15, 0, TimeSpan.Zero);

    private readonly MockFileSystem fs = new(new Dictionary<string, MockFileData>(), @"C:\work");
    private readonly ISnapshotFolderAccess access = Substitute.For<ISnapshotFolderAccess>();
    private readonly Clock clock = new();

    public InsightsNoticesTests() => access.TryRestrictToCurrentUser(Arg.Any<string>()).Returns(true);

    [Fact]
    public void Record_WritesIdEventFileAndTime_AndNothingElse()
    {
        var notice = Notices().Record(InsightsNoticeEvent.Renamed, Copy);

        notice.ShouldBe(new InsightsNotice(notice.Id, InsightsNoticeEvent.Renamed, Copy, Start, AcknowledgedAt: null));
        notice.Id.ShouldNotBeNullOrWhiteSpace();
        Notices().List().ShouldHaveSingleItem().ShouldBe(notice);
        var stored = Stored();
        stored["schemaVersion"]!.GetValue<int>().ShouldBe(1);
        stored.Select(property => property.Key).ShouldBe(["schemaVersion", "insightsNotices"], ignoreOrder: true);
        stored["insightsNotices"]![0]!.AsObject().Select(property => property.Key)
            .ShouldBe(["id", "event", "file", "recordedAt"], ignoreOrder: true);
        access.Received().TryRestrictToCurrentUser(Folder);
    }

    [Theory]
    [InlineData(0, "renamed")]
    [InlineData(1, "deleted")]
    [InlineData(2, "newer-noticed")]
    [InlineData(3, "unreadable-noticed")]
    public void Record_EachEvent_IsStoredUnderItsNameAndReadBack(int value, string name)
    {
        var noticeEvent = (InsightsNoticeEvent)value;

        Notices().Record(noticeEvent, "insights.db");

        Stored()["insightsNotices"]![0]!["event"]!.GetValue<string>().ShouldBe(name);
        Notices().List().ShouldHaveSingleItem().Event.ShouldBe(noticeEvent);
    }

    [Fact]
    public void Acknowledge_SetsItsTimeOnceAndKeepsTheRecordedTime()
    {
        var notice = Notices().Record(InsightsNoticeEvent.Renamed, Copy);
        var other = Notices().Record(InsightsNoticeEvent.Deleted, "insights.db");
        clock.Now = Start.AddDays(1);

        Notices().Acknowledge(notice.Id).ShouldBeTrue();
        clock.Now = Start.AddDays(2);
        Notices().Acknowledge(notice.Id).ShouldBeTrue();

        Notices().List().ShouldBe([notice with { AcknowledgedAt = Start.AddDays(1) }, other]);
        Notices().Acknowledge("no such id").ShouldBeFalse();
    }

    [Fact]
    public void RemoveExpired_FileStillThere_KeepsTheNoticeAsItIs()
    {
        fs.AddFile(Folder + @"\" + Copy, new MockFileData("x"));
        var notice = Notices().Record(InsightsNoticeEvent.Renamed, Copy);
        Notices().Acknowledge(notice.Id);
        var before = fs.File.ReadAllText(NoticesPath);
        clock.Now = Start.AddYears(3);

        Notices().RemoveExpired();

        fs.File.ReadAllText(NoticesPath).ShouldBe(before);
    }

    [Fact]
    public void RemoveExpired_FileGoneAndAcknowledged_RemovesTheNoticeAndWithTheLastOneTheFile()
    {
        var first = Notices().Record(InsightsNoticeEvent.Renamed, Copy);
        var second = Notices().Record(InsightsNoticeEvent.Deleted, "insights.db");
        Notices().Acknowledge(first.Id);

        Notices().RemoveExpired();

        Notices().List().ShouldHaveSingleItem().Id.ShouldBe(second.Id);
        Notices().Acknowledge(second.Id);
        Notices().RemoveExpired();
        fs.File.Exists(NoticesPath).ShouldBeFalse();
    }

    [Theory]
    [InlineData("2027-12-29T23:00:00Z", true)]
    [InlineData("2027-12-30T00:00:00Z", false)]
    public void RemoveExpired_FileGoneAndNotAcknowledged_GoesAfter12Months(string now, bool stays)
    {
        Notices().Record(InsightsNoticeEvent.Deleted, "insights.db");
        clock.Now = DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture);

        Notices().RemoveExpired();

        fs.File.Exists(NoticesPath).ShouldBe(stays);
    }

    [Fact]
    public void Rewrite_KeepsWhatANewerVersionAdded()
    {
        fs.AddFile(NoticesPath, new MockFileData("""
            {"schemaVersion":7,"later":{"a":1},"insightsNotices":[
              {"id":"n1","event":"something-new","file":"insights.db","recordedAt":"2026-12-28T00:00:00Z","extra":"kept"}]}
            """));

        Notices().Record(InsightsNoticeEvent.Renamed, Copy);

        var stored = Stored();
        stored["schemaVersion"]!.GetValue<int>().ShouldBe(7);
        stored["later"]!["a"]!.GetValue<int>().ShouldBe(1);
        stored["insightsNotices"]!.AsArray().Count.ShouldBe(2);
        stored["insightsNotices"]![0]!["extra"]!.GetValue<string>().ShouldBe("kept");
        // An event of a newer version is kept but not listed, and leaves by the same rule.
        Notices().List().ShouldHaveSingleItem().File.ShouldBe(Copy);
        clock.Now = Start.AddYears(2);
        Notices().RemoveExpired();
        fs.File.Exists(NoticesPath).ShouldBeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"insightsNotices\":[{\"id\":\"n1\"")]
    [InlineData("""{"insightsNotices":"x","schemaVersion":1}""")]
    [InlineData("""{"insightsNotices":[],"insightsNotices":[]}""")]
    [InlineData("""{"insightsNotices":[1,{"id":"n1"},{"id":2,"file":"insights.db","recordedAt":"2026-12-28T00:00:00Z"}]}""")]
    [InlineData("[]")]
    public void Record_DamagedRecord_StartsAgainEmpty(string content)
    {
        fs.AddFile(NoticesPath, new MockFileData(content));

        var notice = Notices().Record(InsightsNoticeEvent.Renamed, Copy);

        Notices().List().ShouldHaveSingleItem().ShouldBe(notice);
        Stored()["insightsNotices"]!.AsArray().Count.ShouldBe(1);
    }

    [Fact]
    public void Record_AnotherProgramsFileUnderTheName_IsSetAsideNotOverwritten()
    {
        const string Theirs = """{"notices":[]}""";
        fs.AddFile(NoticesPath, new MockFileData(Theirs));

        Notices().Record(InsightsNoticeEvent.Renamed, Copy);

        fs.AllFiles.Where(path => !path.EndsWith(@"\notices.json", StringComparison.Ordinal))
            .Select(fs.File.ReadAllText).ShouldBe([Theirs]);
    }

    [Fact]
    public void Record_RecordInUse_FailsAndLeavesItUnchanged()
    {
        var held = new MockFileData("""{"insightsNotices":[],"schemaVersion":1}""") { AllowedFileShare = FileShare.None };
        fs.AddFile(NoticesPath, held);

        Should.Throw<IOException>(() => Notices().Record(InsightsNoticeEvent.Renamed, Copy));

        held.AllowedFileShare = FileShare.ReadWrite;
        fs.File.ReadAllText(NoticesPath).ShouldBe("""{"insightsNotices":[],"schemaVersion":1}""");
    }

    [Fact]
    public void Record_FolderRuleCannotBeSet_FailsAndWritesNothing()
    {
        access.TryRestrictToCurrentUser(Arg.Any<string>()).Returns(false);

        Should.Throw<IOException>(() => Notices().Record(InsightsNoticeEvent.Renamed, Copy));

        fs.AllFiles.ShouldBeEmpty();
        fs.Directory.Exists(Folder).ShouldBeFalse();
    }

    [Fact]
    public void ListAndRemove_WithoutARecord_CreateNothing()
    {
        Notices().List().ShouldBeEmpty();
        Notices().RemoveExpired();
        Notices().Acknowledge("n1").ShouldBeFalse();

        fs.Directory.Exists(Folder).ShouldBeFalse();
    }

    private InsightsNotices Notices() => new(
        fs, Options.Create(new SessionInsightsOptions { DataRoot = @"D:\data" }), access, clock, NullLogger<InsightsNotices>.Instance);

    private JsonObject Stored() => JsonNode.Parse(fs.File.ReadAllText(NoticesPath))!.AsObject();

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = Start;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
