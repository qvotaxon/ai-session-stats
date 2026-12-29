using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Notifications;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Common;

/// <summary>
/// The decision of <see cref="OwnDataRemoval"/>: which files are ours, and which names stay that should be told. It deletes nothing.
/// No folder goes whole: every file is matched by its full name, ignoring case.
/// </summary>
internal sealed class OwnDataPlan(IFileSystem fs, IEntryLinks links, string root, OwnDataContent content)
{
    private const string Reports = "reports";
    private const string Logs = "logs";
    private const string Token = "token";
    private const string TokenMarker = "token.v2";

    /// <summary>The files to delete.</summary>
    public List<string> Files { get; } = [];

    /// <summary>Folders of ours that were already empty and go too.</summary>
    public List<string> EmptyFolders { get; } = [];

    /// <summary>What stays and is named, relative to the root.</summary>
    public HashSet<string> Left { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Names what stays. An entry that is gone by now did not stay.</summary>
    public void Leave(string path)
    {
        if (!IsGone(path))
        {
            Left.Add(fs.Path.GetRelativePath(root, path));
        }
    }

    private bool IsGone(string path)
    {
        try
        {
            fs.File.GetAttributes(path);
            return false;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Decide(IReadOnlyList<string> entries)
    {
        var snapshots = entries.FirstOrDefault(e => Is(NameOf(e), SnapshotFiles.FolderName));
        var snapshotsAreForeign = false;
        if (snapshots is not null)
        {
            snapshotsAreForeign = !DecideSnapshots(snapshots);
        }

        var promptsAreForeign = false;
        foreach (var entry in entries)
        {
            var name = NameOf(entry);
            if (Is(name, OwnInsightsFiles.PromptsFolderName))
            {
                promptsAreForeign = !DecidePrompts(entry);
            }
            else if (Is(name, OwnInsightsFiles.SaltFolderName))
            {
                DecideSaltFolder(entry);
            }
        }

        foreach (var entry in entries)
        {
            var name = NameOf(entry);
            if (Is(name, Reports))
            {
                DecideReports(entry);
            }
            else if (Is(name, Logs))
            {
                DecideFolder(entry, DecideLog);
            }
            else if (Is(name, OwnInsightsFiles.PromptsLockFileName))
            {
                Candidate(entry, p => !promptsAreForeign && content.IsEmpty(p));
            }
            else if (Is(name, OwnInsightsFiles.PromptsDeleteMarkerFileName))
            {
                Candidate(entry, content.IsCleared);
            }
            else if (Is(name, OwnInsightsFiles.PromptsDeleteMarkerFileName + OwnInsightsFiles.TempSuffix))
            {
                var beside = Beside(entry, OwnInsightsFiles.PromptsDeleteMarkerFileName);
                // A half-written temp goes beside our marker, but never one that is provably somebody else's.
                Candidate(entry, p => content.IsEmpty(p)
                    || content.IsCleared(p)
                    || (IsOurs(beside, content.IsCleared) && content.IsNotProvablyForeign(p, OwnInsightsFiles.Watermark)));
            }
            else if (Is(name, OwnInsightsFiles.PromptsWithdrawDoneFileName))
            {
                Candidate(entry, content.IsWithdrawDone);
            }
            else if (Is(name, OwnInsightsFiles.PromptsWithdrawDoneFileName + OwnInsightsFiles.TempSuffix))
            {
                var beside = Beside(entry, OwnInsightsFiles.PromptsWithdrawDoneFileName);
                // A half-written temp goes beside our record, but never one that is provably somebody else's.
                Candidate(entry, p => content.IsEmpty(p)
                    || content.IsWithdrawDone(p)
                    || (IsOurs(beside, content.IsWithdrawDone) && content.IsNotProvablyForeign(p, OwnInsightsFiles.WithdrawDone)));
            }
            else if (Is(name, OwnInsightsFiles.OutcomesLockFileName))
            {
                // The app writes no `outcomes` folder yet, so one that is there is not ours to judge (#631 widens this).
                var outcomes = entries.Any(e => Is(NameOf(e), OwnInsightsFiles.OutcomesFolderName));
                Candidate(entry, p => !outcomes && content.IsEmpty(p));
            }
            else if (!Is(name, SnapshotFiles.FolderName)
                && !Is(name, OwnInsightsFiles.PromptsFolderName)
                && !Is(name, OwnInsightsFiles.SaltFolderName))
            {
                DecideRootFile(entry, name, snapshotsAreForeign);
            }
        }
    }

    /// <summary>
    /// <c>prompts</c> is an ordinary word: the folder is ours only through content of ours, the watermark or a row, never by a name.
    /// </summary>
    /// <returns>False when a <c>prompts</c> entry is there that is not ours.</returns>
    private bool DecidePrompts(string folder)
    {
        if (List(folder) is not { } entries || entries.Count == 0)
        {
            return false;
        }

        if (!entries.Any(IsPromptsProof))
        {
            Leave(folder);
            return false;
        }

        foreach (var entry in entries)
        {
            var name = NameOf(entry);
            if (OwnInsightsFiles.IsMonthFile(name))
            {
                Candidate(entry, content.HasPromptLine);
            }
            else if (OwnInsightsFiles.IsMonthTempFile(name))
            {
                Candidate(entry, p => content.IsNotProvablyForeign(p, OwnInsightsFiles.PromptMonth));
            }
            else if (Is(name, OwnInsightsFiles.ClearedFileName) || Is(name, OwnInsightsFiles.ClearedFileName + OwnInsightsFiles.TempSuffix))
            {
                Candidate(entry, p => content.IsNotProvablyForeign(p, OwnInsightsFiles.Watermark));
            }
            else
            {
                Leave(entry);
            }
        }

        return true;
    }

    private bool IsPromptsProof(string entry)
    {
        var name = NameOf(entry);
        return (Is(name, OwnInsightsFiles.ClearedFileName) && IsOurs(entry, content.IsCleared))
            || ((OwnInsightsFiles.IsMonthFile(name) || OwnInsightsFiles.IsMonthTempFile(name)) && IsOurs(entry, content.HasPromptLine));
    }

    /// <summary>
    /// <c>insights</c> is an ordinary word too: the folder is ours only through a salt, a database with our mark or a notice of ours.
    /// Each file in it then answers for itself.
    /// </summary>
    private void DecideSaltFolder(string folder)
    {
        if (List(folder) is not { } entries || entries.Count == 0)
        {
            return;
        }

        if (!entries.Any(IsInsightsProof))
        {
            Leave(folder);
            return;
        }

        foreach (var entry in entries)
        {
            DecideInsightsFile(entry, NameOf(entry));
        }
    }

    private bool IsInsightsProof(string entry)
    {
        var name = NameOf(entry);
        return (IsSaltName(name) && IsOurs(entry, content.IsSalt))
            || (Is(name, OwnInsightsFiles.DatabaseFileName) && IsOurs(entry, content.IsMarkedDatabase))
            || (Is(name, OwnInsightsFiles.NoticesFileName) && IsOurs(entry, content.HasNotice));
    }

    private static bool IsSaltName(string name) =>
        Is(name, OwnInsightsFiles.SaltFileName) || OwnInsightsFiles.SaltTemp().IsMatch(name);

    private void DecideInsightsFile(string path, string name)
    {
        if (IsSaltName(name))
        {
            Candidate(path, p => content.IsNotProvablyForeign(p, OwnInsightsFiles.Salt));
        }
        else if (Is(name, OwnInsightsFiles.NoticesFileName) || Is(name, OwnInsightsFiles.NoticesFileName + OwnInsightsFiles.TempSuffix))
        {
            Candidate(path, p => content.IsNotProvablyForeign(p, OwnInsightsFiles.Notices));
        }
        else if (Is(name, OwnInsightsFiles.DatabaseFileName))
        {
            Candidate(path, p => content.IsEmpty(p) || content.IsMarkedDatabase(p));
        }
        else if (WithoutSideSuffix(name) is { } main)
        {
            // A side file has no content to tell it by: it goes only when the file it belongs to is there and is ours.
            var beside = Beside(path, main);
            if (Is(main, OwnInsightsFiles.DatabaseFileName))
            {
                Candidate(path, _ => IsOurs(beside, content.IsMarkedDatabase));
            }
            else if (OwnInsightsFiles.CorruptCopy().IsMatch(main))
            {
                Candidate(path, _ => IsOurs(beside, content.IsRemovableCopy));
            }
            else
            {
                Leave(path);
            }
        }
        else if (OwnInsightsFiles.CorruptCopy().IsMatch(name))
        {
            Candidate(path, content.IsRemovableCopy);
        }
        else
        {
            Leave(path);
        }
    }

    /// <summary>The name of the file a SQLite side file belongs to, or nothing when the name is not of a side file.</summary>
    private static string? WithoutSideSuffix(string name)
    {
        string[] suffixes = [OwnInsightsFiles.WalSuffix, OwnInsightsFiles.ShmSuffix, OwnInsightsFiles.JournalSuffix];
        var suffix = suffixes.FirstOrDefault(s => name.EndsWith(s, StringComparison.OrdinalIgnoreCase));
        return suffix is null ? null : name[..^suffix.Length];
    }

    private void DecideRootFile(string path, string name, bool snapshotsAreForeign)
    {
        if (Is(name, ConsentStore.FileName))
        {
            Candidate(path, content.IsConsentRecord);
        }
        else if (Is(name, ConsentStore.FileName + ".tmp"))
        {
            var beside = Beside(path, ConsentStore.FileName);
            Candidate(path, p => content.IsEmpty(p)
                || content.IsConsentRecord(p)
                || IsOurs(beside, content.IsConsentRecord));
        }
        else if (IsUncheckedRootName(name))
        {
            Candidate(path, null);
        }
        else if (Is(name, SnapshotFiles.LockFileName))
        {
            Candidate(path, p => !snapshotsAreForeign && content.IsEmpty(p));
        }
        else if (Is(name, TokenMarker))
        {
            Candidate(path, content.IsEmpty);
        }
        else if (Is(name, Token))
        {
            Candidate(path, p => content.IsToken(p) && HasTokenMarker(p));
        }
        else if (Is(name, "notifications.json"))
        {
            Candidate(path, p => content.IsNotificationSwitch(p) && HasTokenMarker(p));
        }
        else if (Is(name, "settings.json"))
        {
            Candidate(path, content.IsTerminalSettings);
        }
        else if (Is(name, "excluded-sessions.json"))
        {
            Candidate(path, content.IsExcludedSessions);
        }
        else if (Is(name, "excluded-sessions.json.tmp"))
        {
            var beside = Beside(path, "excluded-sessions.json");
            Candidate(path, p => content.IsEmpty(p)
                || content.IsExcludedSessions(p)
                || IsOurs(beside, content.IsExcludedSessions));
        }
        else if (Is(name, "claude-allowance.json"))
        {
            Candidate(path, content.IsClaudeAllowance);
        }
        else if (Is(name, WindowsNotificationStateFileReader.FileName))
        {
            Candidate(path, content.IsNotificationState);
        }
    }

    /// <summary>Names nobody else uses, so their content is not checked.</summary>
    private static bool IsUncheckedRootName(string name) =>
        OwnDataNames.ConsentAside().IsMatch(name)
        || Is(name, FolderConfirmationKey.FileName)
        || Is(name, FolderConfirmationKey.FileName + ".tmp")
        || Is(name, SnapshotFiles.ClearMarkerFileName)
        || Is(name, SnapshotFiles.ClearMarkerFileName + ".tmp")
        || OwnDataNames.ClaudeAllowanceTemp().IsMatch(name)
        || OwnDataNames.NotificationStateTemp().IsMatch(name);

    /// <returns>False when a <c>snapshots</c> entry is there that is not ours.</returns>
    private bool DecideSnapshots(string folder)
    {
        if (List(folder) is not { } entries)
        {
            return false;
        }

        if (entries.Count == 0)
        {
            return false;
        }

        if (!IsOurStore(entries))
        {
            Leave(folder);
            return false;
        }

        foreach (var entry in entries)
        {
            var name = NameOf(entry);
            if (Is(name, SnapshotFiles.NamesFolderName))
            {
                DecideNames(entry);
            }
            else
            {
                DecideStoreFile(entry, OwnSnapshotFiles.Place.Root, content.HasContributionLine);
            }
        }

        return true;
    }

    /// <summary>
    /// The list of names and the rule for somebody else's content are those of a Clear and a withdrawal (<see cref="OwnSnapshotFiles"/>).
    /// A month file is held to more here (issue #597): it goes only with a line the store can read.
    /// </summary>
    private void DecideStoreFile(string path, OwnSnapshotFiles.Place place, Func<string, bool> hasLine)
    {
        var name = NameOf(path);
        if (OwnSnapshotFiles.Find(place, name) is not { } kind)
        {
            Leave(path);
        }
        else if (OwnSnapshotFiles.IsMonthFile(name))
        {
            Candidate(path, hasLine);
        }
        else
        {
            Candidate(path, p => content.IsNotProvablyForeign(p, kind));
        }
    }

    /// <summary>By the salt, the watermark or a line of ours; never by the index, which any JSON object passes, and never by a name alone.</summary>
    private bool IsOurStore(IReadOnlyList<string> entries)
    {
        foreach (var entry in entries)
        {
            var name = NameOf(entry);
            if ((Is(name, SnapshotFiles.SaltFileName) && IsOurs(entry, content.IsSalt))
                || (Is(name, SnapshotFiles.ClearedFileName) && IsOurs(entry, content.IsCleared))
                || (OwnSnapshotFiles.IsMonthFile(name) && IsOurs(entry, content.HasContributionLine))
                || (Is(name, SnapshotFiles.NamesFolderName) && HasNameFileOfOurs(entry)))
            {
                return true;
            }
        }

        return false;
    }

    private bool HasNameFileOfOurs(string folder) =>
        !links.IsLink(folder)
        && fs.Directory.Exists(folder)
        && TryList(folder) is { } files
        && files.Any(f => OwnSnapshotFiles.IsMonthFile(NameOf(f)) && IsOurs(f, content.HasNameLine));

    private void DecideNames(string folder)
    {
        if (List(folder) is not { } entries)
        {
            return;
        }

        if (entries.Count == 0)
        {
            EmptyFolders.Add(folder);
        }

        foreach (var entry in entries)
        {
            DecideStoreFile(entry, OwnSnapshotFiles.Place.Names, content.HasNameLine);
        }
    }

    private void DecideReports(string folder)
    {
        DecideFolder(folder, session =>
        {
            var sessionId = NameOf(session);
            if (SessionIdFormat.IsValid(sessionId))
            {
                DecideFolder(session, file => DecideReport(file, sessionId));
            }
        });
    }

    private void DecideReport(string path, string sessionId)
    {
        var match = OwnDataNames.Report().Match(NameOf(path));
        if (!match.Success)
        {
            return;
        }

        var version = int.Parse(match.Groups["version"].ValueSpan, CultureInfo.InvariantCulture);
        var json = Beside(path, $"v{match.Groups["version"].Value}.json");
        bool IsOurJson(string p) => content.IsReport(p, sessionId, version);

        // The app writes the JSON first, so a Markdown file is ours when the JSON beside it is.
        Candidate(path, Is(path, json) ? IsOurJson : _ => IsOurs(json, IsOurJson));
    }

    private void DecideLog(string path)
    {
        if (OwnDataNames.Log().IsMatch(NameOf(path)))
        {
            Candidate(path, null);
        }
    }

    private void DecideFolder(string folder, Action<string> decide)
    {
        if (List(folder) is not { } entries)
        {
            return;
        }

        foreach (var entry in entries)
        {
            decide(entry);
        }
    }

    /// <summary>
    /// The entries of a folder on a name of ours. Null, with the entry named, when it is a link, a file or cannot be listed. The link
    /// test comes first, so nothing is ever listed through a link.
    /// </summary>
    private IReadOnlyList<string>? List(string folder)
    {
        var entries = links.IsLink(folder) || !IsFolder(folder) ? null : TryList(folder);
        if (entries is null)
        {
            Leave(folder);
        }

        return entries;
    }

    private string[]? TryList(string folder)
    {
        try
        {
            return fs.Directory.GetFileSystemEntries(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private bool IsFolder(string path)
    {
        try
        {
            return fs.File.GetAttributes(path).HasFlag(FileAttributes.Directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>One entry on a name of ours: it goes when it is a file of ours, and is named when it is not.</summary>
    private void Candidate(string path, Func<string, bool>? check)
    {
        if (IsOurs(path, check))
        {
            Files.Add(path);
        }
        else
        {
            Leave(path);
        }
    }

    private bool IsOurs(string path, Func<string, bool>? check) =>
        !links.IsLink(path) && fs.File.Exists(path) && (check is null || check(path));

    private bool HasTokenMarker(string path) => IsOurs(Beside(path, TokenMarker), content.IsEmpty);

    private string Beside(string path, string name) => fs.Path.Combine(fs.Path.GetDirectoryName(path)!, name);

    private string NameOf(string path) => fs.Path.GetFileName(path);

    private static bool Is(string name, string other) => string.Equals(name, other, StringComparison.OrdinalIgnoreCase);
}
