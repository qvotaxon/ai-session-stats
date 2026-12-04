using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using SessionInsights.Application.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

[Collection("Security")]
public sealed class TokenReplacementTests(SecurityFixture fixture)
{
    [Fact]
    public async Task A_token_issued_before_this_release_is_replaced_before_health_answers()
    {
        var dataRoot = Path.Combine(Path.GetTempPath(), "si-token-replacement-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dataRoot);
        try
        {
            var tokenPath = Path.Combine(dataRoot, "token");
            var seeded = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            File.WriteAllText(tokenPath, seeded);

            using var app = fixture.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.PostConfigure<SessionInsightsOptions>(o => o.DataRoot = dataRoot)));
            using var client = app.CreateClient();
            using var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

            // Nothing resolves IApiTokenProvider here: only the startup of the request pipeline can have replaced the file.
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var current = File.ReadAllText(tokenPath).Trim();
            current.ShouldNotBe(seeded);
            Regex.IsMatch(current, "^[A-Za-z0-9_-]{43}$").ShouldBeTrue();
            File.Exists(Path.Combine(dataRoot, "token.v2")).ShouldBeTrue();
        }
        finally
        {
            try
            {
                Directory.Delete(dataRoot, true);
            }
            catch (IOException)
            {
                // Best effort: the temp folder is not important.
            }
        }
    }
}
