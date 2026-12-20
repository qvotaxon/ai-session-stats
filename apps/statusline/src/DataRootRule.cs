using System;
using System.IO;

namespace SessionInsights.StatusLine;

// The data root, by the server's rule (SessionInsightsOptions.ResolveDataRoot): the SessionInsights__DataRoot value unless it
// is empty or whitespace, else <local application data folder>\SessionInsights. The folder is passed in so a test never
// reaches the real one, and it is the known folder, not the LOCALAPPDATA variable, as on the server (Q5 of #537).
internal static class DataRootRule
{
    internal static string Resolve(string? variable, Func<string> localApplicationData) =>
        string.IsNullOrWhiteSpace(variable) ? Path.Combine(localApplicationData(), "SessionInsights") : variable;
}
