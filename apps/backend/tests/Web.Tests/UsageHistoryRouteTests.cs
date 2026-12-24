using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using SessionInsights.Application.UsageHistory;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary>
/// The guard on the routes under <c>/api/v1/usage-history</c> (#554, D9): the list is closed, no route is an import, and none takes a body
/// or a parameter (the confirmation is the screen's, D11), except the consent answer of #555, named below. A new route is added to the list on purpose, in the pull request that adds it.
/// </summary>
[Collection("IsolatedHost")]
public sealed class UsageHistoryRouteTests(UsageHistoryReadHostFactory factory) : IClassFixture<UsageHistoryReadHostFactory>
{
    private const string Prefix = "api/v1/usage-history";

    // The one route with a body: the answer says which consent question and which text it answers (#555).
    private const string ConsentAnswer = "PUT api/v1/usage-history/consent";

    private static readonly string[] Allowed =
    [
        "DELETE api/v1/usage-history",
        "GET api/v1/usage-history",
        "GET api/v1/usage-history/consent",
        "GET api/v1/usage-history/export",
        "POST api/v1/usage-history/project-key",
        ConsentAnswer,
    ];

    private List<RouteEndpoint> Endpoints() =>
        factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(e => (e.RoutePattern.RawText ?? "").StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            .ToList();

    private static IEnumerable<string> Methods(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];

    [Fact]
    public void Routes_NoImportEndpoint()
    {
        var endpoints = Endpoints();
        endpoints.ShouldNotBeEmpty("the routes exist, so the scan looks at something");

        var routes = endpoints
            .SelectMany(e => Methods(e).Select(m => m.ToUpperInvariant() + " " + e.RoutePattern.RawText!.ToLowerInvariant()))
            .Order(StringComparer.Ordinal)
            .ToList();

        routes.ShouldBe(Allowed);
        routes.ShouldNotContain(r => r.Contains("import", StringComparison.Ordinal));
    }

    [Fact]
    public void Routes_TakeNoBodyAndNoParameter()
    {
        var endpoints = Endpoints();
        endpoints.Count.ShouldBe(Allowed.Length, "every allowed route is found, so the loop below looks at each");

        foreach (var endpoint in endpoints)
        {
            var action = endpoint.Metadata.GetMetadata<ControllerActionDescriptor>().ShouldNotBeNull();
            var parameters = action.Parameters.Where(p => p.ParameterType != typeof(CancellationToken)).ToList();

            if (Methods(endpoint).Single() + " " + endpoint.RoutePattern.RawText == ConsentAnswer)
            {
                var body = parameters.ShouldHaveSingleItem();
                body.ParameterType.ShouldBe(typeof(AnswerConsentCommand));
                body.BindingInfo.ShouldNotBeNull().BindingSource.ShouldBe(BindingSource.Body);
                continue;
            }

            parameters.Select(p => p.Name).ShouldBeEmpty("no parameter of " + endpoint.RoutePattern.RawText);
            action.Parameters.ShouldAllBe(p => p.BindingInfo == null || p.BindingInfo.BindingSource != BindingSource.Body);
        }
    }
}
