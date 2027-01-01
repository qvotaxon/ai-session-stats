using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

internal sealed class SwitchGate : IConsentGate
{
    public HashSet<string> Given { get; } = [ConsentKinds.UsageHistory];

    /// <summary>When set, <c>usage-history</c> reads as given for this many more calls only: a withdrawal that lands after them.</summary>
    public int? UsageHistoryTrueCalls { get; set; }

    public bool IsGiven(string consentKind)
    {
        if (consentKind == ConsentKinds.UsageHistory && UsageHistoryTrueCalls is { } left)
        {
            UsageHistoryTrueCalls = Math.Max(0, left - 1);
            return left > 0;
        }

        return Given.Contains(consentKind);
    }
}

internal sealed class FakeAccess : ISnapshotFolderAccess
{
    public bool Succeeds { get; set; } = true;

    public bool TryRestrictToCurrentUser(string folder) => Succeeds;
}

/// <summary>A mock file that lets a test look at, or fail, the move that replaces a file.</summary>
internal sealed class HookedFile(MockFileSystem fileSystem) : MockFile(fileSystem)
{
    public Action<string, string>? BeforeMove { get; set; }

    public Action<string>? BeforeDelete { get; set; }

    public Action<string>? BeforeReadAllText { get; set; }

    public Action<string>? BeforeReadAllBytes { get; set; }

    public Action<string>? BeforeReadAllLines { get; set; }

    public override string ReadAllText(string path)
    {
        BeforeReadAllText?.Invoke(path);
        return base.ReadAllText(path);
    }

    public override string[] ReadAllLines(string path)
    {
        BeforeReadAllLines?.Invoke(path);
        return base.ReadAllLines(path);
    }

    public override byte[] ReadAllBytes(string path)
    {
        BeforeReadAllBytes?.Invoke(path);
        return base.ReadAllBytes(path);
    }

    public override void Delete(string path)
    {
        BeforeDelete?.Invoke(path);
        base.Delete(path);
    }

    public override void Move(string sourceFileName, string destFileName, bool overwrite)
    {
        BeforeMove?.Invoke(sourceFileName, destFileName);
        base.Move(sourceFileName, destFileName, overwrite);
    }
}

/// <summary>A mock directory that lets a test look at, or fail, a delete, also a recursive one (which never goes through <see cref="HookedFile.Delete"/>).</summary>
internal sealed class HookedDirectory(MockFileSystem fileSystem) : MockDirectory(fileSystem, fileSystem.Directory.GetCurrentDirectory())
{
    public Action<string>? BeforeDirectoryDelete { get; set; }

    public Action<string>? BeforeEnumerate { get; set; }

    public override string[] GetFiles(string path)
    {
        BeforeEnumerate?.Invoke(path);
        return base.GetFiles(path);
    }

    public override string[] GetFiles(string path, string searchPattern)
    {
        BeforeEnumerate?.Invoke(path);
        return base.GetFiles(path, searchPattern);
    }

    public override string[] GetFileSystemEntries(string path)
    {
        BeforeEnumerate?.Invoke(path);
        return base.GetFileSystemEntries(path);
    }

    public override void Delete(string path)
    {
        BeforeDirectoryDelete?.Invoke(path);
        base.Delete(path);
    }

    public override void Delete(string path, bool recursive)
    {
        BeforeDirectoryDelete?.Invoke(path);
        base.Delete(path, recursive);
    }
}

internal sealed class HookedFileSystem(MockFileSystem inner, IFile file, IDirectory directory) : IFileSystem
{
    public IFile File => file;

    public IDirectory Directory => directory;

    public IFileInfoFactory FileInfo => inner.FileInfo;

    public IFileStreamFactory FileStream => inner.FileStream;

    public IPath Path => inner.Path;

    public IDirectoryInfoFactory DirectoryInfo => inner.DirectoryInfo;

