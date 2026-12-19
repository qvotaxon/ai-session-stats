using System;
using System.Collections.Generic;

namespace SessionInsights.Application.Sessions;

/// <summary>
/// Orders version strings by SemVer 2.0 precedence. Never throws: numbers are compared as digit strings, and a string
/// that does not fit the shape ranks below every well-formed version. A null value is the lowest of all.
/// </summary>
public static class SemanticVersionOrder
{
    public static IComparer<string?> Comparer { get; } = System.Collections.Generic.Comparer<string?>.Create(Compare);

    public static int Compare(string? x, string? y)
    {
        if (x is null || y is null)
        {
            return x is null ? (y is null ? 0 : -1) : 1;
        }

        var left = Parse(x);
        var right = Parse(y);
        if (left is null || right is null)
        {
            return left is null && right is null ? Sign(string.CompareOrdinal(x, y)) : left is null ? -1 : 1;
        }

        for (var i = 0; i < 3; i++)
        {
            var core = CompareNumbers(left.Core[i], right.Core[i]);
            if (core != 0)
            {
                return core;
            }
        }

        return ComparePrerelease(left.Prerelease, right.Prerelease);
    }

    private static int ComparePrerelease(string? x, string? y)
    {
        if (x is null || y is null)
        {
            return x is null ? (y is null ? 0 : 1) : -1;
        }

        var left = x.Split('.');
        var right = y.Split('.');
        for (var i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            var identifier = CompareIdentifiers(left[i], right[i]);
            if (identifier != 0)
            {
                return identifier;
            }
        }

        return Sign(left.Length.CompareTo(right.Length));
    }

    private static int CompareIdentifiers(string x, string y)
    {
        var xNumeric = IsNumeric(x);
        var yNumeric = IsNumeric(y);
        if (xNumeric && yNumeric)
        {
            return CompareNumbers(x, y);
        }

        return xNumeric != yNumeric ? (xNumeric ? -1 : 1) : Sign(string.CompareOrdinal(x, y));
    }

    private static int CompareNumbers(string x, string y)
    {
        var left = x.TrimStart('0');
        var right = y.TrimStart('0');
        return left.Length != right.Length
            ? Sign(left.Length.CompareTo(right.Length))
            : Sign(string.CompareOrdinal(left, right));
    }

    private static bool IsNumeric(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static Parsed? Parse(string value)
    {
        var withoutBuild = value.Split('+', 2)[0];
        var parts = withoutBuild.Split('-', 2);
        var core = parts[0].Split('.');
        if (core.Length != 3 || !Array.TrueForAll(core, IsNumeric))
        {
            return null;
        }

        return new Parsed(core, parts.Length == 2 ? parts[1] : null);
    }

    private static int Sign(int value) => Math.Sign(value);

    private sealed record Parsed(string[] Core, string? Prerelease);
}
