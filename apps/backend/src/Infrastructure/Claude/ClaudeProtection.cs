using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Claude;

/// <summary>
/// The opt-in that adds Edit deny rules for the install's app and tools folders and for the user's own Claude Code settings file.
/// Only <c>permissions.deny</c> of that one file is touched, and only the exact rules below are ever added or removed. Nothing
/// from the file is stored or logged, and the settings file is never copied (it can hold secrets in <c>env</c>).
/// </summary>
public sealed partial class ClaudeProtection(IFileSystem fs, IOptions<SessionInsightsOptions> options, IInstallLayout layout) : IClaudeProtection
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly Regex DriveRooted = DriveRootedPattern();
    private readonly object gate = new();

    public ClaudeProtectionDto Get()
    {
        lock (gate)
        {
            if (!TryPlan(out var plan, out var reason))
            {
                return Unavailable(reason);
            }

            try
            {
                var root = Parse(Read(plan.SettingsPath));
                var deny = DenyStrings(root);
                var missing = plan.Rules.Where(rule => !deny.Contains(rule)).ToList();
                var state = missing.Count == plan.Rules.Count ? ClaudeProtectionState.Disabled
                    : missing.Count == 0 ? ClaudeProtectionState.Enabled
                    : ClaudeProtectionState.Partial;
                return new ClaudeProtectionDto(state, null, plan.Rules, missing);
            }
            catch (UnprocessableException ex)
            {
                return Unavailable(ex.Message);
            }
        }
    }

    public ClaudeProtectionDto Enable()
    {
        lock (gate)
        {
            var plan = RequirePlan();
            var original = Read(plan.SettingsPath);
            var root = Parse(original);
            var deny = EnsureDeny(root);
            var added = false;
            foreach (var rule in plan.Rules.Where(rule => !DenyStrings(root).Contains(rule)))
            {
                deny.Add(rule);
                added = true;
            }

            if (added)
            {
                Commit(plan.SettingsPath, original, root.ToJsonString(WriteOptions));
            }

            return Get();
        }
    }

    public ClaudeProtectionDto Disable()
    {
        lock (gate)
        {
            RemoveRules(RequirePlan(), refusePartial: true);
            return Get();
        }
    }

    /// <summary>
    /// For the uninstaller: removes whichever of the exact rules are present, also when only some are. Skips the checks that only
    /// matter for adding (a link in a path does not stop a rule from being removed). Nothing is written when there is nothing to remove.
    /// </summary>
    public void RemoveAllForUninstall()
    {
        lock (gate)
        {
            if (TryPlan(out var plan, out _, checkLinks: false))
            {
                RemoveRules(plan, refusePartial: false);
            }
        }
    }

    private void RemoveRules(Plan plan, bool refusePartial)
    {
        var original = Read(plan.SettingsPath);
        if (original is null)
        {
            return;
        }

        var root = Parse(original);
        if (FindDeny(root) is not { } deny)
        {
            return;
        }

        var present = plan.Rules.Count(DenyStrings(root).Contains);
        if (refusePartial && present > 0 && present < plan.Rules.Count)
        {
            // A rule that was already there before the opt-in is indistinguishable from one we added, so removing would
            // delete a rule the user wrote. Completing the set first makes the removal unambiguous.
            throw new UnprocessableException("Only some of the rules are in the settings file, and a rule you wrote yourself looks the same as one added here. Add the missing rules first, then remove them, or edit the file by hand.");
        }

        var removed = 0;
        for (var i = deny.Count - 1; i >= 0; i--)
        {
            if (deny[i] is JsonValue value && value.TryGetValue<string>(out var text) && plan.Rules.Contains(text, StringComparer.Ordinal))
            {
                deny.RemoveAt(i);
                removed++;
            }
        }

        if (removed == 0)
        {
            return;
        }

        // Prune what the opt-in created and nothing else: an emptied deny list, then an emptied permissions object.
        if (deny.Count == 0)
        {
            var permissions = (JsonObject)root["permissions"]!;
            permissions.Remove("deny");
            if (permissions.Count == 0)
            {
                root.Remove("permissions");
            }
        }

        Commit(plan.SettingsPath, original, root.ToJsonString(WriteOptions));
    }

    private sealed record Plan(string SettingsPath, IReadOnlyList<string> Rules);

    private static ClaudeProtectionDto Unavailable(string reason) => new(ClaudeProtectionState.Unavailable, reason, [], []);

    private Plan RequirePlan() =>
        TryPlan(out var plan, out var reason) ? plan : throw new UnprocessableException(reason);

    private bool TryPlan(out Plan plan, out string reason, bool checkLinks = true)
    {
        plan = new Plan(string.Empty, []);
        if (!layout.IsInstalled)
        {
            reason = "This is for installed copies only: the server is not running from the install folder.";
            return false;
        }

        var settingsPath = fs.Path.GetFullPath(fs.Path.Combine(options.Value.ResolveClaudeConfigDir(), "settings.json"));
        var app = ToRulePath(layout.AppPath);
        var tools = ToRulePath(layout.ToolsPath);
        var settings = ToRulePath(settingsPath);
        if (app is null || tools is null || settings is null)
        {
            reason = "A folder path is a network path, has no drive letter, or contains one of the characters [ ] * ? { } ! ( ), which a rule cannot express safely. Nothing is written.";
            return false;
        }

        // Claude Code applies a rule through a symbolic link or junction only on macOS and Linux (permissions documentation,
        // "Symlinks"). On Windows a rule written for a path that is, or sits under, a link would not protect the real folder.
        if (checkLinks && new[] { layout.AppPath, layout.ToolsPath, settingsPath }.Any(IsOrSitsUnderLink))
        {
            reason = "One of the folders, or the settings file, is or sits under a junction or symbolic link. Claude Code applies deny rules through links on macOS and Linux only, so the rules would not protect the real files. Nothing is written.";
            return false;
        }

        plan = new Plan(settingsPath, [$"Edit({app}/**)", $"Edit({tools}/**)", $"Edit({settings})"]);
        reason = string.Empty;
        return true;
    }

    private bool IsOrSitsUnderLink(string path)
    {
        for (var current = path; !string.IsNullOrEmpty(current); current = fs.Path.GetDirectoryName(current))
        {
            IFileSystemInfo info = fs.Directory.Exists(current) ? fs.DirectoryInfo.New(current) : fs.FileInfo.New(current);
            if (info.Exists && info.LinkTarget is not null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The form Claude Code documents for an absolute Windows path in a permission rule: <c>C:\Users\x</c> becomes <c>//c/Users/x</c>. Returns null for a path that cannot be written as a rule.</summary>
    internal static string? ToRulePath(string path)
    {
        if (!DriveRooted.IsMatch(path) || path.IndexOfAny(['[', ']', '*', '?', '{', '}', '!', '(', ')']) >= 0)
        {
            return null;
        }

        return "//" + char.ToLowerInvariant(path[0]) + path[2..].Replace('\\', '/').TrimEnd('/');
    }

    private string? Read(string path)
    {
        try
        {
            return fs.File.Exists(path) ? fs.File.ReadAllText(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new UnprocessableException("Claude Code's settings file could not be read. Nothing is written.");
        }
    }

    /// <summary>Strict parse: no comments, no trailing commas, no duplicate keys. An absent file is an empty object.</summary>
    private static JsonObject Parse(string? text)
    {
        const string Invalid = "Claude Code's settings file is not valid JSON (comments, trailing commas and duplicate keys are not accepted), or is not a JSON object. Fix it first; nothing is written.";
        if (text is null)
        {
            return new JsonObject();
        }

        try
        {
            if (JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) is not JsonObject root)
            {
                throw new UnprocessableException(Invalid);
            }

            return root;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            throw new UnprocessableException(Invalid);
        }
    }

    private static JsonObject? FindPermissions(JsonObject root) => root["permissions"] switch
    {
        null => null,
        JsonObject permissions => permissions,
        _ => throw new UnprocessableException("\"permissions\" in Claude Code's settings file is not an object. Fix it first; nothing is written."),
    };

    private static JsonArray? FindDeny(JsonObject root) => FindPermissions(root)?["deny"] switch
    {
        null => null,
        JsonArray deny => deny,
        _ => throw new UnprocessableException("\"permissions.deny\" in Claude Code's settings file is not a list. Fix it first; nothing is written."),
    };

    private static JsonArray EnsureDeny(JsonObject root)
    {
        if (FindDeny(root) is { } existing)
        {
            return existing;
        }

        var permissions = FindPermissions(root);
        if (permissions is null)
        {
            permissions = new JsonObject();
            root["permissions"] = permissions;
        }

        var deny = new JsonArray();
        permissions["deny"] = deny;
        return deny;
    }

    private static HashSet<string> DenyStrings(JsonObject root)
    {
        var strings = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in FindDeny(root) ?? [])
        {
            if (item is JsonValue value && value.TryGetValue<string>(out var text))
            {
                strings.Add(text);
            }
        }

        return strings;
    }

    /// <summary>
    /// Writes a temp file in the same folder, then swaps it in. Claude Code writes this file too, so the file is compared with what
    /// was read just before the swap and nothing is replaced if it changed. The rest of the window is as small as the file system allows.
    /// </summary>
    internal void Commit(string path, string? original, string newText)
    {
        var directory = fs.Path.GetDirectoryName(path)!;
        var temp = fs.Path.Combine(directory, $".settings-{Guid.NewGuid():N}.tmp");
        try
        {
            fs.Directory.CreateDirectory(directory);
            fs.File.WriteAllText(temp, newText, new UTF8Encoding(false));
            var current = fs.File.Exists(path) ? fs.File.ReadAllText(path) : null;
            if (!string.Equals(current, original, StringComparison.Ordinal))
            {
                throw Changed();
            }

            if (original is null)
            {
                fs.File.Move(temp, path);
            }
            else
            {
                fs.File.Replace(temp, path, null);
            }
        }
        catch (IOException) when (original is null && fs.File.Exists(path))
        {
            throw Changed();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new UnprocessableException("Claude Code's settings file could not be written. Nothing was changed.");
        }
        finally
        {
            try
            {
                if (fs.File.Exists(temp))
                {
                    fs.File.Delete(temp);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best effort: the temp file holds a copy of the settings, but in the same folder with the same access rights.
            }
        }
    }

    private static ConflictException Changed() =>
        new("Claude Code's settings file changed while it was being updated. Nothing was written; try again.", "settings-changed");

    [GeneratedRegex(@"^[A-Za-z]:[\\/]")]
    private static partial Regex DriveRootedPattern();
}
