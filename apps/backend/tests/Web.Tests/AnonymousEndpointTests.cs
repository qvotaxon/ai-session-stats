using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary>
/// The token check covers /api only, so an endpoint outside /api is anonymous without anyone deciding it (#512). Every such endpoint is
/// listed here with the record of the decision; a new one fails the test until it moves under /api or gets its own decision.
/// </summary>
[Collection("Security")]
public sealed class AnonymousEndpointTests(SecurityFixture factory)
{
    private static readonly Dictionary<string, string> Anonymous = new(StringComparer.Ordinal)
    {
        ["/health"] = "ADR-0001: no data",
        ["/startup"] = "ADR-0001, amendment for #512: readiness status only",
        ["/version"] = "ADR-0005: application version only",
        ["/update-status"] = "ADR-0024: update status for the tray",
        ["/update-status/check"] = "ADR-0024: needs the tray header and no body",
        ["/{*path:nonfile}"] = "The page itself (index.html); answers 404 for /api",
    };

    [Fact]
    public void Every_endpoint_outside_api_is_on_the_list_of_anonymous_endpoints()
    {
        var routes = Routes(factory.Services.GetRequiredService<EndpointDataSource>().Endpoints);

        routes.ShouldContain(route => IsUnderApi(route));
        Unlisted(routes).ShouldBeEmpty("Move it under /api, or record the decision in an ADR and add it to the list.");
        Anonymous.Keys.Except(routes).ShouldBeEmpty("The list names an endpoint that no longer exists.");
    }

    [Fact]
    public void An_endpoint_outside_api_that_is_not_listed_is_named()
    {
        using var app = WebApplication.CreateSlimBuilder().Build();
        app.MapGet("/api/v1/covered", () => "");
        app.MapGet("/apiary", () => "");
        app.MapGet("forgotten/{id}", () => "");
        app.MapGet("/health", () => "");

        Unlisted(Routes(((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints))).ShouldBe(["/apiary", "/forgotten/{id}"]);
    }

    private static string[] Routes(IEnumerable<Microsoft.AspNetCore.Http.Endpoint> endpoints) =>
        [.. endpoints.OfType<RouteEndpoint>()
            .Select(endpoint => "/" + endpoint.RoutePattern.RawText?.TrimStart('/'))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

    private static string[] Unlisted(IEnumerable<string> routes) =>
        [.. routes.Where(route => !IsUnderApi(route) && !Anonymous.ContainsKey(route))];

    // The same rule as ApiTokenMiddleware: a whole first segment, in any case.
    private static bool IsUnderApi(string route) =>
        route.Equals("/api", StringComparison.OrdinalIgnoreCase) || route.StartsWith("/api/", StringComparison.OrdinalIgnoreCase);
}
