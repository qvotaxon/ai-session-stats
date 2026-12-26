using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Snapshots;
using SessionInsights.Infrastructure.Tests.Snapshots;

namespace SessionInsights.Infrastructure.Tests.Consent;

internal sealed class AdvancingClock : TimeProvider
{
    private DateTimeOffset now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => now = now.AddMinutes(1);
}

internal sealed class FakeFileAccess : IConsentFileAccess
{
    public bool Succeeds { get; set; } = true;

    public Action<string>? OnRestrict { get; set; }

    public bool TryRestrictToCurrentUser(string file)
    {
        OnRestrict?.Invoke(file);
        return Succeeds;
    }
}

/// <summary>The real consent layer and the real store over a mock file system (or a real one), with the row builders of the store tests.</summary>
internal sealed class ConsentFixture
{
    public ConsentFixture(IFileSystem? real = null, string? root = null, IConsentFileAccess? fileAccess = null, ISnapshotFolderAccess? folderAccess = null)
    {
        Rows = new StoreFixture(real, root, folderAccess);
        FileAccess = fileAccess ?? Files;
        var options = Options.Create(new SessionInsightsOptions { DataRoot = Rows.Root });
        Store = new ConsentStore(Fs, options, FileAccess);
        Reader = new ConsentStateReader(Store, Fs, Catalogue);
        Gate = new ConsentGate(Reader);
        Snapshots = new SnapshotStore(Fs, options, Gate, Rows.Access, new ContributionIdBuilder(), SnapshotsLogger);
        // With the key, as the container wires it: without it a withdrawal would delete no key and no test would notice.
        Service = new ConsentService(
            Store, Reader, Snapshots, Catalogue, Clock, confirmationKey: new FolderConfirmationKey(Fs, options, FileAccess));
    }

    public StoreFixture Rows { get; }

    public IFileSystem Fs => Rows.Fs;

    public string Root => Rows.Root;

    public FakeFileAccess Files { get; } = new();

    public IConsentFileAccess FileAccess { get; }

    public AdvancingClock Clock { get; } = new();

    public Dictionary<string, int> Versions { get; } = new() { [ConsentKinds.UsageHistory] = 1, [ConsentKinds.AgentNames] = 1 };

    public Dictionary<(string, int), int> Revisions { get; } = new();

    public ConsentCatalogue Catalogue => new(Versions, Revisions);

    public ConsentStore Store { get; }

    public ConsentStateReader Reader { get; }

    public ConsentGate Gate { get; }

    public SnapshotStore Snapshots { get; }

    /// <summary>What <see cref="Snapshots"/> logged (read-only for the never-stored scan of #553).</summary>
    public ListLogger<SnapshotStore> SnapshotsLogger { get; } = new();

    public ConsentService Service { get; }

    /// <summary>A second store over the same files with no memory of the first, as a new process has (for example no cached "folder is ready").</summary>
    public SnapshotStore NewStoreProcess() =>
        new(Fs, Options.Create(new SessionInsightsOptions { DataRoot = Rows.Root }), Gate, Rows.Access, new ContributionIdBuilder(), new ListLogger<SnapshotStore>());

    /// <summary>The Clear flow over the same store and consent layer, with its own clock when the test needs a fixed instant.</summary>
    public UsageHistoryClear NewClear(TimeProvider? clock = null) => new(Store, Reader, Snapshots, clock ?? Clock);

    /// <summary>The usage history export (#553) on the store and consent layer that <see cref="Service"/> and <see cref="NewClear"/> use, so that it shares their gate.</summary>
    public UsageHistoryExport NewExport(TimeProvider? clock = null) => new(Snapshots, Store, Fs, clock ?? Clock);

    /// <summary>The start-a-new-project-key flow over the same consent layer and store.</summary>
    public UsageHistoryProjectKey NewProjectKey() => new(Store, Snapshots);

    /// <summary>The same flow over another store of the same files, for example <see cref="NewStoreProcess"/>.</summary>
    public UsageHistoryProjectKey NewProjectKeyOn(SnapshotStore snapshots) => new(Store, snapshots);

    public string ConsentsPath => Fs.Path.Combine(Root, "consents.json");

    public string Folder => Rows.Folder;

    public void Seed(string kindsJson) =>
        WriteRoot("consents.json", "{\"schemaVersion\":1,\"kinds\":{" + kindsJson + "}}");

    public static string Kind(string name, params string[] answers) =>
        "\"" + name + "\":{\"answers\":[" + string.Join(',', answers) + "]}";

    public static string Answer(string action, int version, int minute) =>
        "{\"action\":\"" + action + "\",\"textVersion\":" + version + ",\"at\":\"2026-12-01T10:" + minute.ToString("00") + ":00Z\"}";

    /// <summary>An answer with extra raw JSON members, for example <c>"revision":1</c>.</summary>
    public static string AnswerWith(string action, int version, int minute, params string[] members) =>
        Answer(action, version, minute)[..^1] + string.Concat(members.Select(member => "," + member)) + "}";

    public void WriteRoot(string name, string text)
    {
        var path = Fs.Path.Combine(Root, name);
        Fs.Directory.CreateDirectory(Fs.Path.GetDirectoryName(path)!);
        Fs.File.WriteAllText(path, text);
    }

    public void WriteFolder(string name, string text)
    {
        var path = Fs.Path.Combine(Folder, name);
        Fs.Directory.CreateDirectory(Fs.Path.GetDirectoryName(path)!);
        Fs.File.WriteAllText(path, text);
    }

    public string ReadConsents() => Fs.File.ReadAllText(ConsentsPath);

    public List<string> AsideFiles() =>
        Fs.Directory.Exists(Root) ? Fs.Directory.GetFiles(Root, "consents.unreadable-*.json").ToList() : [];

    /// <summary>Everything under the data root, relative to it.</summary>
    public List<string> AllFiles() =>
        Fs.Directory.Exists(Root)
            ? Fs.Directory.GetFiles(Root, "*", SearchOption.AllDirectories).Select(f => Fs.Path.GetRelativePath(Root, f)).Order().ToList()
            : [];

    public async Task GiveHistoryAsync() => (await Service.GiveAsync(ConsentKinds.UsageHistory, CancellationToken.None)).ShouldBeDone();

    public async Task GiveBothAsync()
    {
        await GiveHistoryAsync();
        (await Service.GiveAsync(ConsentKinds.AgentNames, CancellationToken.None)).ShouldBeDone();
    }

    public Task<SnapshotStoreResult> UpsertAsync(params ContributionRecord[] rows) =>
        Task.Run(async () => (await Snapshots.UpsertAsync(rows, [], StoreFixture.SessionsOf(rows), StoreFixture.Built, CancellationToken.None)).Result);

    /// <summary>A row builder: grants through the store of the rows fixture so that the salt exists, and returns a slice.</summary>
    public async Task<ContributionRecord> SliceAsync(string session = "s1")
    {
        await Rows.RefreshHasherAsync();
        return Rows.Slice("main.jsonl", StoreFixture.Day(12, 1), session: session);
    }
}

internal static class ChangeResultExtensions
{
    public static void ShouldBeDone(this ConsentChangeResult result)
    {
        if (result != ConsentChangeResult.Done)
        {
            throw new InvalidOperationException("Expected Done, got " + result);
        }
    }
}
