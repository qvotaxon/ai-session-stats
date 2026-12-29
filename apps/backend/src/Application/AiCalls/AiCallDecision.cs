using SessionInsights.Application.Common;

namespace SessionInsights.Application.AiCalls;

/// <summary>Why the gate blocked a call. Each describes the setup, never the person.</summary>
public static class AiCallReasons
{
    public const string ConsentRequired = "consent-required";
    public const string OwnSessionsNotConfirmed = "own-sessions-not-confirmed";
    public const string ConsentCheckFailed = "consent-check-failed";
}

/// <param name="Allowed">Whether the call may start.</param>
/// <param name="Reason">One of <see cref="AiCallReasons"/> when blocked, else null.</param>
/// <param name="ConsentKind">The consent kind the blocked call needs, else null.</param>
public sealed record AiCallDecision(bool Allowed, string? Reason = null, string? ConsentKind = null);

/// <param name="Decision">What the gate decided directly before the start.</param>
/// <param name="Process">The result of the process, or null when the call was blocked and nothing started.</param>
public sealed record AiCallResult(AiCallDecision Decision, ProcessResult? Process);
