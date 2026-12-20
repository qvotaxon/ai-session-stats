using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Shouldly;
using Xunit;

namespace SessionInsights.StatusLine.Tests;

// The stamp of the executable's hash in the server (#537, ADR-0028): the Web project stamps the SHA-256 of the file named by
// -p:StatusLineExePath as AssemblyMetadata("StatusLineExeSha256"), and a Release publish without that file fails. Both tests
// classes publish or build projects of the repository, so they belong to the PublishedBuilds collection.
[Collection(PublishedBuildsCollection.Name)]
public sealed class StampTargetTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "si-stamp-" + Guid.NewGuid().ToString("N"));

    public StampTargetTests()
    {
        Directory.CreateDirectory(folder);
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void The_stamp_is_the_sha256_of_the_file_that_the_property_names()
    {
        var exe = Path.Combine(folder, "SessionInsights.StatusLine.exe");
        File.WriteAllText(exe, "a made-up executable");

        var stamps = StampOf(extraArguments: "-p:StatusLineExePath=" + exe);

        stamps["StatusLineExeSha256"].ShouldBe(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(exe))));
    }

    [Fact]
    public void A_build_without_the_property_stamps_an_empty_value_that_never_matches_a_file()
    {
        var stamps = StampOf(extraArguments: null);

        stamps.ShouldContainKeyAndValue("StatusLineExeSha256", string.Empty);
    }

    [Fact]
    public void A_release_publish_without_the_property_fails_and_names_it()
    {
        var (exitCode, text) = BuildSupport.Dotnet("msbuild", BuildSupport.WebProject, "-t:PrepareForPublish", "-p:Configuration=Release", "-nologo", "-v:m");

        exitCode.ShouldNotBe(0, text);
        text.ShouldContain("StatusLineExePath");
    }

    [Fact]
    public void A_release_publish_with_a_property_that_names_no_file_fails()
    {
        var (exitCode, text) = BuildSupport.Dotnet(
            "msbuild", BuildSupport.WebProject, "-t:PrepareForPublish", "-p:Configuration=Release", "-p:StatusLineExePath=" + Path.Combine(folder, "missing.exe"), "-nologo", "-v:m");

        exitCode.ShouldNotBe(0, text);
        text.ShouldContain("is not an existing file");
    }

    [Fact]
    public void A_release_publish_with_an_existing_file_does_not_stop_at_the_check()
    {
        var exe = Path.Combine(folder, "SessionInsights.StatusLine.exe");
        File.WriteAllText(exe, "a made-up executable");

        var (_, text) = BuildSupport.Dotnet("msbuild", BuildSupport.WebProject, "-t:PrepareForPublish", "-p:Configuration=Release", "-p:StatusLineExePath=" + exe, "-nologo", "-v:m");

        text.ShouldNotContain("StatusLineExePath");
    }

    [Fact]
    public void A_debug_publish_does_not_need_the_property()
    {
        var (_, text) = BuildSupport.Dotnet("msbuild", BuildSupport.WebProject, "-t:PrepareForPublish", "-p:Configuration=Debug", "-nologo", "-v:m");

        text.ShouldNotContain("StatusLineExePath");
    }

    private static System.Collections.Generic.Dictionary<string, string> StampOf(string? extraArguments)
    {
        var arguments = new System.Collections.Generic.List<string>
        {
            "msbuild", BuildSupport.WebProject, "-t:StampStatusLineExeHash", "-getItem:AssemblyAttribute", "-nologo",
        };
        if (extraArguments is not null)
        {
            arguments.Add(extraArguments);
        }

        var (exitCode, text) = BuildSupport.Dotnet([.. arguments]);
        exitCode.ShouldBe(0, text);
        using var json = JsonDocument.Parse(text[text.IndexOf('{')..]);
        return json.RootElement.GetProperty("Items").GetProperty("AssemblyAttribute").EnumerateArray()
            .Where(item => item.GetProperty("Identity").GetString() == "System.Reflection.AssemblyMetadataAttribute")
            .ToDictionary(item => item.GetProperty("_Parameter1").GetString()!, item => item.GetProperty("_Parameter2").GetString()!);
    }
}

// The real thing, end to end: publish the executable the way packaging does, publish the server with that file, and read the
// stamp from the published assembly. The server is published into its own artifacts folder, so its obj and bin do not collide
// with the solution's (the Web tests build the same project), and the executable's publish uses the RID-specific pattern.
[Collection(PublishedBuildsCollection.Name)]
public sealed class PublishedStampTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "si-published-stamp-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void The_published_server_carries_the_hash_of_the_executable_that_was_published()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The published file is the Windows build.");
        var exe = BuildSupport.PublishStatusLine(Path.Combine(folder, "statusline"));
        var artifacts = Path.Combine(folder, "artifacts");

        var (exitCode, text) = BuildSupport.Dotnet(
            "publish", BuildSupport.WebProject, "--configuration", "Release", "--artifacts-path", artifacts, "-p:StatusLineExePath=" + exe);

        exitCode.ShouldBe(0, text);
        var assembly = Directory.GetFiles(Path.Combine(artifacts, "publish"), "SessionInsights.Web.dll", SearchOption.AllDirectories).Single();
        var stamps = BuildSupport.ReadAssemblyMetadata(assembly);
        stamps["StatusLineExeSha256"].ShouldBe(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(exe))));
        stamps["StatusLineScriptSha256"].ShouldBe(
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(BuildSupport.RepositoryRoot(), "apps", "backend", "src", "Web", "claude-statusline.ps1")))));
    }
}
