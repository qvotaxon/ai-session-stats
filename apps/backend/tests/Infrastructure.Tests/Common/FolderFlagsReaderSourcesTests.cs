using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>The raised source folders per source, read once with the final path of each (issue #657). Made-up folders and volume only.</summary>
public sealed class FolderFlagsReaderSourcesTests
{
    private const string Volume = @"\\?\Volume{00000000-0000-0000-0000-000000000001}";
    private const string ClaudeRootPath = @"C:\example\claude-root";
    private const string ClaudeConfigPath = @"C:\example\claude-config";
    private const string CopilotRootPath = @"C:\example\copilot-root";
    private const string CopilotHomePath = @"C:\example\copilot-home";
    private const string Secret = @"C:\Users\someone\secret-folder-name";

    private static readonly OwnFolderInspection Own = new(OwnFolderResult.Own, Volume + @"\Users\example-user\own");

    private static SessionInsightsOptions Options() => new()
    {
        ClaudeRoot = ClaudeRootPath,
        ClaudeConfigDir = ClaudeConfigPath,
        CopilotRoot = CopilotRootPath,
        CopilotHome = CopilotHomePath,
    };

    private sealed class Inspector(Func<string, OwnFolderInspection> answer)
    {
        public List<string> Calls { get; } = [];

        public OwnFolderInspection Inspect(string path)
        {
            Calls.Add(path);
            return answer(path);
        }
    }

    private static FolderFlagsReader Reader(SessionInsightsOptions options, Inspector inspector, ListLogger<FolderFlagsReader> log) =>
        FolderFlagsReader.FromInspection(Microsoft.Extensions.Options.Options.Create(options), inspector.Inspect, _ => false, log);

    private static Inspector Answering(Dictionary<string, OwnFolderInspection> map) =>
        new(path => map.TryGetValue(path, out var found) ? found : Own);

    [Fact]
    public void ReadSources_OwnFolders_NothingRaisedAndConfirmable()
    {
        var reading = Reader(Options(), Answering([]), new ListLogger<FolderFlagsReader>()).ReadSources();

        reading.Raised.ShouldBeEmpty();
        reading.Confirmable.ShouldBeTrue();
        reading.Flags.NeedsOwnSessionsConfirmation.ShouldBeFalse();
    }

    [Fact]
    public void ReadSources_OtherOwnerConfigDir_RaisedForClaudeWithItsFinalPath()
    {
        var other = new OwnFolderInspection(OwnFolderResult.OtherOwner, Volume + @"\Users\other-user\claude");
        var reading = Reader(Options(), Answering(new() { [ClaudeConfigPath] = other }), new ListLogger<FolderFlagsReader>()).ReadSources();

        reading.Raised.ShouldBe([new RaisedSourceFolder(OwnFolderSource.Claude, OwnFolderResult.OtherOwner, other.FinalPath)]);
        reading.Confirmable.ShouldBeTrue();
        reading.Flags.NeedsOwnSessionsConfirmation.ShouldBeTrue();
    }

    [Fact]
    public void ReadSources_InheritedCopilotHomeOutsideProfile_NotRaised()
    {
        var outside = new OwnFolderInspection(OwnFolderResult.OutsideProfile, Volume + @"\Data\copilot");
        var reading = Reader(Options(), Answering(new() { [CopilotHomePath] = outside }), new ListLogger<FolderFlagsReader>()).ReadSources();

        reading.Raised.ShouldBeEmpty();
        reading.Confirmable.ShouldBeTrue();
        reading.Flags.SourceFolderOutsideProfile.ShouldBeTrue();
    }

    [Fact]
    public void ReadSources_EachDistinctPathInspectedOnce()
    {
        var options = Options();
        options.CopilotRoot = ClaudeRootPath.ToUpperInvariant();
        var inspector = Answering([]);

        Reader(options, inspector, new ListLogger<FolderFlagsReader>()).ReadSources();

        inspector.Calls.Count.ShouldBe(3);
        inspector.Calls.Distinct(StringComparer.OrdinalIgnoreCase).Count().ShouldBe(3);
    }

    [Fact]
    public void ReadSources_OnePathForBothSources_InspectedOnceAndRaisedForEach()
    {
        var options = Options();
        options.CopilotHome = ClaudeConfigPath;
        var other = new OwnFolderInspection(OwnFolderResult.OtherOwner, Volume + @"\Users\other-user\shared");
        var inspector = Answering(new() { [ClaudeConfigPath] = other });

        var reading = Reader(options, inspector, new ListLogger<FolderFlagsReader>()).ReadSources();

        inspector.Calls.Count(c => c == ClaudeConfigPath).ShouldBe(1);
        reading.Raised.ShouldBe(
        [
            new RaisedSourceFolder(OwnFolderSource.Claude, OwnFolderResult.OtherOwner, other.FinalPath),
            new RaisedSourceFolder(OwnFolderSource.Copilot, OwnFolderResult.OtherOwner, other.FinalPath),
        ]);
    }

    public static TheoryData<OwnFolderResult> Kinds => new()
    {
        OwnFolderResult.Own,
        OwnFolderResult.OutsideProfile,
        OwnFolderResult.OtherOwner,
        OwnFolderResult.OwnerUnknown,
        OwnFolderResult.NotLocal,
        OwnFolderResult.NotFullyQualified,
        OwnFolderResult.Missing,
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void ReadSources_FlagsEqualRead(OwnFolderResult kind)
    {
        var options = Options();
        var map = new Dictionary<string, OwnFolderInspection> { [ClaudeConfigPath] = new(kind, Volume + @"\x"), [CopilotRootPath] = new(kind, null) };
        var log = new ListLogger<FolderFlagsReader>();
        var reader = Reader(options, Answering(map), log);
        var legacy = new FolderFlagsReader(Microsoft.Extensions.Options.Options.Create(options), path => Answering(map).Inspect(path).Kind, _ => false, log);

        var flags = reader.ReadSources().Flags;
        var read = legacy.Read();

        flags.DataRootConfigured.ShouldBe(read.DataRootConfigured);
        flags.DataRootSynchronised.ShouldBe(read.DataRootSynchronised);
        flags.SourceOrConfigFolderConfigured.ShouldBe(read.SourceOrConfigFolderConfigured);
        flags.ProcessUserDiffersFromSourceOwner.ShouldBe(read.ProcessUserDiffersFromSourceOwner);
        flags.DataRootNetwork.ShouldBe(read.DataRootNetwork);
        flags.SourceFolderOutsideProfile.ShouldBe(read.SourceFolderOutsideProfile);
        flags.NeedsOwnSessionsConfirmation.ShouldBe(read.NeedsOwnSessionsConfirmation);
        flags.RaisedSourceFlags.ShouldBe(read.RaisedSourceFlags);
    }

    [Fact]
    public void ReadSources_RaisedFolderWithoutFinalPath_NotConfirmable()
    {
        var unopenable = new OwnFolderInspection(OwnFolderResult.NotLocal);
        var reading = Reader(Options(), Answering(new() { [CopilotRootPath] = unopenable }), new ListLogger<FolderFlagsReader>()).ReadSources();

        reading.Raised.ShouldBe([new RaisedSourceFolder(OwnFolderSource.Copilot, OwnFolderResult.NotLocal, null)]);
        reading.Confirmable.ShouldBeFalse();
    }

    [Fact]
    public void ReadSources_ProfileUnresolved_AllRaisedAndNotConfirmable()
    {
        var log = new ListLogger<FolderFlagsReader>();
        var inspector = new Inspector(_ => new OwnFolderInspection(OwnFolderResult.NotLocal, null, ProfileUnresolved: true));

        var reading = Reader(Options(), inspector, log).ReadSources();

        reading.Flags.NeedsOwnSessionsConfirmation.ShouldBeTrue();
        reading.Raised.Select(r => r.Source).Distinct().Order().ShouldBe([OwnFolderSource.Claude, OwnFolderSource.Copilot]);
        reading.Raised.ShouldAllBe(r => r.FinalPath == null);
        reading.Confirmable.ShouldBeFalse();
        log.Entries.ShouldNotBeEmpty();
        log.Entries.ShouldAllBe(e => !e.Message.Contains("example") && !e.Message.Contains("C:") && e.Exception == null);
    }

    [Fact]
    public void ReadSources_EmptyProfileAndRelativeDefaults_UnresolvedLoggedOnceAndNotConfirmable()
    {
        // With an empty profile path the derived defaults are relative; the probe refuses them before it looks at the profile.
        var log = new ListLogger<FolderFlagsReader>();
        var relative = new SessionInsightsOptions { ClaudeConfigDir = ".claude", CopilotHome = ".copilot" };
        var inspector = new Inspector(_ => new OwnFolderInspection(OwnFolderResult.NotFullyQualified));
        var reader = FolderFlagsReader.FromInspection(Microsoft.Extensions.Options.Options.Create(relative), inspector.Inspect, _ => false, log, () => string.Empty);

        var reading = reader.ReadSources();

        reading.Confirmable.ShouldBeFalse();
        reading.Raised.ShouldAllBe(r => r.FinalPath == null);
        log.Entries.Count(e => e.Message == "The user profile could not be resolved; usage history cannot be confirmed.").ShouldBe(1);
        log.Entries.ShouldAllBe(e => !e.Message.Contains(".claude") && !e.Message.Contains("C:") && e.Exception == null);
    }

    [Fact]
    public void ReadSources_MissingBelowOtherOwnerAncestor_NotConfirmable()
    {
        var missing = new OwnFolderInspection(OwnFolderResult.OtherOwner);
        var reading = Reader(Options(), Answering(new() { [ClaudeRootPath] = missing }), new ListLogger<FolderFlagsReader>()).ReadSources();

        reading.Raised.ShouldBe([new RaisedSourceFolder(OwnFolderSource.Claude, OwnFolderResult.OtherOwner, null)]);
        reading.Confirmable.ShouldBeFalse();
    }

    [Fact]
    public void ReadSources_ProbeThrowsExpected_NotConfirmableAndLogsTypeOnly()
    {
        var log = new ListLogger<FolderFlagsReader>();
        var inspector = new Inspector(_ => throw new InvalidOperationException(Secret));

        var reading = Reader(Options(), inspector, log).ReadSources();

        reading.Confirmable.ShouldBeFalse();
        reading.Flags.NeedsOwnSessionsConfirmation.ShouldBeTrue();
        log.Entries.ShouldContain(e => e.Message.Contains(nameof(InvalidOperationException)));
        log.Entries.ShouldAllBe(e => !e.Message.Contains("secret-folder-name") && !e.Message.Contains("someone") && e.Exception == null);
    }

    [Fact]
    public void ReadSources_UnexpectedException_Propagates()
    {
        var inspector = new Inspector(_ => throw new FormatException(Secret));

        Should.Throw<FormatException>(() => Reader(Options(), inspector, new ListLogger<FolderFlagsReader>()).ReadSources());
    }

    [Fact]
    public void RaisedSourceFolder_ToString_HasNoPath()
    {
        var text = new RaisedSourceFolder(OwnFolderSource.Claude, OwnFolderResult.OtherOwner, Volume + @"\Users\example-user\x").ToString();

        text.ShouldNotContain("Volume");
        text.ShouldNotContain("example-user");
    }

    [Theory]
    [InlineData(OwnFolderResult.NotFullyQualified)]
    [InlineData(OwnFolderResult.NotLocal)]
    [InlineData(OwnFolderResult.OtherOwner)]
    [InlineData(OwnFolderResult.OwnerUnknown)]
    public void OwnFolderLabels_MatchTheStartupReasons(OwnFolderResult kind) =>
        OwnFolderLabels.Kind(kind).ShouldBe(OwnFolderFailure.ReasonOf(kind));

    [Fact]
    public void OwnFolderLabels_SourcesAreTheFixedNames()
    {
        OwnFolderLabels.Source(OwnFolderSource.Claude).ShouldBe("claude");
        OwnFolderLabels.Source(OwnFolderSource.Copilot).ShouldBe("copilot");
    }
}
