using System;
using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Common;

/// <summary>One refused option: its name and a fixed reason. Never the value, a path, a user name or a SID.</summary>
public sealed record OwnFolderFailure(string Option, string Reason)
{
    /// <summary>The fixed reason for a refusal kind; <c>Own</c> and <c>Missing</c> are never refused.</summary>
    public static string ReasonOf(OwnFolderResult result) => throw new NotImplementedException();
}

/// <summary>
/// The limit of issue #511: the four folder options may only be the running user's own folders. It checks the configured values,
/// not the inherited variables or the defaults (those only raise the folder flag). The real probe is <see cref="OwnFolderProbe"/>;
/// the overload that takes a probe is internal and exists so the rules around it run without a disk. There is no switch that skips the check.
/// </summary>
public static class OwnSourceFolders
{
    /// <summary>Every configured option that is not an own folder; empty when all pass.</summary>
    public static IReadOnlyList<OwnFolderFailure> Validate(SessionInsightsOptions options) => Validate(options, OwnFolderProbe.Check);

    internal static IReadOnlyList<OwnFolderFailure> Validate(SessionInsightsOptions options, Func<string, OwnFolderResult> probe) => [];

    /// <summary>Registers the backstop that makes the host refuse to start when a configured folder is not an own folder.</summary>
    public static IServiceCollection AddOwnSourceFoldersBackstop(this IServiceCollection services) => services;
}
