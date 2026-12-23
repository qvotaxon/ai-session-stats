using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Common;

/// <summary>One refused option: its name and a fixed reason. Never the value, a path, a user name or a SID.</summary>
public sealed record OwnFolderFailure(string Option, string Reason)
{
    /// <summary>The fixed reason for a refusal kind; <c>Own</c> and <c>Missing</c> are never refused.</summary>
    public static string ReasonOf(OwnFolderResult result) => result switch
    {
        OwnFolderResult.NotFullyQualified => "not-fully-qualified",
        OwnFolderResult.NotLocal => "not-local",
        OwnFolderResult.OutsideProfile => "outside-profile",
        OwnFolderResult.OtherOwner => "other-owner",
        _ => "owner-unknown",
    };
}

/// <summary>
/// The limit of issue #511: the four folder options may only be the running user's own folders, and (issue #658) an inherited
/// CLAUDE_CONFIG_DIR or COPILOT_HOME that is used because its option is not configured must not raise the folder flag. The defaults are not
/// checked here (they only raise the flag). The real probe is <see cref="OwnFolderProbe"/>; the overloads that take a probe are internal and
/// exist so the rules around it run without a disk. There is no switch that skips the check.
/// </summary>
public static class OwnSourceFolders
{
    /// <summary>
    /// Every configured option that is not an own folder, then every inherited variable that raises the folder flag; empty when all pass.
    /// A failure names an option or a variable and a fixed reason, never a value.
    /// </summary>
    public static IReadOnlyList<OwnFolderFailure> Validate(SessionInsightsOptions options) =>
        Validate(options, OwnFolderProbe.Check, Environment.GetEnvironmentVariable);

    /// <summary>The configured options only: this overload takes no environment, so it never reads an inherited variable.</summary>
    internal static IReadOnlyList<OwnFolderFailure> Validate(SessionInsightsOptions options, Func<string, OwnFolderResult> probe) =>
        Validate(options, probe, _ => null);

    internal static IReadOnlyList<OwnFolderFailure> Validate(
        SessionInsightsOptions options, Func<string, OwnFolderResult> probe, Func<string, string?> environment)
    {
        var configured = new (string Option, string? Value)[]
        {
            (nameof(SessionInsightsOptions.ClaudeRoot), options.ClaudeRoot),
            (nameof(SessionInsightsOptions.CopilotRoot), options.CopilotRoot),
            (nameof(SessionInsightsOptions.ClaudeConfigDir), options.ClaudeConfigDir),
            (nameof(SessionInsightsOptions.CopilotHome), options.CopilotHome),
        };
        var failures = new List<OwnFolderFailure>();
        foreach (var (option, value) in configured)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            var result = probe(value);
            if (!OwnFolderRules.AcceptedWhenConfigured(result))
            {
                failures.Add(new OwnFolderFailure(option, OwnFolderFailure.ReasonOf(result)));
            }
        }

        foreach (var (variable, value) in options.InheritedSourceFolders(environment))
        {
            var result = probe(value);
            if (!OwnFolderRules.AcceptedWhenInherited(result))
            {
                failures.Add(new OwnFolderFailure(variable, OwnFolderFailure.ReasonOf(result)));
            }
        }

        return failures;
    }

    /// <summary>Registers the backstop that makes the host refuse to start when a configured folder, or an inherited folder variable that is used, is refused.</summary>
    public static IServiceCollection AddOwnSourceFoldersBackstop(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<SessionInsightsOptions>, OwnSourceFoldersValidator>());
        return services;
    }
}

/// <summary>The backstop: the failure text holds option or variable names and fixed reasons, never a value.</summary>
internal sealed class OwnSourceFoldersValidator : IValidateOptions<SessionInsightsOptions>
{
    public ValidateOptionsResult Validate(string? name, SessionInsightsOptions options)
    {
        var failures = OwnSourceFolders.Validate(options);
        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures.Select(f => $"{f.Option} is not used: {f.Reason}."));
    }
}
