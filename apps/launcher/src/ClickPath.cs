using System;
using System.Diagnostics;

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

internal sealed class ClickLock(string name) : IClickLock
{
    public const string DefaultName = @"Local\SessionInsights.ProtocolOpen";

    public LockResult TryAcquire() => throw new NotImplementedException();

    public void Release() => throw new NotImplementedException();
}

// Everything the click path does to the outside world, injected so the order can be tested.
internal sealed record ClickSeams(
    Func<ListenerState> ReadListener,
    Func<bool> Health,
    Func<string?> ReadTokenFile,
    Action<ProcessStartInfo> Start,
    Action<TimeSpan> Hold);

// Declaration only until the implementation step.
internal sealed class ClickPath(IClickLock clickLock, ClickSeams seams, string tempPath)
{
    public int Run(string[] args, string rawCommandLine, string ownPath) => throw new NotImplementedException();
}
