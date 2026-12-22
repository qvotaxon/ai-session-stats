using System;
using System.Security.Cryptography;
using System.Text;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>
/// The keyed hash of one confirmed folder (issue #657): HMAC-SHA256 over a fixed tag, the source label and the GUID final path of the
/// folder, which the own-folder probe read; never a configuration string. The final path is compared without a trailing separator and
/// without regard to case, as Windows does. The output is 64 lowercase hex characters. It is treated as pseudonymised personal data:
/// it is never logged and never printed. The key is in <see cref="FolderConfirmationKey"/>, not here.
/// </summary>
internal static class FolderConfirmationHash
{
    private const string Tag = "ai-session-stats/own-sessions-confirmation/v1";

    public static string Compute(byte[] key, string sourceLabel, string finalPath) =>
        Convert.ToHexStringLower(HashOf(key, sourceLabel, finalPath));

    /// <summary>True when <paramref name="storedHash"/> is the hash of this source and final path under this key. A stored value that is not 64 hex characters never matches.</summary>
    public static bool Matches(byte[] key, string sourceLabel, string finalPath, string storedHash)
    {
        if (storedHash.Length != 64)
        {
            return false;
        }

        byte[] stored;
        try
        {
            stored = Convert.FromHexString(storedHash);
        }
        catch (FormatException)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(stored, HashOf(key, sourceLabel, finalPath));
    }

    private static byte[] HashOf(byte[] key, string sourceLabel, string finalPath)
    {
        var folder = finalPath.TrimEnd('\\', '/').ToUpperInvariant();
        return HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(Tag + "\n" + sourceLabel + "\n" + folder));
    }
}
