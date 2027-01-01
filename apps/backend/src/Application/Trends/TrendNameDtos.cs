using System.Collections.Generic;

namespace SessionInsights.Application.Trends;

/// <summary>The answer of <c>GET /api/v1/trends/names</c> (#640). It holds names only in the states that show them.</summary>
public sealed record TrendNamesDto(
    string UsageHistory,
    string AgentNames,
    bool ClearPending,
    bool StoreUnreadable,
    IReadOnlyList<NameSourceDto> Sources,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool Stopped = false);

/// <summary>The names of one source over the range; <see cref="Sessions"/> counts the sessions of that source with any row in it.</summary>
public sealed record NameSourceDto(string Source, int Sessions, IReadOnlyList<NameKindDto> Kinds);

/// <summary>
/// One kind of one source. <see cref="Invocations"/> is the stored counter of the kind, null when there is none. <see cref="Names"/> is
/// null when the source does not record the kind, and empty when it does and the range holds no name.
/// </summary>
public sealed record NameKindDto(string Kind, long? Invocations, IReadOnlyList<NamedUsageDto>? Names);

/// <summary>One name; <see cref="Name"/> is null for invocations the CLI recorded no name for.</summary>
public sealed record NamedUsageDto(string? Name, long Invocations, int Sessions);
