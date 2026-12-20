using System;
using System.Security.Cryptography;
using System.Text;

namespace SessionInsights.Application.Snapshots;

/// <summary>
/// Builds the <c>projectHash</c> of a row (ADR-0008, "The project hash salt"): the lowercase hex HMAC-SHA256, keyed with the
/// store's salt, over the normalised project key. The salt is not recoverable, so a path cannot be guessed back from a hash.
/// <see cref="SaltId"/> goes on every row built with this hasher, so a new salt shows as a labelled break in a project's history.
/// </summary>
public sealed class ProjectHasher
{
    private readonly byte[] salt;

    public ProjectHasher(string saltId, byte[] salt)
    {
        SaltId = saltId;
        this.salt = salt;
    }

    public string SaltId { get; }

    public string Hash(string projectKey) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(Normalise(projectKey))));

    /// <summary>One project, one hash: separators, trailing separators and letter case do not matter.</summary>
    public static string Normalise(string projectKey) =>
        projectKey.Trim().Replace('\\', '/').TrimEnd('/').ToLowerInvariant();
}
