namespace SessionInsights.Application.UsageHistory;

/// <summary>
/// Reads the file facts of the usage history endpoints (#554, D1). It creates nothing on disk: no folder, no lock file, no temp file,
/// and it renames nothing aside. It takes no store lock, so the facts are as of the moment of listing.
/// </summary>
public interface IUsageHistoryFiles
{
    UsageHistoryFileFacts Read();
}
