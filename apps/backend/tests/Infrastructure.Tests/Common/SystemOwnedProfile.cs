using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>
/// A made-up profile folder that SYSTEM owns (issue #751), answered by the real rules: a path below <c>.claude</c> or <c>.copilot</c>
/// exists, owned by the user, only while that CLI folder is installed; otherwise it is missing directly below the profile.
/// </summary>
internal sealed class SystemOwnedProfile(params string[] installed)
{
    private const string Volume = @"\\?\Volume{00000000-0000-0000-0000-000000000001}";
    private const string Profile = Volume + @"\Users\example-user";
    private const string User = "S-1-5-21-1-2-3-1001";
    private const string System = "S-1-5-18";

    private static readonly string[] CliFolders = [".claude", ".copilot"];

    public HashSet<string> Installed { get; } = [.. installed];

    public OwnFolderInspection Inspect(string path)
    {
        var segments = path.Split('\\', '/');
        var cli = CliFolders.Single(folder => segments.Contains(folder, StringComparer.OrdinalIgnoreCase));
        var observation = Installed.Contains(cli)
            ? new OwnFolderObservation(OwnFolderEntry.Opened, Profile + @"\" + cli, true, User)
            : new OwnFolderObservation(
                OwnFolderEntry.NoEntry, FirstExistingAncestor: new OwnFolderObservation(OwnFolderEntry.Opened, Profile, true, System));
        return OwnFolderInspection.From(observation, Profile, OwnFolderRules.Classify(observation, Profile, User, false));
    }

    public OwnFolderResult Check(string path) => Inspect(path).Kind;
}
