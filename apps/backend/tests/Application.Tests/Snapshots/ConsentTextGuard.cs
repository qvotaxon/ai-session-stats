using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Application.Tests.Snapshots;

/// <summary>
/// The guard over the consent text history (#615, rules G1 to G9). Pure: a history and two pin tables in, messages out. Every message
/// tells the author what to do. It cannot judge meaning: whether a change is editorial or material stays with the author, the reviewer
/// and the owner (#611 decision 2).
/// </summary>
internal static class ConsentTextGuard
{
    public static string FormName(ConsentTextForm form) => form == ConsentTextForm.StoredData ? "stored-data" : "normal";

    public static string TextKey(ConsentTextEntry entry, ConsentTextVariant variant, ConsentTextForm form) =>
        $"{entry.Kind}|{entry.Version}|{entry.Revision}|{variant}|{FormName(form)}";

    public static string RecordKey(ConsentTextEntry entry) => $"{entry.Kind}|{entry.Version}|{entry.Revision}";

    /// <summary>SHA-256 of a string: UTF-8 without a byte order mark, lowercase hex, no Unicode normalisation.</summary>
    public static string Sha256Hex(string value) =>
        Convert.ToHexString(SHA256.HashData(new UTF8Encoding(false).GetBytes(value))).ToLowerInvariant();

    public static string TextHash(ConsentTextEntry entry, ConsentTextVariant variant, ConsentTextForm form) =>
        Sha256Hex(entry.Text(variant, form).Full);

    public static string RecordHash(ConsentTextEntry entry) =>
        Sha256Hex($"{entry.Class}|{entry.Reason}|{entry.Confirmation ?? string.Empty}|{entry.Released ?? string.Empty}");

    public static string BlockHash(ConsentTextEntry entry) => Sha256Hex(entry.OwnSessions!.Full);

    private static readonly Regex ReasonCode = new(@"^(Initial|E[1-6]|M10|M[1-9])(?![0-9A-Za-z])", RegexOptions.CultureInvariant);
    private static readonly Regex ConfirmationFormat = new(@"\A#[0-9]+ [0-9]{4}-[0-9]{2}-[0-9]{2}\z", RegexOptions.CultureInvariant);
    private static readonly Regex ReleasedFormat = new(@"\A[0-9]+\.[0-9]+\.[0-9]+\z", RegexOptions.CultureInvariant);

    public static List<string> Violations(
        IReadOnlyList<ConsentTextEntry> history,
        IReadOnlyDictionary<string, string> textPins,
        IReadOnlyDictionary<string, string> recordPins,
        IReadOnlyDictionary<string, string>? blockPins = null)
    {
        var found = new List<string>();
        var textKeys = new HashSet<string>();
        var recordKeys = new HashSet<string>();

        foreach (var entry in history)
        {
            var name = $"{entry.Kind} v{entry.Version} r{entry.Revision}";
            CheckPins(entry, name, textPins, recordPins, textKeys, recordKeys, found);
            CheckRecord(entry, name, found);
        }

        foreach (var key in textPins.Keys.Where(key => !textKeys.Contains(key)).Concat(recordPins.Keys.Where(key => !recordKeys.Contains(key))))
        {
            found.Add($"G1: the pin {key} has no entry in the history. Remove the pin, or restore the entry.");
        }

        CheckOrder(history, found);
        if (blockPins is not null)
        {
            CheckBlocks(history, blockPins, found);
        }

        return found;
    }

    /// <summary>The own-sessions block of an entry has one pin, under the entry's record key, with the same release rule as a text.</summary>
    private static void CheckBlocks(IReadOnlyList<ConsentTextEntry> history, IReadOnlyDictionary<string, string> blockPins, List<string> found)
    {
        var keys = new HashSet<string>();
        foreach (var entry in history.Where(entry => entry.OwnSessions is not null))
        {
            var key = RecordKey(entry);
            keys.Add(key);
            var actual = BlockHash(entry);
            if (!blockPins.TryGetValue(key, out var pin))
            {
                found.Add($"G1: {key} has no block pin. Add the pin {actual}.");
            }
            else if (pin != actual && entry.Released is not null)
            {
                found.Add($"G2: the released own-sessions block of {key} changed. A released block is never edited: add a revision or a version. Actual hash {actual}.");
            }
            else if (pin != actual)
            {
                found.Add($"G3: the unreleased own-sessions block of {key} changed and its pin was not updated. If the change is deliberate, set the pin to {actual}.");
            }
        }

        foreach (var key in blockPins.Keys.Where(key => !keys.Contains(key)))
        {
            found.Add($"G1: the block pin {key} has no block in the history. Remove the pin, or restore the block.");
        }
    }

