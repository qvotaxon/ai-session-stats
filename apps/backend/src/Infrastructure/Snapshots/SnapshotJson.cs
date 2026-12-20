using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Snapshots;

/// <summary>
/// The stored text of a row (ADR-0008): one JSON object per line, camelCase, a null measure left out (not available reads back
/// as null). A row holds <c>sessionTotalKind</c> and never <c>isSessionTotal</c>, which is derived (<see cref="ContributionRecord.IsSessionTotal"/>
/// is <c>[JsonIgnore]</c>); a stored <c>isSessionTotal</c> key, for instance in a hand-edited line, is ignored on read.
/// </summary>
internal static class SnapshotJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static bool TryParse(string line, out ContributionRecord? record)
    {
        record = null;
        try
        {
            record = JsonSerializer.Deserialize<ContributionRecord>(line, Options);
            return record is { ContributionId.Length: > 0, SaltId.Length: > 0 };
        }
        catch (JsonException)
        {
            record = null;
            return false;
        }
    }

    public static bool TryParse(string line, out NameRecord? record)
    {
        record = null;
        try
        {
            record = JsonSerializer.Deserialize<NameRecord>(line, Options);
            return record is { ContributionId.Length: > 0, Kind.Length: > 0, Name.Length: > 0 };
        }
        catch (JsonException)
        {
            record = null;
            return false;
        }
    }

    public static bool TryRead<T>(string text, out T? value)
        where T : class
    {
        try
        {
            value = JsonSerializer.Deserialize<T>(text, Options);
            return value is not null;
        }
        catch (JsonException)
        {
            value = null;
            return false;
        }
    }
}
