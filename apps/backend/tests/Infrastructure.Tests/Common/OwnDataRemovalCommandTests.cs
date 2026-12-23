using System;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Common;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Common.OwnDataRemovalFixture;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>The one line and the exit code of <c>--remove-own-data</c> (issue #597), which the uninstall script reads.</summary>
public sealed class OwnDataRemovalCommandTests
{
    private static (int ExitCode, string Line, JsonElement Json) Run(OwnDataRemovalFixture f, IFileSystem? fs = null)
    {
        var output = new StringWriter();
        var exitCode = OwnDataRemovalCommand.Run(
            fs ?? f.Fs, new SessionInsightsOptions { DataRoot = f.Root }, Default, f.Links, _ => { }, output);
        output.ToString().ShouldEndWith(Environment.NewLine);
        var line = output.ToString()[..^Environment.NewLine.Length];
        line.ShouldNotContain("\n");
        line.All(char.IsAscii).ShouldBeTrue();
        using var document = JsonDocument.Parse(line);
        return (exitCode, line, document.RootElement.Clone());
    }

    [Fact]
    public void Run_AllRemoved_ExitsWithZeroAndNamesTheFolder()
    {
        var f = new OwnDataRemovalFixture();
        f.Add("consents.json", Consents);

        var (exitCode, line, _) = Run(f);

        exitCode.ShouldBe(0);
        line.ShouldBe("""{"result":"removed","folder":"D:\\data","left":[]}""");
    }

    [Fact]
    public void Run_NotConfigured_ExitsWithZeroAndNamesNoFolder()
    {
        var f = new OwnDataRemovalFixture();
        f.Root = null!;

        var (exitCode, line, _) = Run(f);

        exitCode.ShouldBe(0);
        line.ShouldBe("""{"result":"notConfigured","folder":null,"left":[]}""");
    }

    [Fact]
    public void Run_SomethingStayed_ExitsWithOneAndNamesItInAscii()
    {
        var f = new OwnDataRemovalFixture("D:\\d\u00e4ta \u2019x\u2019");
        f.Add(@"snapshots\salt.json", Salt);
        f.Add("snapshots\\n\u00f6tes.txt", "mine");

        var (exitCode, _, json) = Run(f);

        exitCode.ShouldBe(1);
        json.GetProperty("result").GetString().ShouldBe("incomplete");
        json.GetProperty("folder").GetString().ShouldBe(f.Root);
        json.GetProperty("left").EnumerateArray().Select(e => e.GetString()).ShouldBe(["snapshots\\n\u00f6tes.txt"]);
    }

    [Fact]
    public void Run_Unreachable_ExitsWithOne()
    {
        var f = new OwnDataRemovalFixture();
        f.Root = @"Q:\data";

        var (exitCode, _, json) = Run(f);

        exitCode.ShouldBe(1);
        json.GetProperty("result").GetString().ShouldBe("unreachable");
    }

    [Fact]
    public void Run_UnexpectedFailure_ExitsWithThreeAndSaysTheTypeOnly()
    {
        var f = new OwnDataRemovalFixture();
        var fs = Substitute.For<IFileSystem>();
        fs.Path.Returns(_ => throw new InvalidOperationException(@"D:\secret"));

        var (exitCode, line, _) = Run(f, fs);

        exitCode.ShouldBe(3);
        line.ShouldBe("""{"result":"unexpected","error":"InvalidOperationException"}""");
    }
}
