using System;

namespace SessionInsights.Application.Snapshots;

/// <summary>
/// Folds the harness attribution of the events counted on one slice (ADR-0008, amendment of 2026-12-20, option C with the
/// strict reading): the version is set only when every event has the same attributed version; one unattributed event or
/// two versions make it null. The evidence is the strongest seen. The slice identity does not change.
/// </summary>
public sealed class SliceHarness
{
    private string? version;
    private bool mixed;
    private bool any;

    public HarnessEvidenceLevel Evidence { get; private set; } = HarnessEvidenceLevel.None;

    public string? Version => any && !mixed ? version : null;

    /// <summary>Adds one counted event; <paramref name="attributedVersion"/> is null for an event outside every version window.</summary>
    public void Add(string? attributedVersion, HarnessEvidenceLevel evidence)
    {
        if (evidence > Evidence)
        {
            Evidence = evidence;
        }

        if (attributedVersion is null || (any && !string.Equals(version, attributedVersion, StringComparison.Ordinal)))
        {
            mixed = true;
        }

        version ??= attributedVersion;
        any = true;
    }
}
