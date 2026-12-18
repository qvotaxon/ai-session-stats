using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

public sealed class AnonymousHostFactory : IsolatedHostFactory;

/// <summary>
/// Pins what the server answers without the token, for every path class and every HTTP method, in Production with a static folder.
/// A path or method that answers outside this table is a change to the anonymous surface and needs a decision first.
/// </summary>
[Collection("IsolatedHost")]
public sealed class AnonymousSurfaceTests(AnonymousHostFactory factory) : IClassFixture<AnonymousHostFactory>
{
    private static readonly HttpMethod[] Methods =
        [HttpMethod.Get, HttpMethod.Head, HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete, HttpMethod.Patch, HttpMethod.Options];

    private static readonly int[] Ok = [200];
    private static readonly int[] NotFound = [404];
    private static readonly int[] Unauthorized = [401];

    // path, GET, HEAD, every other method
    public static TheoryData<string, int[], int[], int[]> Rows => new()
    {
        { "/health", Ok, Ok, Ok },
        { "/startup", Ok, NotFound, NotFound },
        { "/version", Ok, NotFound, NotFound },
        { "/", Ok, NotFound, NotFound },
        { "/index.html", Ok, Ok, NotFound },
        { "/app.js", Ok, Ok, NotFound },
        { "/some/client/route", Ok, NotFound, NotFound },
        { "/x.js", NotFound, NotFound, NotFound },
        { "/x.json", NotFound, NotFound, NotFound },
        { "/openapi/v1.json", NotFound, NotFound, NotFound },
        { "/scalar", Ok, NotFound, NotFound },
        { "/api/v1/settings", Unauthorized, Unauthorized, Unauthorized },
        { "/api/v1/notifications/pending", Unauthorized, Unauthorized, Unauthorized },
        { "/api/v1/sessions", Unauthorized, Unauthorized, Unauthorized },
    };

    [Theory]
    [MemberData(nameof(Rows))]
    public async Task Anonymous_requests_get_the_pinned_status_for_every_method(string path, int[] get, int[] head, int[] other)
    {
        using var client = factory.CreateClient();
        var observed = new List<string>();
        foreach (var method in Methods)
        {
            using var request = new HttpRequestMessage(method, path);
            using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
            var allowed = method == HttpMethod.Get ? get : method == HttpMethod.Head ? head : other;
            if (!allowed.Contains((int)response.StatusCode))
            {
                observed.Add($"{method} {path} -> {(int)response.StatusCode}, expected {string.Join("/", allowed)}");
            }
        }

        observed.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_openapi_document_is_not_served_in_production()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.ShouldNotBe("application/json");
    }

    [Fact]
    public async Task The_host_stays_inside_the_temp_root()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/", TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        factory.AssertConfinedToTempRoot();
    }
}
