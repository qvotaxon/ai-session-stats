using System.Collections.Generic;
using System.Linq;
using SessionInsights.Application.Common;

namespace SessionInsights.Application.Snapshots;

/// <summary>Why one session folder raised the flag, as the block says it. The screen puts the CLI's name in front.</summary>
public sealed record OwnSessionsReason(OwnFolderResult Kind, string Text);

/// <summary>
/// The own-sessions block of a <c>usage-history</c> text (issues #634 and #657). It belongs to the version and revision of the history entry
/// that holds it and has none of its own. It is not part of <see cref="ConsentText.Full"/>: it is shown only while a source folder flag is
/// raised, with a confirmation that is unticked and apart from "Keep".
/// </summary>
public sealed record OwnSessionsText(
    string Heading,
    string Warning,
    IReadOnlyList<OwnSessionsReason> Reasons,
    string Confirmation,
    string Consequence,
    string Record)
{
    /// <summary>All parts in a fixed order: what the block pin hashes.</summary>
    public string Full => string.Join(
        "\n\n",
        [Heading, Warning, .. Reasons.Select(reason => $"{reason.Kind}: {reason.Text}"), Confirmation, Consequence, Record]);
}
