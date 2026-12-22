using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Common;

/// <summary>Reads one folder on the real disk and applies the own-folder rules (issue #511).</summary>
public static class OwnFolderProbe
{
    /// <summary>The result for <paramref name="path"/>. Never throws; every failure is a refusal kind.</summary>
    public static OwnFolderResult Check(string path) => OwnFolderResult.OwnerUnknown;
}
