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

    public static string OwnFolder => Text(Root.GetProperty("ownFolder"));

    public static string Token => Text(Root.GetProperty("token"));

    public static IEnumerable<string> Accepted => Strings(Root.GetProperty("links").GetProperty("accepted"));

    public static IEnumerable<string> Refused => Strings(Root.GetProperty("links").GetProperty("refused"));

    public static IEnumerable<(string Page, string Route)> Routes =>
        Root.GetProperty("routes").EnumerateArray().Select(row => (Text(row.GetProperty("page")), Text(row.GetProperty("route"))));

    public static IEnumerable<(string Folder, string Uri)> StartupUris =>
        Root.GetProperty("startupUris").EnumerateArray().Select(row => (Text(row.GetProperty("folder")), Text(row.GetProperty("uri"))));

    public sealed record Outcome(string First, string Health, string Recheck, string TokenState, string Route, string Kind, string? Url);

    public static IEnumerable<Outcome> Outcomes =>
        Root.GetProperty("outcomes").EnumerateArray().Select(row => new Outcome(
            Text(row.GetProperty("first")),
            Text(row.GetProperty("health")),
            Text(row.GetProperty("recheck")),
            Text(row.GetProperty("token")),
            Text(row.GetProperty("route")),
            Text(row.GetProperty("kind")),
            row.TryGetProperty("url", out var url) ? url.GetString() : null));

    public sealed record ListenerRowCase(string Case, IReadOnlyList<(string Address, string Process)> Rows, string Expected);

    public static IEnumerable<ListenerRowCase> ListenerRows =>
        Root.GetProperty("listenerRows").EnumerateArray().Select(row => new ListenerRowCase(
            Text(row.GetProperty("case")),
            [.. row.GetProperty("rows").EnumerateArray().Select(r => (Text(r.GetProperty("address")), Text(r.GetProperty("process"))))],
            Text(row.GetProperty("expected"))));

    public static ListenerState State(string name) => Enum.Parse<ListenerState>(name, ignoreCase: true);

    private static IEnumerable<string> Strings(JsonElement array) => array.EnumerateArray().Select(Text);

    // A vector field the tests need must be a string: a null or another type is a broken vectors file.
    private static string Text(JsonElement element) =>
        element.GetString() ?? throw new InvalidOperationException("A vector field is not a string.");
}
