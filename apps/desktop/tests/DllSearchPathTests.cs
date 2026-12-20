using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Shouldly;
using Xunit;

namespace SessionInsights.Desktop.Tests;

// Every Windows call the library makes loads its DLL from System32 only, so a planted DLL next to the executable or in
// the working folder is never loaded. The check reads every [DllImport] in the library, private ones too, so a call
// added later is covered without a new test.
public sealed class DllSearchPathTests
{
    private const BindingFlags AllMethods =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private static MethodInfo[] PlatformCalls() =>
        typeof(Native).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(AllMethods))
            .Where(method => method.GetCustomAttribute<DllImportAttribute>() is not null)
            .ToArray();

    [Fact]
    public void The_library_has_platform_calls_to_check()
    {
        PlatformCalls().Length.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Every_platform_call_restricts_the_dll_search_path_to_system32()
    {
        var unrestricted = PlatformCalls()
            .Where(method => method.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>()?.Paths != DllImportSearchPath.System32)
            .Select(method => $"{method.DeclaringType?.FullName ?? "(no type)"}.{method.Name}")
            .ToList();

        unrestricted.ShouldBeEmpty();
    }
}
