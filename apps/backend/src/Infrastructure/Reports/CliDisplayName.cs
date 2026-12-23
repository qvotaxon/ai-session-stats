using System.IO;

namespace SessionInsights.Infrastructure.Reports;

/// <summary>
/// The CLI setting as a failure message may show it: a bare name such as <c>claude</c> unchanged, a configured full path
/// as its file name only, because a path can hold the user name (ADR-0017, #691).
/// </summary>
internal static class CliDisplayName
{
    public static string For(string setting)
    {
        var name = Path.GetFileName(setting);
        return string.IsNullOrWhiteSpace(name) ? "configured" : name;
    }
}
