using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SessionInsights.Infrastructure.Updates;

/// <summary>The offer rules of ADR-0005, as the tray applied them, now held by the server (ADR-0024).</summary>
internal static partial class AppUpdateRules
{
    private const string PreviewSuffix = "-preview";

    private static readonly string[] RequiredAssets =
        ["SessionInsights-win-x64.zip", "SessionInsights-win-x64.zip.sha256", "SessionInsights-win-x64.zip.sigstore.json"];

    [GeneratedRegex(@"^\d+\.\d+\.\d+(-preview)?\z")]
    private static partial Regex InstalledVersionPattern();

    [GeneratedRegex(@"^v\d+\.\d+\.\d+\z")]
    private static partial Regex StableTagPattern();

    public static bool IsInstalledVersion(string version) => InstalledVersionPattern().IsMatch(version);

    public static bool IsStableTag(string? tag) => tag is not null && StableTagPattern().IsMatch(tag);

    /// <summary>Newer than installed, or the stable release that matches an installed X.Y.Z-preview. Never a downgrade.</summary>
    public static bool IsAvailable(string installedVersion, string stableTag)
    {
        var isPreview = installedVersion.EndsWith(PreviewSuffix, StringComparison.Ordinal);
        var installed = Version.Parse(isPreview ? installedVersion[..^PreviewSuffix.Length] : installedVersion);
        var latest = Version.Parse(stableTag[1..]);
        return latest > installed || (isPreview && latest == installed);
    }

    /// <summary>All three assets must be uploaded: the archive, its checksum and its sigstore bundle.</summary>
    public static bool HasAllAssets(IEnumerable<(string? Name, string? State)> assets)
    {
        var uploaded = assets.Where(a => a.State == "uploaded").Select(a => a.Name).ToHashSet(StringComparer.Ordinal);
        return RequiredAssets.All(uploaded.Contains);
    }
}
