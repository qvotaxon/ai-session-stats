using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Shouldly;

namespace SessionInsights.StatusLine.Tests;

// What the tests that run dotnet share: finding the repository, running dotnet, publishing the executable the way packaging
// does, and reading the assembly metadata the server is stamped with.
internal static class BuildSupport
{
    internal const string WebProject = "apps/backend/src/Web/SessionInsights.Web.csproj";
    internal const string StatusLineProject = "apps/statusline/src/SessionInsights.StatusLine.csproj";

    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(10);

    internal static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "SessionInsights.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
    }

    // Runs dotnet in the repository and returns its exit code and everything it printed.
    internal static (int ExitCode, string Text) Dotnet(params string[] arguments)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = RepositoryRoot(),
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info) ?? throw new InvalidOperationException("dotnet did not start.");
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        process.WaitForExit(Limit).ShouldBeTrue("dotnet did not finish in time.");
        return (process.ExitCode, standardOutput.Result + standardError.Result);
    }

    // The publish the packaging job runs for the executable, RID-specific as in the app executable's test. Returns the file.
    internal static string PublishStatusLine(string output)
    {
        var (exitCode, text) = Dotnet(
            "publish", StatusLineProject, "--configuration", "Release", "--runtime", "win-x64", "--self-contained", "true", "--output", output);
        exitCode.ShouldBe(0, text);
        var exe = Path.Combine(output, "SessionInsights.StatusLine.exe");
        File.Exists(exe).ShouldBeTrue();
        return exe;
    }

    // The AssemblyMetadata("key", "value") attributes of an assembly, read from the file without loading it.
    internal static Dictionary<string, string> ReadAssemblyMetadata(string assemblyPath)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var stamps = new Dictionary<string, string>();
        foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind != HandleKind.MemberReference)
            {
                continue;
            }

            var constructor = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
            if (constructor.Parent.Kind != HandleKind.TypeReference
                || reader.GetString(reader.GetTypeReference((TypeReferenceHandle)constructor.Parent).Name) != "AssemblyMetadataAttribute")
            {
                continue;
            }

            var blob = reader.GetBlobReader(attribute.Value);
            blob.ReadUInt16().ShouldBe((ushort)1, "A custom attribute blob starts with the prolog 0x0001.");
            stamps[blob.ReadSerializedString() ?? string.Empty] = blob.ReadSerializedString() ?? string.Empty;
        }

        return stamps;
    }
}