    private static void CheckPins(
        ConsentTextEntry entry,
        string name,
        IReadOnlyDictionary<string, string> textPins,
        IReadOnlyDictionary<string, string> recordPins,
        HashSet<string> textKeys,
        HashSet<string> recordKeys,
        List<string> found)
    {
        foreach (var variant in Enum.GetValues<ConsentTextVariant>())
        {
            foreach (var form in Enum.GetValues<ConsentTextForm>())
            {
                var key = TextKey(entry, variant, form);
                textKeys.Add(key);
                var actual = TextHash(entry, variant, form);
                if (!textPins.TryGetValue(key, out var pin))
                {
                    found.Add($"G1: {name} has no text pin for {key}. Add the pin {actual} and its record.");
                }
                else if (pin != actual && entry.Released is not null)
                {
                    found.Add($"G2: the released text {key} changed. A released text is never edited: add a revision (editorial) or a version (material). A new composition belongs to the new entry. Actual hash {actual}.");
                }
                else if (pin != actual)
                {
                    found.Add($"G3: the unreleased text {key} changed and its pin was not updated. If the change is deliberate, set the pin to {actual}.");
                }
            }
        }

        var recordKey = RecordKey(entry);
        recordKeys.Add(recordKey);
        var recordHash = RecordHash(entry);
        if (!recordPins.TryGetValue(recordKey, out var recordPin))
        {
            found.Add($"G1: {name} has no record pin. Add the pin {recordHash}.");
        }
        else if (recordPin != recordHash)
        {
            found.Add($"G9: the record of {name} (class, reason, confirmation or Released) changed. If it is deliberate, set the record pin to {recordHash}, so that a review sees it.");
        }
    }

    private static void CheckRecord(ConsentTextEntry entry, string name, List<string> found)
    {
        var code = string.IsNullOrWhiteSpace(entry.Reason) ? null : ReasonCode.Match(entry.Reason).Groups[1].Value;
        if (string.IsNullOrWhiteSpace(entry.Reason))
        {
            found.Add($"G4: {name} has no reason. Record why the text exists, starting with its criterion code (Initial, E1 to E6, M1 to M10).");
        }
        else if (string.IsNullOrEmpty(code))
        {
            found.Add($"G4: the reason of {name} does not start with a criterion code (Initial, E1 to E6, M1 to M10).");
        }
        else if (code[0] == 'E' && entry.Class != ConsentTextClass.Editorial)
        {
            found.Add($"G4: {name} has the editorial code {code} but class {entry.Class}. The criterion must fit the class (#611).");
        }
        else if (code[0] == 'M' && entry.Class != ConsentTextClass.Material)
        {
            found.Add($"G4: {name} has the material code {code} but class {entry.Class}. The criterion must fit the class (#611).");
        }
        else if (code == "Initial" && (entry.Version != 1 || entry.Revision != 1 || entry.Class != ConsentTextClass.Initial))
        {
            found.Add($"G4: {name} uses the code Initial, which only the first text of a kind (v1 r1, class Initial) may use.");
        }

        if (entry.Version == 1 && entry.Revision == 1 && entry.Class != ConsentTextClass.Initial)
        {
            found.Add($"G5: the first text of a kind ({name}) must be class Initial.");
        }
        else if (entry.Revision > 1 && entry.Class != ConsentTextClass.Editorial)
        {
            found.Add($"G5: {name} is a revision, so it must be Editorial. A material change is a new version (#611 decision 1).");
        }
        else if (entry.Revision == 1 && entry.Version > 1 && entry.Class != ConsentTextClass.Material)
        {
            found.Add($"G5: {name} is a new version, so it must be Material. An editorial change is a revision (#611 decision 1).");
        }

        if (entry.Class == ConsentTextClass.Editorial && entry.Confirmation is null)
        {
            found.Add($"G7: the editorial change {name} has no owner confirmation. An unconfirmed editorial change is material by default (#611 decision 3).");
        }

        if (entry.Released is not null && entry.Confirmation is null)
        {
            found.Add($"G7: {name} is released but not confirmed. Record the owner's confirmation.");
        }

        if (entry.Confirmation is not null && !ConfirmationFormat.IsMatch(entry.Confirmation))
        {
            found.Add($"G7: the confirmation of {name} must read \"#<issue> <yyyy-MM-dd>\".");
        }

        if (entry.Released is not null && !ReleasedFormat.IsMatch(entry.Released))
        {
            found.Add($"G7: Released of {name} must be a stable version such as 1.12.0; only a non-preview release counts (owner decision 1).");
        }
    }

    private static void CheckOrder(IReadOnlyList<ConsentTextEntry> history, List<string> found)
    {
        foreach (var kind in history.GroupBy(entry => entry.Kind))
        {
            ConsentTextEntry? previous = null;
            foreach (var entry in kind)
            {
                var name = $"{entry.Kind} v{entry.Version} r{entry.Revision}";
                var next = previous is null
                    ? entry.Version == 1 && entry.Revision == 1
                    : (entry.Version == previous.Version && entry.Revision == previous.Revision + 1) || (entry.Version == previous.Version + 1 && entry.Revision == 1);
                if (!next)
                {
                    found.Add($"G6: {name} does not follow its predecessor. Versions and revisions of a kind run in order, without gaps, starting at v1 r1.");
                }

                if (previous is { Released: null } && entry.Released is not null)
                {
                    found.Add($"G8: {name} is released while its predecessor is not.");
                }

                previous = entry;
            }
        }
    }
}
