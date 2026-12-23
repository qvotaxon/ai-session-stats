using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Common;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>Links as the test says. A path is its own final path unless the test maps it.</summary>
internal sealed class FakeLinks : IEntryLinks
{
    public Dictionary<string, int> LinkFromCall { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string> FinalPaths { get; } = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, int> calls = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Runs at each link test, for a test that changes the disk during the decision.</summary>
    public Action<string>? OnTest { get; set; }

    public bool IsLink(string path)
    {
        OnTest?.Invoke(path);
        calls[path] = calls.GetValueOrDefault(path) + 1;
        return LinkFromCall.TryGetValue(path, out var from) && calls[path] >= from;
    }

    public string? FinalPath(string path) => FinalPaths.GetValueOrDefault(path, path);
}

/// <summary>The removal over a mock file system, with the content the app writes. No test here touches a real disk.</summary>
internal sealed class OwnDataRemovalFixture
{
    public const string Default = @"C:\Users\u\AppData\Local\SessionInsights";
    public const string SessionId = "0f8fad5b-d9cb-469f-a165-70867728950e";
    public const string Token = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJ0123-_9";

    public const string ContributionLine =
        """{"contributionId":"c","source":"claude","sessionId":"s","day":"2026-12-01","projectHash":"p","saltId":"x","readKind":"complete","schemaVersion":1}""";

    public const string NameLine = """{"contributionId":"c","kind":"skill","name":"review","count":1}""";
    public const string Salt = """{"saltId":"x","salt":"c2FsdA==","schemaVersion":1}""";
    public const string Cleared = """{"clearedAt":"2026-12-01T10:00:00+00:00","schemaVersion":1}""";
    public const string Consents = """{"schemaVersion":1,"kinds":{}}""";
    public const string Report = "{\"id\":\"r\",\"sessionId\":\"" + SessionId + "\",\"version\":1}";

    public OwnDataRemovalFixture(string root = @"D:\data")
    {
        Root = root;
        Fs.AddDirectory(root);
    }

    public string Root { get; set; }

    public MockFileSystem Fs { get; } = new(new Dictionary<string, MockFileData>(), @"C:\work");

    public FakeLinks Links { get; } = new();

    public List<TimeSpan> Waits { get; } = [];

    public Action<int>? OnWait { get; set; }

    public IFileSystem? FileSystem { get; set; }

    public string At(string relative) => Fs.Path.Combine(Root, relative);

    public void Add(string relative, string content = "") => Fs.AddFile(At(relative), new MockFileData(content));

    public void AddFolder(string relative) => Fs.AddDirectory(At(relative));

    public bool Has(string relative) => Fs.File.Exists(At(relative)) || Fs.Directory.Exists(At(relative));

    public OwnDataRemovalResult Run() =>
        new OwnDataRemoval(FileSystem ?? Fs, new SessionInsightsOptions { DataRoot = Root }, Default, Links, delay =>
        {
            Waits.Add(delay);
            OnWait?.Invoke(Waits.Count);
        }).Run();

    public List<string> Files() => [.. Fs.AllFiles.Order(StringComparer.OrdinalIgnoreCase)];

    public List<string> Folders() => [.. Fs.AllDirectories.Order(StringComparer.OrdinalIgnoreCase)];
}
