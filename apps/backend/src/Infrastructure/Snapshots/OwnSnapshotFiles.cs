using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SessionInsights.Infrastructure.Snapshots;

/// <summary>
/// The rule of issue #695 that says whether a file under <c>snapshots/</c> is the app's own: its whole name is on the list, unless its
/// content proves that it is somebody else's. A store file with a new name must be added here, also as older versions wrote it.
/// </summary>
internal static partial class OwnSnapshotFiles
{
    /// <summary>Written by the first version of the store (#575) and replaced by the journal (#583); only development installs can hold it.</summary>
    public const string ReplacePendingFileName = "replace-pending.json";

    private const string TempSuffix = ".tmp";

    private static readonly Kind MonthFile = new(lines: true, "contributionId");

    // The parser stops at 64 levels by default, and a deeper file of somebody else's would then read as damaged and count as ours.
    private static readonly JsonDocumentOptions AnyDepth = new() { MaxDepth = int.MaxValue };

    // schemaVersion is on no list: it is a common field name and every version of these files also wrote one of the fields below.
    private static readonly Dictionary<string, Kind> RootFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        [SnapshotFiles.SaltFileName] = new(lines: false, "saltId", "salt"),
        [SnapshotFiles.ClearedFileName] = new(lines: false, "clearedAt"),
        [SnapshotFiles.IndexFileName] = new(lines: false, "entries", "sessions"),
        [SnapshotFiles.JournalFileName] = new(lines: false, "rows", "deleted", "sessions", "names", "removedSessions", "purgedSlices"),
        [ReplacePendingFileName] = new(lines: false, "phase", "staleIds"),
    };

    /// <summary>The folder the file sits in: <c>snapshots/</c> itself or <c>snapshots/names/</c>.</summary>
    public enum Place
    {
        Root,
        Names,
    }

    /// <summary>
    /// The kind of a listed name, ignoring case and also as its temp file; null when the whole name is not on the list, so the file is
    /// somebody else's whatever it holds.
    /// </summary>
    public static Kind? Find(Place place, string fileName)
    {
        var name = fileName.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase) ? fileName[..^TempSuffix.Length] : fileName;
        if (MonthFileName().IsMatch(name))
        {
            return MonthFile;
        }

        return place == Place.Root ? RootFiles.GetValueOrDefault(name) : null;
    }

    /// <summary>True for the whole name of a month file or name file, ignoring case; never for its temp file.</summary>
    public static bool IsMonthFile(string fileName) => MonthFileName().IsMatch(fileName);

    /// <summary>
    /// The name that a file of somebody else's gets when the app needs its name: <c>.not-from-session-insights</c> before the last
    /// extension, with <c>-2</c>, <c>-3</c> and so on from the second attempt. It is never on the list, so no later read or delete takes
    /// the file.
    /// </summary>
    public static string AsideName(string fileName, int attempt)
    {
        var dot = fileName.LastIndexOf('.');
        var end = dot < 0 ? fileName.Length : dot;
        var counter = attempt == 1 ? string.Empty : "-" + attempt.ToString(CultureInfo.InvariantCulture);
        return fileName[..end] + ".not-from-session-insights" + counter + fileName[end..];
    }

    [GeneratedRegex(@"\A[0-9]{4}-(0[1-9]|1[0-2])\.jsonl\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MonthFileName();

    /// <summary>A kind of store file: one JSON document, or one JSON object per line, with the fields that only the app's files have.</summary>
    public sealed class Kind(bool lines, params string[] ownFields)
    {
        /// <summary>
        /// True only when the content can be read to the end, is complete and valid JSON, is not empty and has none of the fields of this
        /// kind. Everything else is the app's own, so that damaged data of ours is never left behind: cut off, zeroed, zero bytes,
        /// <c>{}</c>, <c>[]</c> and content that cannot be read. A lines file is read only up to the first line that decides it is ours.
        /// The stream stays open; a byte order mark decides the encoding.
        /// </summary>
        public bool IsProvablyForeign(Stream content)
        {
            try
            {
                using var reader = new StreamReader(content, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
                return lines ? AreForeignLines(reader) : IsForeignDocument(reader.ReadToEnd());
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // InvalidOperationException: a property name that is no text (an unpaired surrogate).
                return false;
            }
        }

        private bool IsForeignDocument(string text)
        {
            using var document = JsonDocument.Parse(text, AnyDepth);
            var root = document.RootElement;
            return root.ValueKind switch
            {
                JsonValueKind.Object => root.EnumerateObject().Any() && !HasOwnField(root),
                JsonValueKind.Array => root.GetArrayLength() > 0,
                _ => false,
            };
        }

        private bool AreForeignLines(StreamReader reader)
        {
            var anyProperty = false;
            while (reader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                using var document = JsonDocument.Parse(line, AnyDepth);
                var row = document.RootElement;
                if (row.ValueKind != JsonValueKind.Object || HasOwnField(row))
                {
                    return false;
                }

                anyProperty |= row.EnumerateObject().Any();
            }

            return anyProperty;
        }

        private bool HasOwnField(JsonElement element) =>
            element.EnumerateObject().Any(property => ownFields.Contains(property.Name, StringComparer.OrdinalIgnoreCase));
    }
}
