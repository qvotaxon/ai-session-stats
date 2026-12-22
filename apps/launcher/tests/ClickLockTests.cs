using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

// The real named mutex, under a name that is unique to each test.
public sealed class ClickLockTests
{
    private static string UniqueName() => @"Local\SessionInsights.Tests." + Guid.NewGuid().ToString("N");

    // Runs the work on its own thread (a mutex belongs to the thread that took it) and brings an exception back.
    internal static T OnNewThread<T>(Func<T> work)
    {
        var results = new List<T>(1);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                results.Add(work());
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }

        return results[0];
    }

    // Thread.Join returns when the managed thread has ended, which can be a moment before Windows has torn the thread down
    // and abandoned its mutex; until then the mutex still reads as held (Busy, which acquires nothing). Retry on Busy only,
    // for a bounded time: the caller still checks the result.
    internal static LockResult AcquireWhenNotBusy(IClickLock clickLock)
    {
        var result = clickLock.TryAcquire();
        for (var attempt = 0; result == LockResult.Busy && attempt < 500; attempt++)
        {
            Thread.Sleep(10);
            result = clickLock.TryAcquire();
        }

        return result;
    }

    [Fact]
    public void The_first_holder_acquires_and_a_second_instance_on_another_thread_is_busy()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows named mutex.");
        var name = UniqueName();
        var first = new ClickLock(name);
        first.TryAcquire().ShouldBe(LockResult.Acquired);
        try
        {
            OnNewThread(() => new ClickLock(name).TryAcquire()).ShouldBe(LockResult.Busy);
        }
        finally
        {
            first.Release();
        }
    }

    [Fact]
    public void A_released_lock_can_be_acquired_again()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows named mutex.");
        var name = UniqueName();
        var first = new ClickLock(name);
        first.TryAcquire().ShouldBe(LockResult.Acquired);
        first.Release();

        OnNewThread(() =>
        {
            var other = new ClickLock(name);
            var result = other.TryAcquire();
            other.Release();
            return result;
        }).ShouldBe(LockResult.Acquired);
    }

    [Fact]
    public void A_holder_that_ended_without_releasing_is_reported_as_abandoned_and_the_lock_is_free_after_release()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows named mutex.");
        var name = UniqueName();
        // The holder stays referenced until the end: if it were collected after its thread ended, its finalizer would close
        // the mutex handle, Windows would remove the mutex and nothing would be abandoned.
        var holder = new ClickLock(name);
        OnNewThread(() => holder.TryAcquire()).ShouldBe(LockResult.Acquired);

        var next = new ClickLock(name);
        AcquireWhenNotBusy(next).ShouldBe(LockResult.Abandoned);
        next.Release();

        var after = new ClickLock(name);
        after.TryAcquire().ShouldBe(LockResult.Acquired);
        after.Release();
        GC.KeepAlive(holder);
    }
}
