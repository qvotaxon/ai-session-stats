using System;
using System.Threading;
using System.Threading.Tasks;

namespace SessionInsights.Application.Common;

/// <summary>The fixed codes of <see cref="AppUpdateStatus.Error"/>. They carry no path and no response body.</summary>
public static class AppUpdateErrors
{
    public const string None = "none";
    public const string NotChecked = "not-checked";
    public const string RateLimited = "rate-limited";
    public const string NotReady = "not-ready";
    public const string Unreachable = "unreachable";
    public const string InvalidRelease = "invalid-release";
    public const string SourceInstall = "source-install";
}

/// <summary>
/// The server's view of the latest stable release. The latest version, tag and availability are those of the last good
/// check; <see cref="Error"/> is the outcome of the last attempt, held separately.
/// </summary>
public sealed record AppUpdateStatus(
    string CurrentVersion,
    string? LatestVersion,
    string? LatestTag,
    bool Available,
    string Error,
    DateTimeOffset? CheckedAt);

/// <param name="Fresh">True when this call (or the check it joined) asked GitHub, false when the existing result came back.</param>
public sealed record AppUpdateCheckResult(AppUpdateStatus Status, bool Fresh);

/// <summary>The only component that asks GitHub for the latest stable release (ADR-0024).</summary>
public interface IAppUpdates
{
    AppUpdateStatus Current { get; }

    /// <summary>Joins a running check, returns the existing result within 15 minutes of the last completed attempt, otherwise checks.</summary>
    Task<AppUpdateCheckResult> CheckNowAsync(CancellationToken cancellationToken);
}

/// <summary>Starts the verified update of the installed application to the available release (ADR-0024).</summary>
public interface IAppUpdateStarter
{
    /// <summary>
    /// Returns once the on-demand updater task is started. Throws <see cref="ConflictException"/> (409) with a fixed text
    /// when the update cannot start now, and <see cref="UnprocessableException"/> when the task could not be started.
    /// A caller that leaves does not stop the start.
    /// </summary>
    Task StartAsync(string tag, CancellationToken cancellationToken);
}

/// <summary>
/// The anonymous view for the tray (ADR-0024). Version numbers and a fixed error code only: no check time, token,
/// session data, path or response text.
/// </summary>
public sealed record AppUpdatePublicDto(string CurrentVersion, string? LatestVersion, string? LatestTag, bool Available, string Error)
{
    public static AppUpdatePublicDto From(AppUpdateStatus status) =>
        new(status.CurrentVersion, status.LatestVersion, status.LatestTag, status.Available, status.Error);
}

/// <summary>The anonymous live check: the same fields plus whether this call asked GitHub, still without a check time.</summary>
public sealed record AppUpdatePublicCheckDto(string CurrentVersion, string? LatestVersion, string? LatestTag, bool Available, string Error, bool Fresh)
{
    public static AppUpdatePublicCheckDto From(AppUpdateCheckResult result) =>
        new(result.Status.CurrentVersion, result.Status.LatestVersion, result.Status.LatestTag, result.Status.Available, result.Status.Error, result.Fresh);
}

/// <summary>The authenticated view of the update state. <see cref="CanUpdate"/> is false on a source install.</summary>
public sealed record AppUpdateStateDto(
    string CurrentVersion,
    string? LatestVersion,
    string? LatestTag,
    bool Available,
    string Error,
    DateTimeOffset? CheckedAt,
    bool CanUpdate)
{
    public static AppUpdateStateDto From(AppUpdateStatus status, bool canUpdate) =>
        new(status.CurrentVersion, status.LatestVersion, status.LatestTag, status.Available, status.Error, status.CheckedAt, canUpdate);
}

/// <summary>The outcome of a live check: the state plus whether this call asked GitHub.</summary>
public sealed record AppUpdateCheckDto(
    string CurrentVersion,
    string? LatestVersion,
    string? LatestTag,
    bool Available,
    string Error,
    DateTimeOffset? CheckedAt,
    bool CanUpdate,
    bool Fresh)
{
    public static AppUpdateCheckDto From(AppUpdateCheckResult result, bool canUpdate) =>
        new(result.Status.CurrentVersion, result.Status.LatestVersion, result.Status.LatestTag, result.Status.Available,
            result.Status.Error, result.Status.CheckedAt, canUpdate, result.Fresh);
}
