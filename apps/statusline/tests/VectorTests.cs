using System;
using System.Collections.Generic;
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
// where the vector is a deliberate change the owner accepted (Q1 of #537).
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
        var vector = Root.GetProperty("vectors").EnumerateArray().Single(v => v.GetProperty("name").GetString() == name);
        var exe = vector.TryGetProperty("exe", out var overrides) ? overrides : (JsonElement?)null;
        var expect = exe is { } o && o.TryGetProperty("expect", out var e) ? e.GetString() : vector.GetProperty("expect").GetString();
        var five = Limit(vector, exe, "fiveHour");
        var seven = Limit(vector, exe, "sevenDay");

        var text = vector.GetProperty("input").GetString()!;
        if (vector.TryGetProperty("padSpaces", out var pad))
        {
            text = text[..1] + new string(' ', pad.GetInt32()) + text[1..];
        }

        var args = vector.TryGetProperty("args", out var a) ? a.EnumerateArray().Select(x => x.GetString()!).ToArray() : [];
        var (exitCode, files) = Hook.Run(text, args);

        if (expect == "refuse")
        {
            exitCode.ShouldNotBe(0, name);
            files.Operations.ShouldBeEmpty(name);
            return;
        }

        exitCode.ShouldBe(0, name);
        files.Files.Keys.Single().ShouldBe(Hook.AllowancePath, name);
        using var written = JsonDocument.Parse(files.Files[Hook.AllowancePath]);
        written.RootElement.EnumerateObject().Select(p => p.Name).ShouldBe(["updatedAt", "fiveHour", "sevenDay"]);
        written.RootElement.GetProperty("updatedAt").GetString().ShouldBe(Hook.Now.ToString("O"), name);
        AssertLimit(written.RootElement.GetProperty("fiveHour"), five, name + " fiveHour");
        AssertLimit(written.RootElement.GetProperty("sevenDay"), seven, name + " sevenDay");
        foreach (var forbidden in vector.TryGetProperty("mustNotContain", out var m) ? m.EnumerateArray().Select(x => x.GetString()!) : [])
        {
            files.Files[Hook.AllowancePath].Contains(forbidden, StringComparison.Ordinal).ShouldBeFalse(name);
        }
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
