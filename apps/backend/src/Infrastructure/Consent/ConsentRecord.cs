using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

internal enum ConsentFileHealth
{
    Ok,
    Missing,
    Unreadable,
}

/// <summary>
/// The content of <c>consents.json</c>. It keeps the document as read, so that entries of kinds this version does not write, and
/// fields it does not know, are written back unchanged.
/// </summary>
internal sealed class ConsentRecord
{
    public ConsentRecord(ConsentFileHealth health, JsonObject? root)
    {
        Health = health;
        Root = root ?? new JsonObject { ["schemaVersion"] = 1, ["kinds"] = new JsonObject() };
    }

    public ConsentFileHealth Health { get; }

    public JsonObject Root { get; }

    public IReadOnlyList<ConsentAnswer> Answers(string kind) => [];

    public void Append(string kind, ConsentAnswer answer)
    {
    }

    public DateTimeOffset? ClearedAt => null;

    public void RemoveClearedAt()
    {
    }
}
