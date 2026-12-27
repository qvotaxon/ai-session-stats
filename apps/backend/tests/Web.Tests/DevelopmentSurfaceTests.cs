using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using SessionInsights.Web.Middleware;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

public sealed class DevelopmentHostFactory : IsolatedHostFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Development");
}

/// <summary>The Development environment serves no API test page and no OpenAPI document, and sends the same content security policy.</summary>
[Collection("IsolatedHost")]
public sealed class DevelopmentSurfaceTests(DevelopmentHostFactory factory) : IClassFixture<DevelopmentHostFactory>
{
    [Fact]
    public async Task GetOpenApiDocument_InDevelopment_AnswersNotFound()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/scalar")]
    [InlineData("/openapi/v1")]
    public async Task GetFormerDocumentationPath_InDevelopment_GetsTheAppWithTheNormalPolicy(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues("Content-Security-Policy").Single().ShouldBe(SecurityHeadersMiddleware.ContentSecurityPolicy);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("spa");
    }
}
