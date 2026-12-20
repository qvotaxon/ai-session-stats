using System;

namespace SessionInsights.Application.Snapshots;

/// <summary>
/// Folds the harness attribution of the events counted on one slice (ADR-0008, amendment of 2026-12-20, option C with the
/// strict reading): the version is set only when every event has the same attributed version; one unattributed event or
/// two versions make it null. The evidence is the strongest seen, and evidence <c>none</c> always carries a null version
/// (ADR-0008, record schema). The slice identity does not change.
/// </summary>
public sealed class SliceHarness
{
    private string? _version;
    private bool _mixed;
    private bool _any;

    public HarnessEvidenceLevel Evidence { get; private set; } = HarnessEvidenceLevel.None;

    public string? Version => _any && !_mixed && Evidence != HarnessEvidenceLevel.None ? _version : null;

    /// <summary>Adds one counted event; <paramref name="attributedVersion"/> is null for an event outside every version window.</summary>
    public void Add(string? attributedVersion, HarnessEvidenceLevel evidence)
    {
        if (evidence > Evidence)
        {
            Evidence = evidence;
        }

        if (attributedVersion is null || (_any && !string.Equals(_version, attributedVersion, StringComparison.Ordinal)))
        {
            _mixed = true;
        }

        _version ??= attributedVersion;
        _any = true;
    }
}
