using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary>
/// Every NuGet package that is installed with the web app or <c>SessionInsights.Open.exe</c> has a line with a reason in
/// <c>apps/backend/shipped-packages.json</c>, so a package used only for development does not ship unnoticed. The other two shipped
/// projects are covered by <c>scripts/tests/release-packaging.tests.ps1</c>.
/// </summary>
public sealed class ShippedPackagesTests
{
    private const string BuildTool = "Microsoft.NET.ILLink.Tasks";

    [Fact]
    public void ShippedPackages_LockFilesOfTheShippedProjects_MatchTheList()
    {
        var list = ReadList(Read("shipped-packages.json"));

        List<string> problems =
        [
            .. Compare([Read("shipped-web.packages.lock.json"), Read("shipped-open.packages.lock.json")], list.Keys),
            .. MissingReasons(list),
        ];

        problems.ShouldBeEmpty(string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("\"  \"")]
    public void MissingReasons_ListedPackageWithoutAReason_NamesItAndSaysWhatToDo(string reason)
    {
        var list = ReadList($$"""{ "Explained": "The server's logger.", "Unexplained": {{reason}} }""");

        var problem = MissingReasons(list).ShouldHaveSingleItem();

        problem.ShouldStartWith("Unexplained has no reason");
        problem.ShouldContain("apps/backend/shipped-packages.json");
    }

    [Fact]
    public void ReadList_PackageListedTwice_IsRefused() =>
        Should.Throw<JsonException>(() => ReadList("""{ "Listed": "One.", "Listed": "Two." }"""));

    private static readonly JsonSerializerOptions NoDuplicates = new() { AllowDuplicateProperties = false };

    private static Dictionary<string, string?> ReadList(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, string?>>(json, NoDuplicates)!;

    private static List<string> MissingReasons(Dictionary<string, string?> list) =>
    [
        .. list.Where(line => string.IsNullOrWhiteSpace(line.Value)).Select(line =>
            $"{line.Key} has no reason in apps/backend/shipped-packages.json. Write one sentence on what the installed app needs it for."),
    ];

    [Theory]
    [InlineData("Direct")]
    [InlineData("Transitive")]
    [InlineData("CentralTransitive")]
    public void Compare_PackageNotOnTheList_NamesItAndSaysWhatToDo(string type)
    {
        var lockFile = LockFile(("net10.0", "Listed", "1.0.0", "Direct"), ("net10.0/win-x64", "Extra", "1.0.0", type));

        var problem = Compare([lockFile], ["Listed"]).ShouldHaveSingleItem();

        problem.ShouldStartWith("Extra would be installed with the app.");
        problem.ShouldContain("Add it to apps/backend/shipped-packages.json with the reason.");
    }

    [Fact]
    public void Compare_ListedPackageNoLongerThere_NamesItAndSaysWhatToDo()
    {
        var lockFile = LockFile(("net10.0", "Listed", "1.0.0", "Direct"));

        var problem = Compare([lockFile], ["Listed", "Gone"]).ShouldHaveSingleItem();

        problem.ShouldStartWith("Gone is listed");
        problem.ShouldContain("Remove its line");
    }

    [Theory]
    [InlineData("1.0.0")]
    [InlineData("2.5.0")]
    public void Compare_NewVersionOfAListedPackage_Passes(string version) =>
        Compare([LockFile(("net10.0", "Listed", version, "Direct"))], ["Listed"]).ShouldBeEmpty();

    [Fact]
    public void Compare_ProjectReferenceAndBuildTool_NeedNoLine()
    {
        var lockFile = LockFile(("net10.0", "some.project", "", "Project"), ("net10.0", BuildTool, "10.0.0", "Direct"));

        Compare([lockFile], []).ShouldBeEmpty();
    }

    /// <summary>The packages of every target section of the lock files, against the names on the list. Versions are not compared.</summary>
    private static List<string> Compare(IEnumerable<string> lockFiles, IEnumerable<string> listed)
    {
        var shipped = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var lockFile in lockFiles)
        {
            using var document = JsonDocument.Parse(lockFile);
            var packages = document.RootElement.GetProperty("dependencies").EnumerateObject()
                .SelectMany(target => target.Value.EnumerateObject())
                .Where(package => package.Value.GetProperty("type").GetString() != "Project" && package.Name != BuildTool);
            shipped.UnionWith(packages.Select(package => package.Name));
        }

        var names = new SortedSet<string>(listed, StringComparer.OrdinalIgnoreCase);
        return
        [
            .. shipped.Except(names, StringComparer.OrdinalIgnoreCase).Select(name =>
                $"{name} would be installed with the app. Used only for development? Do not reference it from a shipped project. "
                + "Needed while the app runs? Add it to apps/backend/shipped-packages.json with the reason."),
            .. names.Except(shipped, StringComparer.OrdinalIgnoreCase).Select(name =>
                $"{name} is listed in apps/backend/shipped-packages.json, but no shipped project has it any more. Remove its line."),
        ];
    }

    private static string LockFile(params (string Target, string Name, string Version, string Type)[] packages) =>
        JsonSerializer.Serialize(new
        {
            version = 2,
            dependencies = packages.GroupBy(package => package.Target).ToDictionary(
                target => target.Key,
                target => target.ToDictionary(package => package.Name, package => new { type = package.Type, resolved = package.Version })),
        });

    private static string Read(string file) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file));
}
