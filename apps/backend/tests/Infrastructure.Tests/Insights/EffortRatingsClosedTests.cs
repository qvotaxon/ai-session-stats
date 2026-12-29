using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>
/// No effort rating can be stored before the consent texts of #888 exist. These tests use the real consent catalogue. They are meant
/// to fail when the text, the route or the first caller of the store is added: that change is where the open points of #629 are due.
/// </summary>
public sealed partial class EffortRatingStoreTests
{
    [Fact]
    public async Task NoTextAndNoRoute_CanGiveConsentForEffortRatings()
    {
        ConsentTexts.History.ShouldNotContain(entry => entry.Kind == Kind);
        ConsentCatalogue.Default.Knows(Kind).ShouldBeFalse();
        // Every other label is one the route knows, so that only the kind can be what it refuses.
        var command = new AnswerConsentCommand(Kind, "give", 1, 1, "default-folder", "normal", "settings", null);
        Should.Throw<RequestValidationException>(() => ConsentAnswerRules.Parse(command, ConsentCatalogue.Default))
            .Message.ShouldStartWith("kind ");
        var fs = new FileSystem();
        var service = new ConsentService(
            consent.Store, new ConsentStateReader(consent.Store, fs, ConsentCatalogue.Default), consent.Snapshots, ConsentCatalogue.Default,
            clock);

        (await service.GiveAsync(Kind, Shown, Ct)).ShouldBe(ConsentChangeResult.UnknownKind);

        File.Exists(Path.Combine(root, ConsentStore.FileName)).ShouldBeFalse();
    }

    /// <summary>A record edited by hand, or written by a newer version.</summary>
    [Fact]
    public async Task AGiveInTheRecord_DoesNotCountWhileTheKindHasNoText()
    {
        File.WriteAllText(
            Path.Combine(root, ConsentStore.FileName),
            """{"schemaVersion":1,"kinds":{"effort-ratings":{"answers":[{"action":"give","textVersion":1,"at":"2026-12-01T10:00:00.000Z"}]}}}""");
        consent.Store.Load().Answers(Kind).ShouldHaveSingleItem();
        var gate = new ConsentGate(new ConsentStateReader(consent.Store, new FileSystem(), ConsentCatalogue.Default));

        gate.IsGiven(Kind).ShouldBeFalse();
        var closed = StoreWith(consent.Store, gate);
        (await closed.SetAsync(new("claude", Session, "made-up-project", Today, EffortRatingValue.Smooth), Ct))
            .ShouldBe(InsightsRefusal.ConsentNotGiven);
        await closed.GrantAsync(Ct);

        Directory.Exists(Folder).ShouldBeFalse();
    }

    [Fact]
    public void NothingInTheApp_CallsTheRatingsStoreToSetARating()
    {
        var source = Path.GetFullPath(Path.Combine(ThisFolder(), "..", "..", "..", "src"));
        var users = Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Where(path => File.ReadAllText(path).Contains("EffortRatingStore", StringComparison.Ordinal))
            .ToList();

        // Whoever reaches the store does it by one of these two names. A new file here is a new way to the store.
        users.Select(Path.GetFileName).Order(StringComparer.Ordinal).ShouldBe(
            ["DependencyInjection.cs", "EffortRatingStartup.cs", "EffortRatingStore.cs", "IInsightsStores.cs"]);
        users.ShouldNotContain(path => File.ReadAllText(path).Contains(".SetAsync(", StringComparison.Ordinal));
    }

    private static string ThisFolder([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
}
