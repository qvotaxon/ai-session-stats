using System;
using System.IO.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Logs;
using SessionInsights.Application.Notifications;
using SessionInsights.Infrastructure.Claude;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Application.Sessions;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using SessionInsights.Infrastructure.Logs;
using SessionInsights.Infrastructure.Notifications;
using SessionInsights.Infrastructure.Reports;
using SessionInsights.Infrastructure.Security;
using SessionInsights.Infrastructure.Sessions;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Snapshots;
using SessionInsights.Application.Insights;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Terminals;
using SessionInsights.Infrastructure.Updates;
using SessionInsights.Application.AiCalls;
using SessionInsights.Infrastructure.AiCalls;

namespace SessionInsights.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IFileSystem, FileSystem>();
        services.AddSingleton<ApplicationReadiness>();
        services.AddSingleton(sp => FolderFlagsReader.FromInspection(
            sp.GetRequiredService<IOptions<SessionInsightsOptions>>(),
            OwnFolderProbe.Inspect,
            NetworkFolderProbe.IsNetwork,
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<FolderFlagsReader>>()));
        services.AddSingleton<IFolderFlagsReader>(sp => sp.GetRequiredService<FolderFlagsReader>());
        services.AddSingleton<IOwnSessionsFolders>(sp => sp.GetRequiredService<FolderFlagsReader>());
        services.AddSingleton<IApplicationLog, ApplicationLogReader>();

        services.AddSingleton(ConsentCatalogue.Default);
        services.AddSingleton<IConsentFileAccess, UserOnlyFileAccess>();
        services.AddSingleton<ConsentStore>();
        services.AddSingleton<ConsentStateReader>();
        services.AddSingleton<FolderConfirmationKey>();
        services.AddSingleton<IOwnSessionsStatus, OwnSessionsStatusReader>();
        services.AddSingleton<ConsentGate>();
        services.AddSingleton<IConsentGate>(sp => new OwnSessionsConsentGate(
            sp.GetRequiredService<ConsentGate>(),
            sp.GetRequiredService<ConsentStore>(),
            sp.GetRequiredService<IOwnSessionsFolders>(),
            sp.GetRequiredService<FolderConfirmationKey>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<OwnSessionsConsentGate>>()));
        services.AddSingleton<InsightsConsent>();
        services.AddSingleton<IInsightsConsent>(sp => sp.GetRequiredService<InsightsConsent>());
        services.AddSingleton<ConsentService>();
        services.AddSingleton<IConsentService>(sp => sp.GetRequiredService<ConsentService>());
        services.AddSingleton<ConsentStartupState>();
        services.AddHostedService<ConsentStartup>();
        services.AddSingleton<ISnapshotFolderAccess, UserOnlyFolderAccess>();
        services.AddSingleton<IInsightsFolderConfirmation, NoInsightsFolderConfirmation>();
        services.AddSingleton<IInsightsSalt, InsightsSalt>();
        services.AddSingleton<InsightsLocks>();
        services.AddSingleton<PromptRecordStore>();
        services.AddSingleton<IPromptRecordStore>(sp => sp.GetRequiredService<PromptRecordStore>());
        services.AddHostedService<InsightsStartup>();
        services.AddSingleton<InsightsNotices>();
        services.AddSingleton<InsightsDatabase>();
        services.AddSingleton<EffortRatingStore>();
        services.AddSingleton<IEffortRatingStore>(sp => sp.GetRequiredService<EffortRatingStore>());
        // Before the repair of the database, so that a copy noticed at this start survives its purge.
        services.AddHostedService<EffortRatingStartup>();
        services.AddHostedService<InsightsDatabaseStartup>();
        services.AddSingleton<IContributionIdBuilder, ContributionIdBuilder>();
        services.AddSingleton<ISnapshotStore, SnapshotStore>();
        services.AddSingleton<IUsageHistoryClear, UsageHistoryClear>();
        services.AddSingleton<IUsageHistoryProjectKey, UsageHistoryProjectKey>();
        services.AddSingleton<IUsageHistoryExport, UsageHistoryExport>();
        services.AddSingleton(sp => SessionLinkGuard.OnDisk(sp.GetRequiredService<IFileSystem>()));
        services.AddSingleton<ISessionSourceReader, CopilotSessionReader>();
        services.AddSingleton<ISessionSourceReader, ClaudeSessionReader>();
        services.AddSingleton<IRepositoryResolver, RepositoryResolver>();
        services.AddSingleton<SkillAnalysisActivity>();
        services.AddSingleton<ISkillAnalysisActivity>(sp => sp.GetRequiredService<SkillAnalysisActivity>());
        services.AddSingleton<IEvolveSessionCleanup, CopilotEvolveSessionCleanup>();
        services.AddSingleton<ISkillAnalyzer, SkillAnalyzer>();
        services.AddSingleton<IExcludedSessions, ExcludedSessionsStore>();
        services.AddSingleton<SessionIndex>();
        services.AddSingleton<ISessionIndex>(sp => sp.GetRequiredService<SessionIndex>());
        services.AddSingleton<IExcludedSessionList>(sp => sp.GetRequiredService<SessionIndex>());
        services.AddSingleton<IHarnessInventory, HarnessInventory>();
        services.AddSingleton<HarnessUpdates>();
        services.AddSingleton<IHarnessUpdates>(sp => sp.GetRequiredService<HarnessUpdates>());
        services.AddHostedService(sp => sp.GetRequiredService<HarnessUpdates>());
        services.AddHttpClient(AppUpdates.ClientName, client =>
        {
            client.BaseAddress = new Uri("https://api.github.com/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd("SessionInsightsServer");
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddSingleton<IUpdateStartGate, UpdateStartGate>();
        services.AddSingleton<IAppUpdateStarter, AppUpdateStarter>();
        services.AddSingleton<AppUpdates>();
        services.AddSingleton<IAppUpdates>(sp => sp.GetRequiredService<AppUpdates>());
        services.AddHostedService(sp => sp.GetRequiredService<AppUpdates>());
        services.AddSingleton<IClaudeAllowanceReader, ClaudeAllowanceReader>();
        services.AddSingleton<IInstallLayout>(sp =>
            new InstallLayout(sp.GetRequiredService<IFileSystem>(), sp.GetRequiredService<IOptions<SessionInsightsOptions>>(), AppContext.BaseDirectory));
        services.AddSingleton<IClaudeStatusLineChecker, ClaudeStatusLineChecker>();
        services.AddHostedService<StatusLineStartupCheck>();
        services.AddSingleton<IClaudeProtection, ClaudeProtection>();
        services.AddHostedService<SessionIndexWarmer>();
        services.AddSingleton<HeldSessionTracker>();
        services.AddSingleton<IHeldSessionCount>(sp => sp.GetRequiredService<HeldSessionTracker>());
        services.AddSingleton<IUsageHistoryFiles, UsageHistoryFiles>();

        // The per-prompt records of #254.
        services.AddSingleton<PromptRecordPass>();
        services.AddHostedService<PromptRecordWriter>();
        services.AddSingleton<SessionInsights.Application.Sessions.IStoredSessionPrompts, StoredSessionPrompts>();
        services.AddSingleton<UsageHistoryPass>();
        services.AddHostedService<UsageHistoryWriter>();

        services.AddSingleton<ReportActivityTracker>();
        services.AddSingleton<IReportActivity>(sp => sp.GetRequiredService<ReportActivityTracker>());
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<IExecutableLocator, ExecutableLocator>();
        services.AddSingleton<ICopilotReportDigestBuilder, CopilotReportDigestBuilder>();
        services.AddSingleton<ReportCoordinator>();
        services.AddSingleton<IReportCoordinator>(sp => sp.GetRequiredService<ReportCoordinator>());
        services.AddHostedService<ReportWorker>();

        services.AddSingleton<IApiTokenProvider, ApiTokenProvider>();
        services.AddSingleton<ITerminalSettings, TerminalSettingsStore>();
        services.AddSingleton<ITerminalLauncher, TerminalLauncher>();
        services.AddSingleton<IClaudeDesktopLauncher, ClaudeDesktopLauncher>();
        services.AddSingleton<INotificationIncidentSource, NullNotificationIncidentSource>();
        services.AddSingleton<NotificationSettingsStore>();
        services.AddSingleton<INotificationSettings>(sp => sp.GetRequiredService<NotificationSettingsStore>());
        services.AddSingleton<INotificationSettingsWriter>(sp => sp.GetRequiredService<NotificationSettingsStore>());
        services.AddSingleton<IWindowsNotificationStateReader, WindowsNotificationStateFileReader>();

        // The one way to an AI model (ADR-0033).
        services.AddSingleton<IAiCallPolicy, AiCallPolicy>();
        services.AddSingleton<IAiCallGate, AiCallGate>();
        return services;
    }
}
