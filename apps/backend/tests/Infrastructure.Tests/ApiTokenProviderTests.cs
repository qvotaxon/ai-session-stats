using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Security;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

// Real file system on purpose: the token file ACL cannot be faked.
public sealed partial class ApiTokenProviderTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "si-token-tests-" + Guid.NewGuid().ToString("N"));

    private string TokenPath => Path.Combine(root, "token");

    private string MarkerPath => Path.Combine(root, "token.v2");

    [GeneratedRegex("^[A-Za-z0-9_-]{43}$")]
    private static partial Regex TokenFormat();

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private ApiTokenProvider Provider(ILogger<ApiTokenProvider>? logger = null) =>
        new(Options.Create(new SessionInsightsOptions { DataRoot = root }), logger ?? NullLogger<ApiTokenProvider>.Instance);

    private static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    private string SeedToken(string content)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(TokenPath, content);
        return content;
    }

    [Fact]
    public void A_fresh_install_creates_a_token_and_the_marker()
    {
        var provider = Provider();

        TokenFormat().IsMatch(provider.Token).ShouldBeTrue();
        File.ReadAllText(TokenPath).ShouldBe(provider.Token);
        File.Exists(MarkerPath).ShouldBeTrue();
    }

    [Fact]
    public void An_existing_token_without_the_marker_is_replaced_once()
    {
        var old = SeedToken(NewToken());

        var provider = Provider();

        provider.Token.ShouldNotBe(old);
        TokenFormat().IsMatch(provider.Token).ShouldBeTrue();
        File.ReadAllText(TokenPath).ShouldBe(provider.Token);
        File.Exists(MarkerPath).ShouldBeTrue();
        provider.IsValid(provider.Token).ShouldBeTrue();
        provider.IsValid(old).ShouldBeFalse();
    }

    [Fact]
    public void A_second_start_keeps_the_replaced_token()
    {
        SeedToken(NewToken());
        var first = Provider().Token;

        var second = Provider().Token;

        second.ShouldBe(first);
        File.ReadAllText(TokenPath).ShouldBe(first);
    }

    [Fact]
    public void A_token_with_the_marker_is_kept()
    {
        var existing = SeedToken(NewToken());
        File.WriteAllText(MarkerPath, string.Empty);

        Provider().Token.ShouldBe(existing);
        File.ReadAllText(TokenPath).ShouldBe(existing);
    }

    [Fact]
    public void A_token_with_the_marker_is_trimmed_as_before()
    {
        var existing = NewToken();
        SeedToken(existing + "\r\n");
        File.WriteAllText(MarkerPath, string.Empty);

        Provider().Token.ShouldBe(existing);
    }

    [Fact]
    public void A_short_token_is_regenerated_even_with_the_marker()
    {
        SeedToken("too-short");
        File.WriteAllText(MarkerPath, string.Empty);

        var provider = Provider();

        TokenFormat().IsMatch(provider.Token).ShouldBeTrue();
        File.ReadAllText(TokenPath).ShouldBe(provider.Token);
    }

    [Fact]
    public void A_marker_write_failure_still_starts_with_a_valid_token()
    {
        var old = SeedToken(NewToken());
        Directory.CreateDirectory(MarkerPath); // a directory at the marker path makes the marker write fail

        var provider = Provider();

        provider.Token.ShouldNotBe(old);
        TokenFormat().IsMatch(provider.Token).ShouldBeTrue();
        File.ReadAllText(TokenPath).ShouldBe(provider.Token);
        File.Exists(MarkerPath).ShouldBeFalse();
    }

    [Fact]
    public void A_marker_write_failure_logs_a_warning_without_the_token()
    {
        SeedToken(NewToken());
        Directory.CreateDirectory(MarkerPath);
        var logger = new ListLogger<ApiTokenProvider>();

        var provider = Provider(logger);

        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Exception.ShouldBeNull(); // an exception object would put the token folder path in the log
        entry.Properties["ExceptionType"].ShouldBe(nameof(UnauthorizedAccessException));
        logger.AllText().ShouldNotContain(text => text.Contains(provider.Token, StringComparison.Ordinal));
        logger.AllText().ShouldNotContain(text => text.Contains(root, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_marker_write_that_succeeds_logs_nothing()
    {
        var logger = new ListLogger<ApiTokenProvider>();

        Provider(logger);

        logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void The_token_file_is_not_inherited_from_the_folder_on_windows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows ACLs only.");
        Provider();

        var rules = new FileInfo(TokenPath).GetAccessControl();
        rules.AreAccessRulesProtected.ShouldBeTrue();
    }
}
