using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SessionInsights.Application.Snapshots;

/// <summary>Kinds of a <c>session-total</c> row.</summary>
public static class SessionTotalKinds
{
    public const string PremiumRequests = "premium-requests";
    public const string NanoAiu = "nano-aiu";

    public static string Model(string model) => $"model:{model}";
}

/// <summary>
/// The one builder of a <c>contributionId</c> that both readers use (ADR-0008, amendment of 2026-12-20): the lowercase
/// hexadecimal SHA-256 of <c>v1|source|sessionId|fileKey|day|model</c> (model empty on the modelless slice), or of
/// <c>v1|source|sessionId|session-total:kind</c>. The two forms differ in their number of parts, so no session total
/// equals a slice. Nothing but the hash leaves this class: no path and no file name.
/// </summary>
public static class ContributionId
{
    public const string MainFileKey = "main";

    /// <summary>The version of the derivation; a change of the text that is hashed is a new version.</summary>
    private const string IdVersion = "v1";

    private const string SessionTotalPrefix = "session-total:";

    /// <summary>The file key of a transcript: <c>main</c> for the main one, else the SHA-256 of its name relative to the session folder.</summary>
    public static string FileKey(string? relativeFileName) =>
        relativeFileName is null ? MainFileKey : Hash(relativeFileName);

    public static string ForSlice(string source, string sessionId, string fileKey, DateOnly day, string? model) =>
        Hash(string.Join('|', IdVersion, source, sessionId, fileKey, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), model ?? string.Empty));

    public static string ForSessionTotal(string source, string sessionId, string kind) =>
        Hash(string.Join('|', IdVersion, source, sessionId, SessionTotalPrefix + kind));

    /// <summary>The file group key of the month index: the lowercase hex SHA-256 of <c>source|sessionId|fileKey</c> (ADR-0008, amendment of 2026-12-20).</summary>
    public static string FileGroupKey(string source, string sessionId, string fileKey) =>
        Hash(string.Join('|', source, sessionId, fileKey));

    /// <summary>The session key of the month index: the lowercase hex SHA-256 of <c>source|sessionId</c>.</summary>
    public static string SessionKey(string source, string sessionId) =>
        Hash(string.Join('|', source, sessionId));

    private static string Hash(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
