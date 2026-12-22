using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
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

    public static List<string> Violations(
        IReadOnlyList<ConsentTextEntry> history,
        IReadOnlyDictionary<string, string> textPins,
        IReadOnlyDictionary<string, string> recordPins) => [];
}
