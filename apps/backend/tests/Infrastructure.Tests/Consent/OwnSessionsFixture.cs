using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Tests.Snapshots;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The folders a test says are raised; each read gives the next reading, and the last one repeats. It counts the reads. Made-up volume and user only.</summary>
internal sealed class FakeOwnFolders : IOwnSessionsFolders
{
    private readonly List<SourceFolderReading> readings = [OwnSessionsFixture.NoFlag];
    private int next;

    public int Reads { get; private set; }

    public Exception? Throws { get; set; }

    public SourceFolderReading Reading
    {
        get => readings[Math.Min(next, readings.Count - 1)];
        set
        {
            readings.Clear();
            readings.Add(value);
            next = 0;
        }
    }

    public void Then(SourceFolderReading reading) => readings.Add(reading);

    public SourceFolderReading ReadSources()
    {
        Reads++;
        if (Throws is not null)
        {
            throw Throws;
        }

        return readings[Math.Min(next++, readings.Count - 1)];
    }
}

/// <summary>The consent fixture with the own-sessions confirmation wired in: a fake folder reader, the key file and a service that uses both.</summary>
internal sealed class OwnSessionsFixture
{
    public const string Volume = @"\\?\Volume{00000000-0000-0000-0000-000000000001}";
    public const string ClaudeFinal = Volume + @"\Users\example-user\.claude";
    public const string CopilotFinal = Volume + @"\Users\example-user\.copilot";

    public static readonly SourceFolderReading NoFlag = new(new FolderFlags(false, false, false, false), [], true);

    public OwnSessionsFixture(ConsentFixture? fx = null, FakeOwnFolders? folders = null, SessionInsights.Application.Snapshots.ISnapshotStore? snapshots = null)
    {
        Fx = fx ?? new ConsentFixture();
        Folders = folders ?? new FakeOwnFolders();
        Key = new FolderConfirmationKey(Fx.Fs, Options.Create(new SessionInsightsOptions { DataRoot = Fx.Root }), Fx.FileAccess);
        Service = new ConsentService(Fx.Store, Fx.Reader, snapshots ?? Fx.Snapshots, Fx.Catalogue, Fx.Clock, Folders, Key);
    }

    public ConsentFixture Fx { get; }

    public FakeOwnFolders Folders { get; }

    public FolderConfirmationKey Key { get; }

    public ConsentService Service { get; }

    /// <summary>A reading with a raised flag: confirmable when every raised folder has a final path.</summary>
    public static SourceFolderReading Raised(params RaisedSourceFolder[] raised) => new(
        new FolderFlags(false, false, false, false) { NeedsOwnSessionsConfirmation = true },
        raised,
        raised.All(r => r.FinalPath is not null));

    public static RaisedSourceFolder ClaudeOtherOwner(string? path = ClaudeFinal) => new(OwnFolderSource.Claude, OwnFolderResult.OtherOwner, path);

    public static RaisedSourceFolder CopilotOtherOwner(string? path = CopilotFinal) => new(OwnFolderSource.Copilot, OwnFolderResult.OtherOwner, path);

    public static ConsentShown Shown(
        ConsentTextVariant variant = ConsentTextVariant.DefaultFolder, int version = 1, params ConfirmedKind[] kinds) =>
        new(version, 1, variant, ConsentTextForm.Normal, ConsentSurface.Prompt, kinds.Length == 0 ? null : new OwnSessionsConfirmation(kinds));

    public static ConfirmedKind ClaudeKind(OwnFolderResult kind = OwnFolderResult.OtherOwner) => new(OwnSessionsSource.Claude, kind);

    public static ConfirmedKind CopilotKind(OwnFolderResult kind = OwnFolderResult.OtherOwner) => new(OwnSessionsSource.Copilot, kind);
}

/// <summary>A pass harness whose gate is the own-sessions decorator and whose store runs over it, with the consent service on the same store.</summary>
internal sealed class OwnSessionsPass
{
    public OwnSessionsPass()
    {
        H = new PassHarness(
            gate: fx => Gate = new OwnSessionsConsentGate(
                fx.Gate, fx.Store, Folders, new FolderConfirmationKey(fx.Fs, Options.Create(new SessionInsightsOptions { DataRoot = fx.Root }), fx.FileAccess), GateLog),
            store: (fx, gate) => Decorated = new SessionInsights.Infrastructure.Snapshots.SnapshotStore(
                fx.Fs,
                Options.Create(new SessionInsightsOptions { DataRoot = fx.Root }),
                gate,
                fx.Rows.Access,
                new ContributionIdBuilder(),
                new ListLogger<SessionInsights.Infrastructure.Snapshots.SnapshotStore>()));
        O = new OwnSessionsFixture(H.Fx, Folders, Decorated);
    }

    public FakeOwnFolders Folders { get; } = new();

    public ListLogger<OwnSessionsConsentGate> GateLog { get; } = new();

    public OwnSessionsConsentGate Gate { get; private set; } = null!;

    public SessionInsights.Infrastructure.Snapshots.SnapshotStore Decorated { get; private set; } = null!;

    public PassHarness H { get; }

    public OwnSessionsFixture O { get; }
}