    public IDriveInfoFactory DriveInfo => inner.DriveInfo;

    public IFileSystemWatcherFactory FileSystemWatcher => inner.FileSystemWatcher;

    public IFileVersionInfoFactory FileVersionInfo => inner.FileVersionInfo;

    public IRandomAccess RandomAccess => inner.RandomAccess;
}

/// <summary>A store over a mock file system (or a real one), a consent switch and the row builders of the tests.</summary>
internal sealed class StoreFixture
{
    private static readonly ContributionIdBuilder Ids = new();

    public static readonly DateTimeOffset Built = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private ProjectHasher? hasher;

    public StoreFixture(IFileSystem? real = null, string? root = null, ISnapshotFolderAccess? access = null)
    {
        Root = root ?? TestSupport.DataRoot;
        if (real is null)
        {
            Mock = new MockFileSystem();
            Hooked = new HookedFile(Mock);
            HookedDir = new HookedDirectory(Mock);
            Fs = new HookedFileSystem(Mock, Hooked, HookedDir);
        }
        else
        {
            Fs = real;
        }

        Access = access ?? Fake;
        Store = NewStore();
    }

    public MockFileSystem? Mock { get; }

    public HookedFile? Hooked { get; }

    public HookedDirectory? HookedDir { get; }

    public IFileSystem Fs { get; }

    public SwitchGate Gate { get; } = new();

    public FakeAccess Fake { get; } = new();

    public ISnapshotFolderAccess Access { get; }

    public ListLogger<SnapshotStore> Logger { get; } = new();

    public string Root { get; }

    public SnapshotStore Store { get; private set; }

    public string Folder => Fs.Path.Combine(Root, "snapshots");

    public string NamesFolder => Fs.Path.Combine(Folder, "names");

    public string LockPath => Fs.Path.Combine(Root, "snapshots.lock");

    public string MarkerPath => Fs.Path.Combine(Root, "snapshots.clear-pending");

    public string SaltPath => Fs.Path.Combine(Folder, "salt.json");

    public ProjectHasher Hasher => hasher ?? throw new InvalidOperationException("Call GrantAsync first.");

    public SnapshotStore NewStore() =>
        Store = new SnapshotStore(Fs, Options.Create(new SessionInsightsOptions { DataRoot = Root }), Gate, Access, Ids, Logger);

    public async Task GrantAsync()
    {
        (await Store.CreateSaltForGrantAsync(new GrantFacts(false, false, false), CancellationToken.None)).ShouldBeCreated();
        hasher = await Store.GetProjectHasherAsync(CancellationToken.None);
    }

    public async Task RefreshHasherAsync() => hasher = await Store.GetProjectHasherAsync(CancellationToken.None);

    /// <summary>
    /// A batch whose sessions list exactly the files of its rows, each read as its rows say (incomplete when any slice of it is), and
    /// whose sessions are not continuation-only: the common batch of the writer. Returns the batch-level result.
    /// </summary>
    public async Task<SnapshotStoreResult> UpsertAsync(params ContributionRecord[] rows) =>
        await UpsertAsync(rows, []);

    public async Task<SnapshotStoreResult> UpsertAsync(IReadOnlyList<ContributionRecord> rows, IReadOnlyList<NameRecord> names, DateTimeOffset? builtAt = null) =>
        (await Store.UpsertAsync(rows, names, SessionsOf(rows), builtAt ?? Built, CancellationToken.None)).Result;

    /// <summary>The same batch, with the sessions the test lists itself, and the full result back.</summary>
    public Task<SnapshotUpsertResult> UpsertSessionsAsync(
        IReadOnlyList<ContributionRecord> rows, IReadOnlyList<SessionRead> sessions, IReadOnlyList<NameRecord>? names = null, DateTimeOffset? builtAt = null) =>
        Store.UpsertAsync(rows, names ?? [], sessions, builtAt ?? Built, CancellationToken.None);

