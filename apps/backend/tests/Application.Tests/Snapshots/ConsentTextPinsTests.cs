using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Snapshots;

public sealed class ConsentTextPinsTests
{
    private static readonly string[] Kinds = [ConsentKinds.UsageHistory, ConsentKinds.AgentNames];

    private static string Sha256Hex(string text) =>
        Convert.ToHexString(SHA256.HashData(new UTF8Encoding(false).GetBytes(text))).ToLowerInvariant();

    [Fact]
    public void ConsentTexts_Full_MatchesPins()
    {
        var actual = new Dictionary<string, string>();
        foreach (var kind in Kinds)
        {
            foreach (var variant in Enum.GetValues<ConsentTextVariant>())
            {
                foreach (var storedData in new[] { false, true })
                {
                    var text = ConsentTexts.Get(kind, 1, variant, storedData);
                    text.ShouldNotBeNull();
                    actual[$"{kind}|1|1|{variant}|{(storedData ? "stored-data" : "normal")}"] = Sha256Hex(text.Full);
                }
            }
        }

        var mismatches = actual
            .Where(pair => !ConsentTextPins.Text.TryGetValue(pair.Key, out var pin) || pin != pair.Value)
            .Select(pair => $"{pair.Key} actual {pair.Value}")
            .Concat(ConsentTextPins.Text.Keys.Except(actual.Keys).Select(key => $"{key} has a pin but no text"))
            .ToList();

        mismatches.ShouldBeEmpty("a consent text changed or a pin is missing; a released text is never edited, an unreleased one is re-pinned on purpose");
    }
}
