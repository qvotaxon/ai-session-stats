using System.Text.RegularExpressions;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// The one list of the names the insights stores write (issue #626), and what the content of each must hold to be the app's own
/// under the rule of issue #695. The stores and the uninstaller use it; a new file is added here.
/// </summary>
internal static partial class OwnInsightsFiles
{
    public const string PromptsFolderName = "prompts";
    public const string PromptsLockFileName = "prompts.lock";
    public const string PromptsDeleteMarkerFileName = "prompts.delete-pending";
    public const string PromptsWithdrawDoneFileName = "prompts.withdraw-done";
    public const string OutcomesFolderName = "outcomes";
    public const string OutcomesLockFileName = "outcomes.lock";
    public const string ClearedFileName = "cleared.json";
    public const string SaltFolderName = "insights";
    public const string SaltFileName = "insights-salt.json";
    public const string TempSuffix = ".tmp";
    public const string DatabaseFileName = "insights.db";
    public const string WalSuffix = "-wal";
    public const string ShmSuffix = "-shm";
    public const string JournalSuffix = "-journal";

    /// <summary>The start of the name of a database that was renamed aside as corrupt.</summary>
    public const string CorruptCopyPrefix = "insights.corrupt-";

    public const string NoticesFileName = "notices.json";

    /// <summary>
    /// <c>PRAGMA application_id</c> of our database ("SIns"), which tells it from another program's file of the same name. It is part
    /// of the file format: every later version writes it and must keep it.
    /// </summary>
    public const int DatabaseApplicationId = 0x53496E73;

    /// <summary>A month file of per-prompt records, and its temp file.</summary>
    public static readonly OwnSnapshotFiles.Kind PromptMonth = new(lines: true, "promptId");

    /// <summary>A month file of build and test outcomes, which its store writes later (#631).</summary>
    public static readonly OwnSnapshotFiles.Kind OutcomeMonth = new(lines: true, "commandCategory");

    /// <summary>The delete watermark of a kind folder, and the delete marker beside the folder.</summary>
    public static readonly OwnSnapshotFiles.Kind Watermark = new(lines: false, "clearedAt");

    /// <summary>The withdrawal record of a kind: the time of the latest withdrawal whose delete completed.</summary>
    public static readonly OwnSnapshotFiles.Kind WithdrawDone = new(lines: false, "withdrawnAt");

    public static readonly OwnSnapshotFiles.Kind Salt = new(lines: false, "saltId", "salt");

    /// <summary>The notice record. Its field is not the plain word `notices`, so that another program's file never counts as ours.</summary>
    public static readonly OwnSnapshotFiles.Kind Notices = new(lines: false, "insightsNotices");

    /// <summary>True for the whole name of a month file, ignoring case; never for its temp file.</summary>
    public static bool IsMonthFile(string fileName) => OwnSnapshotFiles.IsMonthFile(fileName);

    public static bool IsMonthTempFile(string fileName) =>
        fileName.EndsWith(TempSuffix, System.StringComparison.OrdinalIgnoreCase) && IsMonthFile(fileName[..^TempSuffix.Length]);

    public const string RatingsDeleteMarkerFileName = "insights.delete-pending";
    public const string RatingsWithdrawDoneFileName = "insights.withdraw-done";

    /// <summary>The endings of the files SQLite keeps beside a database.</summary>
    public static readonly System.Collections.Generic.IReadOnlyList<string> SideSuffixes = [WalSuffix, ShmSuffix, JournalSuffix];

    /// <summary>The name of the file a SQLite side file belongs to, or nothing when the name is not of a side file.</summary>
    public static string? WithoutSideSuffix(string name)
    {
        foreach (var suffix in SideSuffixes)
        {
            if (name.EndsWith(suffix, System.StringComparison.OrdinalIgnoreCase))
            {
                return name[..^suffix.Length];
            }
        }

        return null;
    }

    /// <summary>A temp file of the salt: its name is unique, because two kinds can create the salt under different locks.</summary>
    [GeneratedRegex(@"\Ainsights-salt\.json\.[0-9a-f]{32}\.tmp\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    public static partial Regex SaltTemp();

    /// <summary>
    /// The whole name of a renamed-aside database, `insights.corrupt-&lt;UTC time&gt;.db`, with a number when two were renamed in one
    /// second, or of one of its side files.
    /// </summary>
    [GeneratedRegex(@"\Ainsights\.corrupt-[0-9]{8}T[0-9]{6}Z(-[0-9]+)?\.db(-wal|-shm|-journal)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    public static partial Regex CorruptCopy();
}