    /// <summary>One session read, listing the given files (null is the main file), all read the same way.</summary>
    public static SessionRead Read(string session, ReadKind kind, bool continuationOnly, params string?[] files) =>
        new("claude", session, continuationOnly, [.. files.Select(f => new FileRead(Ids.FileKey(f), kind))]);

    public static List<SessionRead> SessionsOf(IReadOnlyList<ContributionRecord> rows) =>
        [
            .. rows.GroupBy(r => (r.Source, r.SessionId)).Select(g => new SessionRead(
                g.Key.Source,
                g.Key.SessionId,
                false,
                [
                    .. g.Where(r => r.FileKey is not null).GroupBy(r => r.FileKey!).Select(f =>
                        new FileRead(f.Key, f.Any(r => r.ReadKind == ReadKind.Incomplete) ? ReadKind.Incomplete : ReadKind.Complete)),
                ])),
        ];

    public string IndexPath => Fs.Path.Combine(Folder, "index.json");

    public string JournalPath => Fs.Path.Combine(Folder, "write-pending.json");

    public ContributionRecord Slice(string? file, DateOnly day, string? model = "m1", long tokens = 10, ReadKind read = ReadKind.Complete, string session = "s1")
    {
        var fileKey = Ids.FileKey(file);
        return new ContributionRecord
        {
            ContributionId = Ids.ForSlice("claude", session, fileKey, day, model),
            Source = "claude",
            SessionId = session,
            Day = day,
            Model = model,
            InputTokens = tokens,
            ProjectHash = Hasher.Hash("C:/Projects/App"),
            SaltId = Hasher.SaltId,
            ReadKind = read,
            SchemaVersion = 1,
            FileKey = fileKey,
        };
    }

    public ContributionRecord Total(string kind, DateOnly day, long tokens, ReadKind read = ReadKind.Complete) => new()
    {
        ContributionId = Ids.ForSessionTotal("copilot", "s1", kind),
        Source = "copilot",
        SessionId = "s1",
        Day = day,
        SessionTotalKind = kind,
        InputTokens = tokens,
        ProjectHash = Hasher.Hash("C:/Projects/App"),
        SaltId = Hasher.SaltId,
        ReadKind = read,
        SchemaVersion = 1,
    };

    public string MonthPath(string month) => Fs.Path.Combine(Folder, month + ".jsonl");

    public string NamesPath(string month) => Fs.Path.Combine(NamesFolder, month + ".jsonl");

    public List<ContributionRecord> Stored(string month)
    {
        var path = MonthPath(month);
        if (!Fs.File.Exists(path))
        {
            return [];
        }

        return Fs.File.ReadAllLines(path)
            .Select(line => SnapshotJson.TryParse(line, out ContributionRecord? row) ? row : null)
            .OfType<ContributionRecord>()
            .ToList();
    }

    public List<NameRecord> StoredNames(string month)
    {
        var path = NamesPath(month);
        if (!Fs.File.Exists(path))
        {
            return [];
        }

        return Fs.File.ReadAllLines(path)
            .Select(line => SnapshotJson.TryParse(line, out NameRecord? row) ? row : null)
            .OfType<NameRecord>()
            .ToList();
    }

    /// <summary>Every file under the snapshots folder, relative to it.</summary>
    public List<string> FilesUnderFolder() =>
        Fs.Directory.Exists(Folder)
            ? Fs.Directory.GetFiles(Folder, "*", SearchOption.AllDirectories).Select(f => Fs.Path.GetRelativePath(Folder, f)).Order().ToList()
            : [];

    public static DateOnly Day(int month, int day, int year = 2026) => new(year, month, day);
}

internal static class GrantResultExtensions
{
    public static void ShouldBeCreated(this GrantSaltResult result)
    {
        if (result != GrantSaltResult.Created)
        {
            throw new InvalidOperationException($"Expected a salt to be created, got {result}.");
        }
    }
}
