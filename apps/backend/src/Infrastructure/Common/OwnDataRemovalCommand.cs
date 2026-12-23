using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Text.Json;
using System.Threading;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Common;

/// <summary>
/// The one-shot mode the uninstaller runs (<c>SessionInsights.Web.exe --remove-own-data</c>, issue #597), without starting the web
/// host: it removes Session Insights' own files from a configured data root and says what happened in one line of ASCII JSON. The exit
/// code tells the caller; the uninstall goes on either way.
/// </summary>
public static class OwnDataRemovalCommand
{
    public const string Flag = "--remove-own-data";

    /// <summary>Nothing to do, or everything removed.</summary>
    public const int Done = 0;

    /// <summary>Something stayed, or the folder was not reachable.</summary>
    public const int NotRemoved = 1;

    public const int Unexpected = 3;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Line(string Result, string? Folder, IReadOnlyList<string> Left);

    public static int Run(SessionInsightsOptions options, TextWriter output)
    {
        var fs = new FileSystem();

        // The data root without a configured value is the default folder.
        var defaultFolder = new SessionInsightsOptions().ResolveDataRoot();
        return Run(fs, options, defaultFolder, new EntryLinks(fs), Thread.Sleep, output);
    }

    internal static int Run(
        IFileSystem fs, SessionInsightsOptions options, string defaultFolder, IEntryLinks links, Action<TimeSpan> wait, TextWriter output)
    {
        try
        {
            var result = new OwnDataRemoval(fs, options, defaultFolder, links, wait).Run();
            var outcome = JsonNamingPolicy.CamelCase.ConvertName(result.Outcome.ToString());

            // The default encoder escapes every character outside ASCII, so no console code page can change a name.
            output.WriteLine(JsonSerializer.Serialize(new Line(outcome, result.Folder, result.Left), Json));
            return result.Outcome is OwnDataRemovalOutcome.NotConfigured or OwnDataRemovalOutcome.Removed ? Done : NotRemoved;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The edge of a one-shot process: the type only, because a message can hold a path and a stack trace would go to the log.
            output.WriteLine(JsonSerializer.Serialize(new { result = "unexpected", error = ex.GetType().Name }, Json));
            return Unexpected;
        }
    }
}
