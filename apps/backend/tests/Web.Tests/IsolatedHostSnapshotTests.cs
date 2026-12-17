using System;
using System.IO;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary>
/// The confinement check compares a snapshot of the default data folder before and after a test host ran. Programs outside the server
/// write a few files there (the Claude status line and the tray), so those are left out by name; anything else must still be seen.
/// </summary>
public sealed class IsolatedHostSnapshotTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "si-snapshot-" + Guid.NewGuid().ToString("N"));

    public IsolatedHostSnapshotTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, true);

    private void Write(string relativePath, string content)
    {
        var path = Path.Combine(folder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Theory]
    [InlineData("claude-allowance.json")]
    [InlineData("Claude-Allowance.json")]
    [InlineData("claude-allowance.json.4242.tmp")]
    [InlineData("notifications-state.json")]
    [InlineData("notifications-state.0123456789abcdef0123456789abcdef.tmp")]
    [InlineData("Notifications-State.0123456789ABCDEF0123456789ABCDEF.TMP")]
    public void A_write_by_a_known_outside_program_does_not_change_the_snapshot(string name)
    {
        Write("token", "x");
        var before = IsolatedHostFactory.Snapshot(folder);

        Write(name, "outside");

        IsolatedHostFactory.Snapshot(folder).ShouldBe(before);
    }

    [Theory]
    [InlineData("claude-allowance.json.bak")]
    [InlineData("claude-allowance.json.abc.tmp")]
    [InlineData("claude-allowance.json.4242.tmp.x")]
    [InlineData("other.json")]
    [InlineData("notifications.json")]
    [InlineData("sub/claude-allowance.json")]
    [InlineData("sub/notifications-state.json")]
    [InlineData("sub/claude-allowance.json.4242.tmp")]
    [InlineData("notifications-state.abc.tmp")]
    [InlineData("notifications-state.0123456789abcdef0123456789abcdef.tmp.x")]
    [InlineData("notifications-state.0123456789abcdef0123456789abcdef.bak")]
    [InlineData("notifications-state.01234567-89ab-cdef-0123-456789abcdef.tmp")]
    [InlineData("notifications-state.0123456789abcdef0123456789abcdeg.tmp")]
    [InlineData("sub/notifications-state.0123456789abcdef0123456789abcdef.tmp")]
    public void A_write_to_any_other_file_changes_the_snapshot(string name)
    {
        Write("token", "x");
        var before = IsolatedHostFactory.Snapshot(folder);

        Write(name, "inside");

        IsolatedHostFactory.Snapshot(folder).ShouldNotBe(before);
    }
}
