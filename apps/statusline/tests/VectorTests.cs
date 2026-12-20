using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Shouldly;
using Xunit;

namespace SessionInsights.StatusLine.Tests;

// Runs every shared vector (scripts/tests/fixtures/statusline-vectors.json, which the PowerShell test also runs against
// today's script) through the exe's logic. The exe does what a vector's top-level fields say, overridden by its `exe` block
// where the vector is a deliberate change the owner accepted (Q1 of #537). ProcessVectorTests runs the same vectors through
// the real process and reads what they expect through the helpers here.
public sealed class VectorTests
{
    private static readonly JsonElement Root = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "statusline-vectors.json"))).RootElement;

    public static TheoryData<string> Names() => new(Root.GetProperty("vectors").EnumerateArray().Select(v => v.GetProperty("name").GetString()!));

    [Fact]
    public void The_vectors_file_is_found_and_not_empty() => Root.GetProperty("vectors").GetArrayLength().ShouldBeGreaterThan(50);

    [Theory]
    [MemberData(nameof(Names))]
    public void The_exe_does_what_the_vector_says(string name)
    {
        var vector = Vector(name);
        var expected = Expected(vector);
        var (exitCode, files) = Hook.Run(InputBytes(vector), Args(vector));

        if (expected.Refuse)
        {
            exitCode.ShouldNotBe(0, name);
            files.Operations.ShouldBeEmpty(name);
            return;
        }

        exitCode.ShouldBe(0, name);
        files.Files.Keys.Single().ShouldBe(Hook.AllowancePath, name);
        AssertWritten(files.Files[Hook.AllowancePath], expected, vector, name);
        using var written = JsonDocument.Parse(files.Files[Hook.AllowancePath]);
        written.RootElement.GetProperty("updatedAt").GetString().ShouldBe(Hook.Now.ToString("O"), name);
    }

    [Fact]
    public void Every_deliberate_vector_names_a_change_the_owner_accepted()
    {
        var changes = Root.GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("id").GetString()).ToList();
        foreach (var vector in Root.GetProperty("vectors").EnumerateArray().Where(v => v.GetProperty("tag").GetString() == "deliberate"))
        {
            changes.ShouldContain(vector.GetProperty("change").GetString());
        }
    }

    internal sealed record Expectation(bool Refuse, JsonElement? FiveHour, JsonElement? SevenDay);

    internal static JsonElement Vector(string name) =>
        Root.GetProperty("vectors").EnumerateArray().Single(v => v.GetProperty("name").GetString() == name);

    // What the exe does with the vector: the top-level fields, overridden by the exe block.
    internal static Expectation Expected(JsonElement vector)
    {
        var exe = vector.TryGetProperty("exe", out var overrides) ? overrides : (JsonElement?)null;
        var expect = exe is { } o && o.TryGetProperty("expect", out var e) ? e.GetString() : vector.GetProperty("expect").GetString();
        return new Expectation(expect == "refuse", Limit(vector, exe, "fiveHour"), Limit(vector, exe, "sevenDay"));
    }

    // The raw stdin bytes of the vector, with its padding.
    internal static byte[] InputBytes(JsonElement vector)
    {
        var text = vector.GetProperty("input").GetString()!;
        if (vector.TryGetProperty("padSpaces", out var pad))
        {
            text = text[..1] + new string(' ', pad.GetInt32()) + text[1..];
        }

        return new UTF8Encoding(false).GetBytes(text);
    }

    internal static string[] Args(JsonElement vector) =>
        vector.TryGetProperty("args", out var a) ? a.EnumerateArray().Select(x => x.GetString()!).ToArray() : [];

    // The written file has exactly the three keys and the limits the vector expects; updatedAt is checked by the caller.
    internal static void AssertWritten(string fileText, Expectation expected, JsonElement vector, string name)
    {
        using var written = JsonDocument.Parse(fileText);
        written.RootElement.EnumerateObject().Select(p => p.Name).ShouldBe(["updatedAt", "fiveHour", "sevenDay"]);
        AssertLimit(written.RootElement.GetProperty("fiveHour"), expected.FiveHour, name + " fiveHour");
        AssertLimit(written.RootElement.GetProperty("sevenDay"), expected.SevenDay, name + " sevenDay");
        foreach (var forbidden in vector.TryGetProperty("mustNotContain", out var m) ? m.EnumerateArray().Select(x => x.GetString()!) : [])
        {
            fileText.Contains(forbidden, StringComparison.Ordinal).ShouldBeFalse(name);
        }
    }

    private static JsonElement? Limit(JsonElement vector, JsonElement? exe, string key)
    {
        var source = exe is { } o && o.TryGetProperty(key, out var overridden) ? overridden : vector.TryGetProperty(key, out var own) ? own : default;
        return source.ValueKind == JsonValueKind.Object ? source : null;
    }

    private static void AssertLimit(JsonElement actual, JsonElement? expected, string label)
    {
        if (expected is null)
        {
            actual.ValueKind.ShouldBe(JsonValueKind.Null, label);
            return;
        }

        actual.ValueKind.ShouldBe(JsonValueKind.Object, label);
        actual.EnumerateObject().Select(p => p.Name).ShouldBe(["usedPercentage", "resetsAt"]);
        actual.GetProperty("usedPercentage").GetDouble().ShouldBe(expected.Value.GetProperty("usedPercentage").GetDouble(), label);
        var resets = actual.GetProperty("resetsAt");
        if (expected.Value.TryGetProperty("resetsAtLocal", out var local))
        {
            var time = DateTime.ParseExact(local.GetString()!, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            resets.GetString().ShouldBe(new DateTimeOffset(time).ToUniversalTime().ToString("O"), label);
        }
        else if (expected.Value.TryGetProperty("resetsAt", out var expectedResets) && expectedResets.ValueKind == JsonValueKind.String)
        {
            resets.GetString().ShouldBe(expectedResets.GetString(), label);
        }
        else
        {
            resets.ValueKind.ShouldBe(JsonValueKind.Null, label);
        }
    }
}
