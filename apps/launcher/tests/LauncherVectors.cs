using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SessionInsights.Open.Tests;

// Reads scripts/tests/fixtures/launcher-vectors.json, which the build copies next to the tests.
internal static class LauncherVectors
{
    private static readonly JsonElement Root =
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "launcher-vectors.json"))).RootElement;

    public static string OwnFolder => Root.GetProperty("ownFolder").GetString()!;

    public static string Token => Root.GetProperty("token").GetString()!;

    public static IEnumerable<string> Accepted => Strings(Root.GetProperty("links").GetProperty("accepted"));

    public static IEnumerable<string> Refused => Strings(Root.GetProperty("links").GetProperty("refused"));

    public static IEnumerable<(string Page, string Route)> Routes =>
        Root.GetProperty("routes").EnumerateArray().Select(row => (row.GetProperty("page").GetString()!, row.GetProperty("route").GetString()!));

    public static IEnumerable<(string Folder, string Uri)> StartupUris =>
        Root.GetProperty("startupUris").EnumerateArray().Select(row => (row.GetProperty("folder").GetString()!, row.GetProperty("uri").GetString()!));

    public sealed record Outcome(string First, string Health, string Recheck, string TokenState, string Route, string Kind, string? Url);

    public static IEnumerable<Outcome> Outcomes =>
        Root.GetProperty("outcomes").EnumerateArray().Select(row => new Outcome(
            row.GetProperty("first").GetString()!,
            row.GetProperty("health").GetString()!,
            row.GetProperty("recheck").GetString()!,
            row.GetProperty("token").GetString()!,
            row.GetProperty("route").GetString()!,
            row.GetProperty("kind").GetString()!,
            row.TryGetProperty("url", out var url) ? url.GetString() : null));

    public static ListenerState State(string name) => Enum.Parse<ListenerState>(name, ignoreCase: true);

    private static IEnumerable<string> Strings(JsonElement array) => array.EnumerateArray().Select(item => item.GetString()!);
}
