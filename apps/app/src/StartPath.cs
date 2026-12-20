using System;
using SessionInsights.Desktop;

namespace SessionInsights.App;

// Everything the start verb does to the outside world, injected so the order can be tested.
internal sealed record StartSeams(
    Func<bool> UpdateLockHeld,
    Action<string> StartTask,
    Func<ListenerState> ReadListener,
    Func<bool> Health,
    Func<string?> ReadTokenFile,
    Action<string> OpenAddress,
    Func<long> ElapsedMilliseconds,
    Action<TimeSpan> Wait);

// The Start Menu launcher: starts the server and tray tasks, waits for the server and opens the dashboard under the
// rules of ADR-0025 and ADR-0027 (the decision table is LaunchTarget, shared with the protocol handler). Nothing is done
// while an update holds the update lock, and the wait ends as soon as one takes it. While another process listens on
// the port, nothing is opened and the health address is not probed. No exception from a seam leaves a decision half made:
// a failed listener lookup reads as another process, a failed probe as an unhealthy server.
internal sealed class StartPath(StartSeams seams, string appFolder)
{
    // The tasks in the order they are started: the server first, then the tray.
    public static readonly string[] TaskNames = ["SessionInsights", "SessionInsightsTray"];

    // The dashboard root; the Start Menu entry has no page of its own.
    private const string Route = "";

    public static readonly TimeSpan HealthWait = TimeSpan.FromSeconds(180);
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    private enum Attempt
    {
        // Nothing was opened, by rule.
        Nothing,

        // The server answered and the address that was opened is the dashboard's or, after a race, the startup page.
        ServerUp,

        // The server did not answer: the token-free startup page was opened.
        ServerNotUp,
    }

    public int Run()
    {
        if (LockHeld())
        {
            return Verbs.Done;
        }

        foreach (var name in TaskNames)
        {
            StartTaskQuietly(name);
        }

        // Pass 1 tries the server once and opens what the rules allow; pass 2 waits for it.
        if (Open() != Attempt.ServerNotUp)
        {
            return Verbs.Done;
        }

        var started = seams.ElapsedMilliseconds();
        while (true)
        {
            if (LockHeld())
            {
                return Verbs.Done;
            }

            var state = ReadListener();
            if (state == ListenerState.Other)
            {
                return Verbs.Done;
            }

            if (state == ListenerState.Installed && IsHealthy())
            {
                break;
            }

            if (seams.ElapsedMilliseconds() - started >= HealthWait.TotalMilliseconds)
            {
                // The startup page is already open; a server that never answered gets no second page.
                return Verbs.Done;
            }

            seams.Wait(PollInterval);
        }

        if (!LockHeld())
        {
            Open();
        }

        return Verbs.Done;
    }

    // One pass of the decision table: listener, then health, then (immediately before the token read) the listener again.
    private Attempt Open()
    {
        var first = ReadListener();
        var healthy = false;
        var recheck = ListenerState.None;
        if (first == ListenerState.Installed)
        {
            healthy = IsHealthy();
            if (healthy)
            {
                recheck = ReadListener();
            }
        }

        var target = LaunchTarget.Build(first, healthy, recheck, ReadToken, Route, appFolder);
        if (target.Kind == LaunchKind.Nothing || target.Url is null)
        {
            return Attempt.Nothing;
        }

        // The address goes from the decision table straight into the open, never through a command parameter.
        seams.OpenAddress(target.Url);
        return healthy ? Attempt.ServerUp : Attempt.ServerNotUp;
    }

    private bool LockHeld()
    {
        try
        {
            return seams.UpdateLockHeld();
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void StartTaskQuietly(string name)
    {
        try
        {
            seams.StartTask(name);
        }
        catch (Exception)
        {
            // A task that is missing or cannot start does not stop the dashboard from opening.
        }
    }

    private ListenerState ReadListener()
    {
        try
        {
            return seams.ReadListener();
        }
        catch (Exception)
        {
            return ListenerState.Other;
        }
    }

    private bool IsHealthy()
    {
        try
        {
            return seams.Health();
        }
        catch (Exception)
        {
            return false;
        }
    }

    private string? ReadToken()
    {
        try
        {
            return seams.ReadTokenFile();
        }
        catch (Exception)
        {
            return null;
        }
    }
}
