using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace SessionInsights.StatusLine;

// The hook's input rules: the raw stdin bytes in, the text of claude-allowance.json out, or null when the run is refused.
// Only rate_limits.five_hour and rate_limits.seven_day are read, each for used_percentage and resets_at; nothing else of the
// input (session id, working folder, transcript path) can reach the output. The rules follow claude-statusline.ps1, except
// for the deliberate changes of #537 that scripts/tests/fixtures/statusline-vectors.json lists.
internal static class AllowanceInput
{
    internal const int MaxBytes = 1024 * 1024;

    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false };

    internal static string? ToSnapshotJson(ReadOnlySpan<byte> input, DateTimeOffset now)
    {
        if (input.Length > MaxBytes)
        {
            return null;
        }

        try
        {
            // A byte order mark is refused as the script refuses it: JsonDocument rejects it, so it needs no rule here (a vector pins it).
            using var document = JsonDocument.Parse(input.ToArray(), Options);
            var limits = Child(document.RootElement, "rate_limits");
            if (!TryReadLimit(limits, "five_hour", out var fiveHour) || !TryReadLimit(limits, "seven_day", out var sevenDay))
            {
                return null;
            }

            return Serialise(now, fiveHour, sevenDay);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The property when the element is an object that has it; otherwise nothing. Names match exactly.
    private static JsonElement? Child(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;

    // False refuses the whole run. A limit that is not an object, or has no percentage, is null and not an error.
    private static bool TryReadLimit(JsonElement? limits, string name, out Limit? limit)
    {
        limit = null;
        var element = limits is { } l ? Child(l, name) : null;
        var percentage = element is { } e ? Child(e, "used_percentage") : null;
        if (percentage is not { } value || value.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (value.ValueKind != JsonValueKind.Number
            || !value.TryGetDouble(out var used)
            || double.IsNaN(used)
            || double.IsInfinity(used)
            || used < 0
            || used > 100)
        {
            return false;
        }

        limit = new Limit(used, ResetsAt(Child(element!.Value, "resets_at")));
        return true;
    }

    // The script's rules: absent, null, false, 0 and "" give null; an integer or numeric text is epoch seconds (out of range
    // gives null); other text is a date, read with the invariant culture; anything else gives null.
    private static string? ResetsAt(JsonElement? element)
    {
        if (element is not { } value)
        {
            return null;
        }

        switch (value.ValueKind)
        {
            case JsonValueKind.Number:
                return value.TryGetInt64(out var epoch) && epoch != 0 ? FromEpoch(epoch) : null;
            case JsonValueKind.String:
                // Empty text parses as neither an epoch nor a date, so it gives null without a rule of its own.
                var text = value.GetString()!;
                if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var textEpoch))
                {
                    return FromEpoch(textEpoch);
                }

                return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                    ? parsed.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
                    : null;
            default:
                return null;
        }
    }

    private static string? FromEpoch(long seconds)
    {
        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds).ToString("O", CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static string Serialise(DateTimeOffset now, Limit? fiveHour, Limit? sevenDay)
    {
        using var stream = new MemoryStream();
        // The only strings are ISO times, whose plus sign the default encoder would write as +; the script writes it as is.
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteString("updatedAt", now.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            Write(writer, "fiveHour", fiveHour);
            Write(writer, "sevenDay", sevenDay);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void Write(Utf8JsonWriter writer, string name, Limit? limit)
    {
        if (limit is null)
        {
            writer.WriteNull(name);
            return;
        }

        writer.WriteStartObject(name);
        writer.WriteNumber("usedPercentage", limit.UsedPercentage);
        if (limit.ResetsAt is null)
        {
            writer.WriteNull("resetsAt");
        }
        else
        {
            writer.WriteString("resetsAt", limit.ResetsAt);
        }

        writer.WriteEndObject();
    }

    private sealed record Limit(double UsedPercentage, string? ResetsAt);
}
