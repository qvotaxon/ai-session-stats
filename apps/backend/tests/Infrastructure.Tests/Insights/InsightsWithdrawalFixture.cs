using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Tests.Consent;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>The running app of #627: the real consent service, gate, salt, store and start service over one hooked mock file system.</summary>
internal sealed class InsightsWithdrawalFixture
{
    private const string Kind = InsightsConsentKinds.PromptRecords;

    private static readonly ConsentShown Shown =
        new(1, 1, ConsentTextVariant.DefaultFolder, ConsentTextForm.Normal, ConsentSurface.Settings);

    public InsightsWithdrawalFixture()
    {
        C.Versions[Kind] = 1;
        var options = Options.Create(new SessionInsightsOptions { DataRoot = C.Root });
        Answers = new InsightsConsent(C.Store, C.Snapshots);
        Service = new ConsentService(C.Store, C.Reader, C.Snapshots, C.Catalogue, C.Clock, insights: Answers);
        Silent = new ConsentService(C.Store, C.Reader, C.Snapshots, C.Catalogue, C.Clock);

        var startup = new ConsentStartupState();
        startup.MarkFinished();
        Store = new PromptRecordStore(
            C.Fs,
            options,
            C.Gate,
            C.Rows.Access,
            new FakeOwnFolders(),
            new FakeConfirmation(),
            new InsightsSalt(C.Fs, options, C.Rows.Access, new ListLogger<InsightsSalt>()),
            Answers,
            C.Store,
            startup,
            C.Clock,
            new ListLogger<PromptRecordStore>(),
            new InsightsLocks(C.Fs, options, NullLogger<InsightsLocks>.Instance));
        Startup = new InsightsStartup(Store, Answers, Logger);
    }

    public ConsentFixture C { get; } = new();

    public InsightsConsent Answers { get; }

    /// <summary>The service of the app: it notifies.</summary>
    public ConsentService Service { get; }

    /// <summary>Records an answer without notifying, so that a test chooses the order of the notifications.</summary>
    public ConsentService Silent { get; }

    public PromptRecordStore Store { get; }

    public ListLogger<InsightsStartup> Logger { get; } = new();

    public InsightsStartup Startup { get; }

    public HookedFile File => C.Rows.Hooked!;

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public bool Has(string relative) => C.Fs.File.Exists(C.Fs.Path.Combine(C.Root, relative));

    public string Text(string relative) => C.Fs.File.ReadAllText(C.Fs.Path.Combine(C.Root, relative));

    public async Task GiveAsync(ConsentService service) =>
        (await service.GiveAsync(Kind, Shown, Ct)).ShouldBe(ConsentChangeResult.Done);

    public async Task WithdrawAsync(ConsentService service) =>
        (await service.WithdrawAsync(Kind, ConsentSurface.Settings, Ct)).ShouldBe(ConsentChangeResult.Done);

    /// <summary>A started app in which the kind was given and one row is stored.</summary>
    public async Task StartWithOneRowAsync()
    {
        await Startup.StartAsync(Ct);
        await GiveAsync(Service);
        await Startup.Pending;
        (await Store.UpsertAsync([PromptStoreFixture.Draft("old")], Ct)).ShouldBe(InsightsWriteResult.Written);
    }
}
