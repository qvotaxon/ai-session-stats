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

/// <summary>The constants of the <c>contributionId</c> derivation. The behaviour is <see cref="IContributionIdBuilder"/>.</summary>
public static class ContributionId
{
    public const string MainFileKey = "main";
}

/// <summary>
/// The one builder of a <c>contributionId</c> that both readers and the store use (ADR-0008, amendments of 2026-12-20): the
/// lowercase hexadecimal SHA-256 of <c>v1|source|sessionId|fileKey|day|model</c> (model empty on the modelless slice), or of
/// <c>v1|source|sessionId|session-total:kind</c>. The two forms differ in their number of parts, so no session total
/// equals a slice. Nothing but the hash leaves the builder: no path and no file name.
/// </summary>
public interface IContributionIdBuilder
{
    /// <summary>
    /// The file key of a transcript: <c>main</c> for the main one (null), else the SHA-256 of its name relative to the session
    /// folder, written with <c>/</c> as separator and lowercased (invariant) before hashing (ADR-0008, amendment of #580).
    /// </summary>
    string FileKey(string? relativeFileName);

    string ForSlice(string source, string sessionId, string fileKey, DateOnly day, string? model);

    string ForSessionTotal(string source, string sessionId, string kind);

    /// <summary>The file group key of the month index: the lowercase hex SHA-256 of <c>source|sessionId|fileKey</c>.</summary>
    string FileGroupKey(string source, string sessionId, string fileKey);

    /// <summary>The session key of the month index: the lowercase hex SHA-256 of <c>source|sessionId</c>.</summary>
    string SessionKey(string source, string sessionId);
}

public sealed class ContributionIdBuilder : IContributionIdBuilder
{
    /// <summary>The version of the derivation; a change of the text that is hashed is a new version.</summary>
    private const string IdVersion = "v1";

    private const string SessionTotalPrefix = "session-total:";

    public string FileKey(string? relativeFileName) =>
        relativeFileName is null ? ContributionId.MainFileKey : Hash(Canonical(relativeFileName));

    public string ForSlice(string source, string sessionId, string fileKey, DateOnly day, string? model) =>
        Hash(string.Join('|', IdVersion, source, sessionId, fileKey, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), model ?? string.Empty));

    public string ForSessionTotal(string source, string sessionId, string kind) =>
        Hash(string.Join('|', IdVersion, source, sessionId, SessionTotalPrefix + kind));

    public string FileGroupKey(string source, string sessionId, string fileKey) =>
        Hash(string.Join('|', source, sessionId, fileKey));

    public string SessionKey(string source, string sessionId) =>
        Hash(string.Join('|', source, sessionId));

    private static string Canonical(string name) => name.Replace('\\', '/').ToLowerInvariant();

    private static string Hash(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
