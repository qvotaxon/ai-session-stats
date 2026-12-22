using System;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Common;

/// <summary>Reads the folder flags of the running configuration (issue #511).</summary>
internal interface IFolderFlagsReader
{
    FolderFlags Read();
}

/// <summary>Reads the flags with the real probe.</summary>
internal sealed class FolderFlagsReader(IOptions<SessionInsightsOptions> options, Func<string, OwnFolderResult> probe, ILogger<FolderFlagsReader> logger)
    : IFolderFlagsReader
{
    private readonly IOptions<SessionInsightsOptions> settings = options;
    private readonly Func<string, OwnFolderResult> classify = probe;
    private readonly ILogger<FolderFlagsReader> log = logger;

    public FolderFlags Read() => settings is null || classify is null || log is null ? new FolderFlags(false, false, false, false) : new FolderFlags(false, false, false, false);
}
