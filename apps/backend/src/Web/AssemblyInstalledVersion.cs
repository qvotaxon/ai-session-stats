using System.Reflection;
using SessionInsights.Application.Common;

namespace SessionInsights.Web;

/// <summary>The installed version, read from the assembly's informational version and cut at the build metadata after '+'.</summary>
public sealed class AssemblyInstalledVersion(Assembly assembly) : IInstalledVersion
{
    public string Value { get; } = Cut(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);

    public static string Cut(string informationalVersion) => informationalVersion.Split('+')[0];
}
