using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Sessions;
using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

public sealed class HarnessUpdatesTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Copilot_removes_read_only_cache_files_even_when_the_command_fails(bool commandFails)
    {
        var token = TestContext.Current.CancellationToken;
        var fs = new MockFileSystem();
        var processes = Substitute.For<IProcessRunner>();
        string? cache = null;
        processes.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var spec = call.Arg<ProcessSpec>();
            cache = spec.Environment!["COPILOT_CACHE_HOME"];
            if (spec.Arguments.Contains("update"))
            {
                fs.AddFile(fs.Path.Combine(cache, "marketplaces", "repo", ".git", "objects", "pack", "test.pack"),
                    new MockFileData("pack") { Attributes = FileAttributes.ReadOnly });
            }
            return new ProcessResult(commandFails ? 1 : 0, """[{"name":"msdc-harness","version":"1.1.0"}]""", "");
        });
        var logger = new ListLogger<HarnessUpdates>();
        using var updates = CreateCacheUpdates(fs, processes, logger);

        await updates.StartAsync(token);
        try
        {
            await WaitForAsync(() => updates.Get().Single(s => s.Source == "copilot").Status is "checked" or "error", token);
        }
        finally
        {
            await updates.StopAsync(token);
        }

        updates.Get().Single(s => s.Source == "copilot").Status.ShouldBe(commandFails ? "error" : "checked");
        fs.Directory.Exists(cache.ShouldNotBeNull()).ShouldBeFalse();
        // Not an AI call (#873): plugin commands only, with nothing on standard input.
        var specs = processes.ReceivedCalls().Select(call => (ProcessSpec)call.GetArguments()[0]!).ToList();
        specs.ShouldNotBeEmpty();
        specs.ShouldAllBe(spec => spec.StandardInput == null && spec.Arguments[0] == "plugin");
        logger.Entries.ShouldNotContain(e => e.Message.Contains("Could not remove", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Copilot_removes_a_real_read_only_cache_without_changing_symbolic_link_targets()
    {
        var token = TestContext.Current.CancellationToken;
        var disk = new FileSystem();
        var sandbox = disk.Directory.CreateTempSubdirectory("session-insights-cleanup-test-").FullName;
        var outside = disk.Path.Combine(sandbox, "keep");
        disk.File.WriteAllText(outside, "keep");
        disk.File.SetAttributes(outside, FileAttributes.ReadOnly);
        var path = Substitute.For<IPath>();
        path.GetTempPath().Returns(sandbox);
        path.GetFileName(Arg.Any<string>()).Returns(call => disk.Path.GetFileName(call.Arg<string>()));
        var system = Substitute.For<IFileSystem>();
        system.Directory.Returns(disk.Directory);
        system.File.Returns(disk.File);
        system.Path.Returns(path);
        var processes = Substitute.For<IProcessRunner>();
        string? cache = null;
        string? pack = null;
        processes.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var spec = call.Arg<ProcessSpec>();
            cache = spec.Environment!["COPILOT_CACHE_HOME"];
            if (spec.Arguments.Contains("update"))
            {
                var packs = disk.Path.Combine(cache, ".git", "objects", "pack");
                disk.Directory.CreateDirectory(packs);
                pack = disk.Path.Combine(packs, "test.pack");
                disk.File.WriteAllText(pack, "pack");
                disk.File.SetAttributes(pack, FileAttributes.ReadOnly);
                // Windows may require privileges to create symbolic links; its read-only deletion is still exercised.
                if (!OperatingSystem.IsWindows())
                {
                    disk.Directory.CreateSymbolicLink(disk.Path.Combine(cache, "directory-link"), sandbox);
                    disk.File.CreateSymbolicLink(disk.Path.Combine(cache, "file-link"), outside);
                }
            }
            return new ProcessResult(0, """[{"name":"msdc-harness","version":"1.1.0"}]""", "");
        });
        var logger = new ListLogger<HarnessUpdates>();
        using var updates = CreateCacheUpdates(system, processes, logger);
        try
        {
            await updates.StartAsync(token);
            try
            {
                await WaitForAsync(() => updates.Get().Single(s => s.Source == "copilot").Status == "checked", token);
            }
            finally
            {
                await updates.StopAsync(token);
            }
            disk.Directory.Exists(cache.ShouldNotBeNull()).ShouldBeFalse();
            disk.File.Exists(pack.ShouldNotBeNull()).ShouldBeFalse();
            disk.File.ReadAllText(outside).ShouldBe("keep");
            (disk.File.GetAttributes(outside) & FileAttributes.ReadOnly).ShouldBe(FileAttributes.ReadOnly);
            logger.Entries.ShouldNotContain(e => e.Message.Contains("Could not remove", StringComparison.Ordinal));
        }
        finally
        {
            disk.File.SetAttributes(outside, FileAttributes.Normal);
            if (pack is not null && disk.File.Exists(pack)) { disk.File.SetAttributes(pack, FileAttributes.Normal); }
            if (cache is not null && disk.Directory.Exists(cache)) { disk.Directory.Delete(cache, recursive: true); }
            disk.Directory.Delete(sandbox, recursive: true);
        }
    }

    [Fact]
    public async Task Copilot_removes_only_matching_cache_directories_older_than_the_run()
    {
        var token = TestContext.Current.CancellationToken;
        var fs = new MockFileSystem();
        var start = DateTimeOffset.UtcNow;
        var clock = Substitute.For<TimeProvider>();
        clock.GetUtcNow().Returns(start);
        var temp = fs.Path.GetTempPath();
        var old = fs.Path.Combine(temp, "session-insights-copilot-old");
        var sameAge = fs.Path.Combine(temp, "session-insights-copilot-current");
        var newer = fs.Path.Combine(temp, "session-insights-copilot-newer");
        var unrelated = fs.Path.Combine(temp, "other-cache");
        var nested = fs.Path.Combine(unrelated, "session-insights-copilot-nested");
        foreach (var path in new[] { old, sameAge, newer, unrelated, nested })
        {
            fs.AddFile(fs.Path.Combine(path, "keep"), new MockFileData("data") { Attributes = FileAttributes.ReadOnly });
            fs.Directory.SetCreationTimeUtc(path, start.UtcDateTime.AddDays(-1));
        }
        fs.Directory.SetCreationTimeUtc(sameAge, start.UtcDateTime);
        fs.Directory.SetCreationTimeUtc(newer, start.UtcDateTime.AddDays(1));
        var matchingFile = fs.Path.Combine(temp, "session-insights-copilot-file");
        fs.AddFile(matchingFile, new MockFileData("keep"));
        var processes = Substitute.For<IProcessRunner>();
        processes.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            fs.Directory.Exists(old).ShouldBeFalse();
            return new ProcessResult(0, """[{"name":"msdc-harness","version":"1.1.0"}]""", "");
        });
        using var updates = CreateCacheUpdates(fs, processes, new ListLogger<HarnessUpdates>(), clock);

        await updates.StartAsync(token);
        try
        {
            await WaitForAsync(() => updates.Get().Single(s => s.Source == "copilot").Status == "checked", token);
        }
        finally
        {
            await updates.StopAsync(token);
        }

        fs.Directory.Exists(old).ShouldBeFalse();
        foreach (var path in new[] { sameAge, newer, unrelated, nested })
        {
            fs.File.Exists(fs.Path.Combine(path, "keep")).ShouldBeTrue();
        }
        fs.File.Exists(matchingFile).ShouldBeTrue();
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task Copilot_logs_cleanup_failure_once_without_paths_and_retries_on_the_next_run(Type failureType)
    {
        var token = TestContext.Current.CancellationToken;
        var fs = new MockFileSystem();
        var directory = Substitute.For<IDirectory>();
        directory.CreateTempSubdirectory(Arg.Any<string>()).Returns(call => fs.Directory.CreateTempSubdirectory(call.Arg<string>()));
        directory.EnumerateDirectories(Arg.Any<string>(), Arg.Any<string>()).Returns(call =>
            fs.Directory.EnumerateDirectories(call.ArgAt<string>(0), call.ArgAt<string>(1)));
        directory.EnumerateFileSystemEntries(Arg.Any<string>()).Returns(call => fs.Directory.EnumerateFileSystemEntries(call.Arg<string>()));
        directory.Exists(Arg.Any<string>()).Returns(call => fs.Directory.Exists(call.Arg<string>()));
        directory.GetCreationTimeUtc(Arg.Any<string>()).Returns(call => fs.Directory.GetCreationTimeUtc(call.Arg<string>()));
        var failDelete = true;
        directory.When(d => d.Delete(Arg.Any<string>(), Arg.Any<bool>())).Do(call =>
        {
            if (failDelete) { throw (Exception)Activator.CreateInstance(failureType, "private-path-and-credentials")!; }
            fs.Directory.Delete(call.Arg<string>(), call.Arg<bool>());
        });
        var system = Substitute.For<IFileSystem>();
        system.Directory.Returns(directory);
        system.File.Returns(fs.File);
        system.Path.Returns(fs.Path);
        var processes = Substitute.For<IProcessRunner>();
        string? firstCache = null;
        processes.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            firstCache ??= call.Arg<ProcessSpec>().Environment!["COPILOT_CACHE_HOME"];
            return new ProcessResult(0, """[{"name":"msdc-harness","version":"1.1.0"}]""", "");
        });
        var logger = new ListLogger<HarnessUpdates>();
        using (var updates = CreateCacheUpdates(system, processes, logger))
        {
            await updates.StartAsync(token);
            try
            {
                await WaitForAsync(() => updates.Get().Single(s => s.Source == "copilot").Status == "checked", token);
            }
            finally
            {
                await updates.StopAsync(token);
            }
        }
        var leftover = firstCache.ShouldNotBeNull();
        fs.Directory.Exists(leftover).ShouldBeTrue();
        var warning = logger.Entries.Where(e => e.Message.Contains("Could not remove", StringComparison.Ordinal)).ShouldHaveSingleItem();
        warning.Properties["CacheName"].ShouldBe(fs.Path.GetFileName(leftover));
        warning.Properties["ErrorType"].ShouldBe(failureType.Name);
        logger.AllText().ShouldAllBe(text => !text.Contains(fs.Path.GetTempPath(), StringComparison.Ordinal) &&
            !text.Contains("private-path-and-credentials", StringComparison.Ordinal));

        failDelete = false;
        fs.Directory.SetCreationTimeUtc(leftover, DateTime.UtcNow.AddDays(-1));
        using var retry = CreateCacheUpdates(system, processes, logger);
        await retry.StartAsync(token);
        try
        {
            await WaitForAsync(() => retry.Get().Single(s => s.Source == "copilot").Status == "checked", token);
        }
        finally
        {
            await retry.StopAsync(token);
        }
        fs.Directory.EnumerateDirectories(fs.Path.GetTempPath(), "session-insights-copilot-*").ShouldBeEmpty();
    }

    private static HarnessUpdates CreateCacheUpdates(
        IFileSystem fs, IProcessRunner processes, ListLogger<HarnessUpdates> logger, TimeProvider? clock = null)
    {
        var inventory = Substitute.For<IHarnessInventory>();
        inventory.GetAsync(Arg.Any<CancellationToken>(), true).Returns(
            (IReadOnlyList<HarnessInventoryDto>)
            [
                new("claude", "notInstalled", Now, [], null),
                new("copilot", "installed", Now, [new("1.0.0", true, "user")], null),
            ]);
        var locator = Substitute.For<IExecutableLocator>();
        locator.Locate(Arg.Any<string>()).Returns("/bin/copilot");
        return new HarnessUpdates(inventory, locator, processes, fs, Options(), clock ?? TimeProvider.System, logger);
    }

    [Theory]
    [InlineData("remote", ".github/plugin/marketplace.json", "./plugins/harness", "0.29.0", null, null, null)]
    [InlineData("pinned", ".claude-plugin/marketplace.json", "plugins/harness", null, "0.28.0", null, null)]
    [InlineData("local", "marketplace.json", "./", null, "0.29.0", null, null)]
    [InlineData("remote", "marketplace.json", "./plugins/harness", "0.29.0-rc.1", "0.29.0", null,
        "The marketplace did not provide a supported stable plugin version.")]
    [InlineData("remote", "marketplace.json", "../outside", null, "0.29.0", null,
        "The plugin manifest must be inside its marketplace.")]
    [InlineData("remote", "marketplace.json", "./plugins/harness", null, "0.28.0", "0.29.0", null)]
    public async Task Copilot_reads_refreshed_metadata_when_browse_omits_version(
        string registration, string catalogPath, string path, string? catalogVersion, string? manifestVersion,
        string? rootManifestVersion, string? error)
    {
        var token = TestContext.Current.CancellationToken;
        var fs = new MockFileSystem();
        var options = Options();
        var localRoot = fs.Path.Combine(fs.Path.GetTempPath(), "local-marketplace");
        options.Value.CopilotHome = fs.Path.Combine(fs.Path.GetTempPath(), "custom-copilot");
        var inventory = Substitute.For<IHarnessInventory>();
        inventory.GetAsync(Arg.Any<CancellationToken>(), true).Returns(
            (IReadOnlyList<HarnessInventoryDto>)
            [
                new("claude", "notInstalled", Now, [], null),
                new("copilot", "installed", Now, [new("0.28.0", true, null)], null),
            ]);
        var locator = Substitute.For<IExecutableLocator>();
        locator.Locate("copilot").Returns("/bin/copilot");
        var processes = Substitute.For<IProcessRunner>();
        string? cache = null;
        processes.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var spec = call.Arg<ProcessSpec>();
            spec.Environment!["COPILOT_HOME"].ShouldBe(options.Value.CopilotHome);
            var commandCache = spec.Environment["COPILOT_CACHE_HOME"];
            if (spec.Arguments.SequenceEqual(new[] { "plugin", "marketplace", "update", "msdc-plugins" }))
            {
                cache = commandCache;
                var root = registration switch
                {
                    "local" => localRoot,
                    "pinned" => fs.Path.Combine(cache, "marketplaces", "_pinned", "owner-repo-pinned"),
                    _ => fs.Path.Combine(cache, "marketplaces", "owner-repo"),
                };
                var catalog = System.Text.Json.JsonSerializer.Serialize(new
                {
                    name = "msdc-plugins",
                    // This is the marketplace's own version and must not be used for the plugin.
                    metadata = new { version = "9.0.0" },
                    plugins = new[] { new { name = "msdc-harness", version = catalogVersion, source = path } },
                });
                fs.AddFile(fs.Path.Combine(root, catalogPath), new MockFileData(catalog));
                if (manifestVersion is not null)
                {
                    fs.AddFile(fs.Path.GetFullPath(fs.Path.Combine(root, path, ".claude-plugin", "plugin.json")),
                        new MockFileData($$"""{"name":"msdc-harness","version":"{{manifestVersion}}"}"""));
                }
                if (rootManifestVersion is not null)
                {
                    fs.AddFile(fs.Path.GetFullPath(fs.Path.Combine(root, path, "plugin.json")),
                        new MockFileData($$"""{"$schema":"https://agent-plugins.org/schemas/1.0.0/plugin.schema.json","name":"msdc-harness","version":"{{rootManifestVersion}}"}"""));
                }
                return new ProcessResult(0, "", "");
            }
            commandCache.ShouldBe(cache);
            if (spec.Arguments.SequenceEqual(new[] { "plugin", "marketplace", "browse", "msdc-plugins", "--json" }))
            {
                return new ProcessResult(0, """[{"name":"msdc-harness","description":"Harness","marketplace":"msdc-plugins"}]""", "");
            }
            spec.Arguments.ShouldBe(new[] { "plugin", "marketplace", "list", "--json" });
            registration.ShouldBe("local");
            var list = System.Text.Json.JsonSerializer.Serialize(new[] { new { name = "msdc-plugins", source = "Local: " + localRoot } });
            return new ProcessResult(0, list, "");
        });
        using var updates = new HarnessUpdates(inventory, locator, processes, fs,
            options, TimeProvider.System, NullLogger<HarnessUpdates>.Instance);
        HarnessUpdateDto State() => updates.Get().Single(s => s.Source == "copilot");

        await updates.StartAsync(token);
        try
        {
            await WaitForAsync(() => State().Status is "checked" or "error", token);
            var state = State();
            var expectedVersion = error is null ? catalogVersion ?? rootManifestVersion ?? manifestVersion : null;
            state.Status.ShouldBe(error is null ? "checked" : "error");
            state.Error.ShouldBe(error);
            state.LatestVersion.ShouldBe(expectedVersion);
            state.Available.ShouldBe(expectedVersion == "0.29.0");
        }
        finally
        {
            await updates.StopAsync(token);
        }
        fs.Directory.Exists(cache.ShouldNotBeNull()).ShouldBeFalse();
    }

    [Fact]
    public async Task Copilot_update_uses_the_configured_plugin_and_marketplace_names()
    {
        var token = TestContext.Current.CancellationToken;
        var options = Options();
        options.Value.HarnessPluginName = "acme-harness";
        options.Value.HarnessMarketplace = "acme-plugins";
        var updated = false;
        var inventory = Substitute.For<IHarnessInventory>();
        inventory.GetAsync(Arg.Any<CancellationToken>(), true).Returns(_ =>
            (IReadOnlyList<HarnessInventoryDto>)
            [
                new("claude", "notInstalled", Now, [], null),
                new("copilot", "installed", Now, [new(updated ? "0.29.0" : "0.28.0", true, "user")], null),
            ]);
        var locator = Substitute.For<IExecutableLocator>();
        locator.Locate(Arg.Any<string>()).Returns("/bin/cli");
        var processes = Substitute.For<IProcessRunner>();
        processes.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var arguments = call.Arg<ProcessSpec>().Arguments;
            if (arguments.SequenceEqual(new[] { "plugin", "marketplace", "browse", "acme-plugins", "--json" }))
            {
                return new ProcessResult(0, """[{"name":"acme-harness","version":"0.29.0"},{"name":"msdc-harness","version":"9.9.9"}]""", "");
            }

            updated |= arguments.SequenceEqual(new[] { "plugin", "update", "acme-harness@acme-plugins" });
            return new ProcessResult(0, "", "");
        });
        using var updates = new HarnessUpdates(inventory, locator, processes, new MockFileSystem(),
            options, TimeProvider.System, NullLogger<HarnessUpdates>.Instance);
        HarnessUpdateDto State() => updates.Get().Single(s => s.Source == "copilot");

        await updates.StartAsync(token);
        try
        {
            await WaitForAsync(() => State().Available, token);
            updates.Start("copilot");
            await WaitForAsync(() => State().Status is "succeeded" or "error", token);
            State().Status.ShouldBe("succeeded");
        }
        finally
        {
            await updates.StopAsync(token);
        }

        updated.ShouldBeTrue();
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Queued_checks_preserve_installation_completion_and_outcome(bool installSucceeds, bool checkSucceeds)
    {
        var token = TestContext.Current.CancellationToken;
        var installStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishInstall = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checkStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishCheck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inventory = Substitute.For<IHarnessInventory>();
        var locator = Substitute.For<IExecutableLocator>();
        locator.Locate(Arg.Any<string>()).Returns("/bin/cli");
        var processes = Substitute.For<IProcessRunner>();
        var installed = false;
        var queuedCheck = false;
        var inventoryCalls = 0;
        inventory.GetAsync(Arg.Any<CancellationToken>(), true).Returns(async call =>
        {
            var isQueuedCheck = queuedCheck && Interlocked.Increment(ref inventoryCalls) >= (installSucceeds ? 3 : 2);
            if (isQueuedCheck)
            {
                checkStarted.TrySetResult();
                await finishCheck.Task.WaitAsync(call.Arg<CancellationToken>());
            }
            return (IReadOnlyList<HarnessInventoryDto>)new HarnessInventoryDto[]
            {
                new("claude", "notInstalled", Now, [], null),
                new("copilot", isQueuedCheck && !checkSucceeds ? "error" : "installed", Now,
                    [new(installed ? "1.1.0" : "1.0.0", true, "user")], "Inventory unavailable."),
            };
        });
        processes.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var args = call.Arg<ProcessSpec>().Arguments;
            if (args.SequenceEqual(new[] { "plugin", "update", "msdc-harness@msdc-plugins" }))
            {
                installStarted.TrySetResult();
                await finishInstall.Task.WaitAsync(call.Arg<CancellationToken>());
                installed = installSucceeds;
                queuedCheck = true;
                return new ProcessResult(installSucceeds ? 0 : 1, "", "");
            }
            return new ProcessResult(0, """[{"name":"msdc-harness","version":"1.1.0"}]""", "");
        });
        using var updates = new HarnessUpdates(inventory, locator, processes, new MockFileSystem(),
            Options(), TimeProvider.System, NullLogger<HarnessUpdates>.Instance);
        HarnessUpdateDto State() => updates.Get().Single(s => s.Source == "copilot");

        await updates.StartAsync(token);
        try
        {
            await WaitForAsync(() => State().Status == "checked", token);
            State().CompletedAt.ShouldBeNull();
            State().CompletionStatus.ShouldBeNull();
            updates.Start("copilot");
            await installStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            updates.Check();
            finishInstall.SetResult();
            await checkStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), token);

            var completion = State();
            completion.Status.ShouldBe("checking");
            completion.CompletedAt.ShouldNotBeNull();
            completion.CompletionStatus.ShouldBe(installSucceeds ? "succeeded" : "error");
            if (installSucceeds) { completion.CompletionError.ShouldBeNull(); }
            else { completion.CompletionError.ShouldNotBeNull().ShouldContain("Plugin command failed."); }

            finishCheck.SetResult();
            await WaitForAsync(() => State().Status != "checking", token);
            var afterCheck = State();
            afterCheck.Status.ShouldBe(checkSucceeds ? "checked" : "error");
            afterCheck.CompletedAt.ShouldBe(completion.CompletedAt);
            afterCheck.CompletionStatus.ShouldBe(completion.CompletionStatus);
            afterCheck.CompletionError.ShouldBe(completion.CompletionError);

            if (afterCheck.Available)
            {
                var retry = updates.Start("copilot");
                retry.CompletedAt.ShouldBe(completion.CompletedAt);
                retry.CompletionStatus.ShouldBe(completion.CompletionStatus);
                retry.CompletionError.ShouldBe(completion.CompletionError);
            }
        }
        finally
        {
            finishInstall.TrySetResult();
            finishCheck.TrySetResult();
            await updates.StopAsync(token);
        }
    }

    private static async Task WaitForAsync(Func<bool> condition, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition()) { await Task.Delay(10, timeout.Token); }
    }
}
