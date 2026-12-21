using System;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;

namespace SessionInsights.Infrastructure.Snapshots;

/// <summary>The Clear watermark as the writer reads it. <see cref="At"/> is null when no Clear has happened.</summary>
/// <param name="Readable">False when a copy exists and cannot be read, or the consent record is missing or unreadable: the writer writes nothing then.</param>
/// <param name="At">The later of the two copies.</param>
internal sealed record WatermarkRead(bool Readable, DateTimeOffset? At);

/// <summary>
/// The Clear time is kept twice: <c>cleared.json</c> of the store and <c>clearedAt</c> of the consent record (ADR-0008, "The Clear").
/// The later of the two counts, so a Clear that wrote only one of them before it stopped still holds.
/// </summary>
internal static class ClearWatermark
{
    public static WatermarkRead Resolve(ClearedAtRead store, ConsentRecord consent)
    {
        if (store.State == ClearedAtState.Unreadable || consent.Health != ConsentFileHealth.Ok)
        {
            return new WatermarkRead(false, null);
        }

        var fromStore = store.State == ClearedAtState.Ok ? store.At : null;
        var fromConsent = consent.ClearedAt;
        DateTimeOffset? later = (fromStore, fromConsent) switch
        {
            (null, var c) => c,
            (var s, null) => s,
            (var s, var c) => s > c ? s : c,
        };
        return new WatermarkRead(true, later);
    }
}
