using System;

namespace SessionInsights.Application.Snapshots;

/// <summary>Why a consent text exists in this form (#611 decisions 1 to 4): the first text, a wording fix, or a change that asks again.</summary>
public enum ConsentTextClass
{
    Initial,
    Editorial,
    Material,
}

/// <summary>The form of the question: normal, or with the sentence for data that is already stored.</summary>
public enum ConsentTextForm
{
    Normal,
    StoredData,
}

/// <summary>
/// One immutable text of one consent kind. <paramref name="Reason"/> starts with its criterion code ("Initial", "E1" to "E6", "M1" to "M10").
/// <paramref name="Confirmation"/> is "#&lt;n&gt; &lt;yyyy-MM-dd&gt;" of the owner's own message, or null when not confirmed.
/// <paramref name="Released"/> is the first non-preview release in which a screen shows the text, or null while unreleased.
/// </summary>
public sealed record ConsentTextEntry(
    string Kind,
    int Version,
    int Revision,
    ConsentTextClass Class,
    string Reason,
    string? Confirmation,
    string? Released,
    Func<ConsentTextVariant, ConsentTextForm, ConsentText> Text)
{
    /// <summary>The own-sessions block that belongs to this version and revision, or null for a kind that has none.</summary>
    public OwnSessionsText? OwnSessions { get; init; }
}
