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

    // ASCII digits only (\d matches other scripts' digits) and at most 9 per part, so a part always fits an int.
    [GeneratedRegex(@"^[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}(-preview)?\z")]
    private static partial Regex InstalledVersionPattern();

    [GeneratedRegex(@"^v[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}\z")]
    private static partial Regex StableTagPattern();

    public static bool IsInstalledVersion(string version) => InstalledVersionPattern().IsMatch(version);

    public static bool IsStableTag(string? tag) => tag is not null && StableTagPattern().IsMatch(tag);

    /// <summary>Newer than installed, or the stable release that matches an installed X.Y.Z-preview. Never a downgrade.</summary>
    /// <returns>False when either version cannot be parsed, which the caller reports as an invalid release.</returns>
    public static bool TryIsAvailable(string installedVersion, string stableTag, out bool available)
    {
        available = false;
        var isPreview = installedVersion.EndsWith(PreviewSuffix, StringComparison.Ordinal);
        if (!Version.TryParse(isPreview ? installedVersion[..^PreviewSuffix.Length] : installedVersion, out var installed)
            || !Version.TryParse(stableTag.AsSpan(1), out var latest))
        {
            return false;
        }

        available = latest > installed || (isPreview && latest == installed);
        return true;
    }

    /// <summary>All three assets must be uploaded: the archive, its checksum and its sigstore bundle.</summary>
    public static bool HasAllAssets(IEnumerable<(string? Name, string? State)> assets)
    {
        var uploaded = assets.Where(a => a.State == "uploaded").Select(a => a.Name).ToHashSet(StringComparer.Ordinal);
        return RequiredAssets.All(uploaded.Contains);
    }
}
