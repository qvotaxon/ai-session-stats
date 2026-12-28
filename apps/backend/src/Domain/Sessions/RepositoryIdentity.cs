using System;

namespace SessionInsights.Domain.Sessions;

/// <summary>
/// What a session's working folder counts as: the git common directory when the folder is inside a repository or worktree, so that
/// all worktrees of one repository are equal, and otherwise the folder itself. Links and drive mappings are not resolved, so a
/// repository reached through a junction or a <c>subst</c> drive, and possibly one named by an 8.3 name, counts as another one.
/// The path is local data: it is not stored or returned, and <see cref="ToString"/> leaves it out so that a log line cannot carry
/// it.
/// </summary>
public sealed class RepositoryIdentity(string path, bool isRepository) : IEquatable<RepositoryIdentity>
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>A full path without a trailing separator.</summary>
    public string Path { get; } = path;

    /// <summary>True when <see cref="Path"/> is a git common directory, false when it is a folder outside any repository.</summary>
    public bool IsRepository { get; } = isRepository;

    public bool Equals(RepositoryIdentity? other) =>
        other is not null && IsRepository == other.IsRepository && PathComparer.Equals(Path, other.Path);

    public override bool Equals(object? obj) => Equals(obj as RepositoryIdentity);

    public override int GetHashCode() => HashCode.Combine(IsRepository, PathComparer.GetHashCode(Path));

    public override string ToString() => IsRepository ? "repository" : "folder";
}
