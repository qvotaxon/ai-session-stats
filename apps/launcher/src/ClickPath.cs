using System;
using System.Diagnostics;
using System.Threading;
using SessionInsights.Desktop;

namespace SessionInsights.Open;

internal enum LockResult
{
    Acquired,
    Busy,
    Abandoned,
}

// The session-local single-instance lock.
internal interface IClickLock
{
    LockResult TryAcquire();

    void Release();
}

// A named mutex is owned by the thread that took it: acquire and release on the same thread, without waiting.
internal sealed class ClickLock(string name) : IClickLock
{
    public const string DefaultName = @"Local\SessionInsights.ProtocolOpen";

    private Mutex? mutex;

    public LockResult TryAcquire()
    {
        mutex = new Mutex(false, name);
        try
        {
            if (mutex.WaitOne(0))
            {
                return LockResult.Acquired;
            }

            mutex.Dispose();
            mutex = null;
            return LockResult.Busy;
        }
        catch (AbandonedMutexException)
        {
            // The previous holder ended without releasing: this instance owns the mutex now and releases it.
            return LockResult.Abandoned;
        }
    }

    public void Release()
    {
        var held = mutex;
        mutex = null;
        if (held is null)
        {
            return;
        }

        try
        {
            held.ReleaseMutex();
        }
        finally
        {
            held.Dispose();
        }
    }
}

// Everything the click path does to the outside world, injected so the order can be tested.
internal sealed record ClickSeams(
    Func<ListenerState> ReadListener,
    Func<bool> Health,
    Func<string?> ReadTokenFile,
    Action<ProcessStartInfo> Start,
    Action<TimeSpan> Hold);

// The click path of a session-insights link: argument checks, the lock, the listener checks, the health probe, the token
// read and the browser start, in that order. Every failure ends without a token read and either opens nothing or, where
// ADR-0025 says so, the token-free startup page. No exception leaves it and it writes nothing.
internal sealed class ClickPath(IClickLock clickLock, ClickSeams seams, string tempPath)
{
    private const int Done = 0;
    private const int Refused = 1;
    private static readonly TimeSpan HoldTime = TimeSpan.FromSeconds(3);

    public int Run(string[] args, string rawCommandLine, string ownPath)
    {
        string route;
        string appFolder;
        try
        {
            if (args.Length != 1 || !RawCommandLine.TryGetLink(rawCommandLine, ownPath, out var link))
            {
                return Refused;
            }

            if (!string.Equals(args[0], link, StringComparison.Ordinal) || !LinkRule.IsValid(link))
            {
                return Refused;
            }

            var linkRoute = DashboardRoute.FromLink(link);
            var folder = System.IO.Path.GetDirectoryName(ownPath);
            if (linkRoute is null || string.IsNullOrEmpty(folder))
            {
                return Refused;
            }

            route = linkRoute;
            appFolder = folder;
        }
        catch (Exception)
        {
            return Refused;
        }

        LockResult acquired;
        try
        {
            acquired = clickLock.TryAcquire();
        }
        catch (Exception)
        {
            return Refused;
        }

        if (acquired == LockResult.Busy)
        {
            return Refused;
        }

        try
        {
            return acquired == LockResult.Abandoned ? Refused : Open(route, appFolder);
        }
        catch (Exception)
        {
            return Refused;
        }
        finally
        {
            ReleaseQuietly();
        }
    }

    private int Open(string route, string appFolder)
    {
        var first = ReadListener();
        var healthy = false;
        var recheck = ListenerState.None;
        if (first == ListenerState.Installed)
        {
            healthy = IsHealthy();
            if (healthy)
            {
                // Immediately before the token is read.
                recheck = ReadListener();
            }
        }

        var target = LaunchTarget.Build(first, healthy, recheck, ReadToken, route, appFolder);
        if (target.Kind == LaunchKind.Nothing || target.Url is null)
        {
            return Refused;
        }

        // The browser gets the temp folder as its working directory: the updater moves the app folder.
        seams.Start(new ProcessStartInfo(target.Url) { UseShellExecute = true, WorkingDirectory = tempPath });
        seams.Hold(HoldTime);
        return Done;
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

    private void ReleaseQuietly()
    {
        try
        {
            clickLock.Release();
        }
        catch (Exception)
        {
            // Nothing is logged; the process ends next.
        }
    }
}
