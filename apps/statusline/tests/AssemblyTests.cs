using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Shouldly;
using Xunit;

namespace SessionInsights.StatusLine.Tests;

public sealed class AssemblyTests
{
    [Fact]
    public void Has_no_DllImport()
    {
        var methods = typeof(AllowanceInput).Assembly
            .GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => (m.Attributes & MethodAttributes.PinvokeImpl) != 0)
            .Select(m => m.DeclaringType + "." + m.Name);

        methods.ShouldBeEmpty();
    }

    [Fact]
    public void Never_uses_the_console_output_or_error_streams()
    {
        var source = Path.Combine(RepositoryRoot(), "apps", "statusline", "src");
        foreach (var file in Directory.GetFiles(source, "*.cs", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            text.Contains("Console.Out", StringComparison.Ordinal).ShouldBeFalse(file);
            text.Contains("Console.Error", StringComparison.Ordinal).ShouldBeFalse(file);
            text.Contains("Console.Write", StringComparison.Ordinal).ShouldBeFalse(file);
            text.Contains("Console.SetOut", StringComparison.Ordinal).ShouldBeFalse(file);
        }
    }

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "SessionInsights.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
    }
}
