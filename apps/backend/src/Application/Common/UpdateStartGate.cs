using System;

namespace SessionInsights.Application.Common;

/// <summary>
/// Set from the moment the server accepts an update start. While it is set, new report and Evolve runs are refused (ADR-0024),
/// so an update does not stop a run that has only just begun. It opens by itself after 10 minutes, for an updater that refused
/// before it stopped the server.
/// </summary>
public interface IUpdateStartGate
{
    bool IsStarting { get; }

    /// <summary>Sets the gate. False when it is already set, so a second start is refused.</summary>
    bool TryMarkStarting();

    /// <summary>Opens the gate again, when the start failed.</summary>
    void Clear();

    /// <summary>
    /// Registers a report or Evolve start that has passed the gate but whose run has not ended yet. Throws a conflict when the
    /// gate is set. The check and the registration are one step, and <see cref="TryMarkStarting"/> sees the registration, so an
    /// update start and a run start can never both succeed. Dispose it when the start is over.
    /// </summary>
    IDisposable EnterStart();

    /// <summary>True while a start registered with <see cref="EnterStart"/> has not been disposed.</summary>
    bool HasStartsInFlight { get; }
}

public static class UpdateStartGateMessages
{
    public const string Refusal = "An update is starting. Try again in a few minutes.";

    /// <summary>The ProblemDetails `code` of that 409, so a client can tell it from "a report is already running".</summary>
    public const string RefusalCode = "update_starting";

    /// <summary>The ProblemDetails `code` of the 409 for a report start while a run of that session is queued or running.</summary>
    public const string ReportRunningCode = "report_running";
}
