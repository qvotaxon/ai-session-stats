using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace SessionInsights.Open;

internal enum LaunchKind
{
    Nothing,
    Startup,
    Dashboard,
}

internal sealed record LaunchTarget(LaunchKind Kind, string? Url)
{
    private static readonly LaunchTarget NothingToOpen = new(LaunchKind.Nothing, null);

    // The pure decision table. readToken runs only when the dashboard address is built.
    public static LaunchTarget Build(
        ListenerState first,
        bool healthy,
        ListenerState recheck,
        Func<string?> readToken,
        string route,
        string ownFolder)
    {
        if (first == ListenerState.Other)
        {
            return NothingToOpen;
        }

        if (first == ListenerState.None || !healthy)
        {
            return Startup(route, ownFolder);
        }

        if (recheck == ListenerState.Other)
        {
            return NothingToOpen;
        }

        if (recheck == ListenerState.None)
        {
            return Startup(route, ownFolder);
        }

        var url = $"http://{DashboardRoute.Host}:{DashboardRoute.Port}/{route}";
        var token = DataRoot.ValidToken(readToken());
        return new LaunchTarget(LaunchKind.Dashboard, token is null ? url : url + "#token=" + token);
    }

    private static LaunchTarget Startup(string route, string ownFolder)
    {
        var page = Path.Combine(ownFolder, "wwwroot", "starting.html");
        var url = FileUri(page) + "#port=" + DashboardRoute.Port.ToString(CultureInfo.InvariantCulture);
        if (route == "changelog")
        {
            url += "&path=changelog";
        }

        return new LaunchTarget(LaunchKind.Startup, url);
    }

    // A file address with the path escaped here, byte by byte. Uri.AbsoluteUri decodes an escape that is already in a
    // folder name (a folder called "A%41" would come out as "AA"), so it is not used.
    private static string FileUri(string path)
    {
        var slashes = path.Replace('\\', '/');
        var builder = new StringBuilder(slashes.StartsWith("//", StringComparison.Ordinal) ? "file:" : "file:///");
        foreach (var value in Encoding.UTF8.GetBytes(slashes))
        {
            var character = (char)value;
            if (value < 0x80 && (char.IsAsciiLetterOrDigit(character) || "/-._~!$&'()*+,;=:@".Contains(character)))
            {
                builder.Append(character);
            }
            else
            {
                builder.Append('%').Append(value.ToString("X2", CultureInfo.InvariantCulture));
            }
        }

        return builder.ToString();
    }
}
