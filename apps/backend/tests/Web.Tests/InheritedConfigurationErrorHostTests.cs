using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary>
/// A host whose COPILOT_HOME is inherited from the environment and points to a real folder that is not the user's own (the system
/// folder), with no CopilotHome option set (issue #658). It starts only the small error host. The factory removes the base class's pin of the
/// option for the host and restores only the real variable; the pin is restored by the base class, which owns it.
/// </summary>
public sealed class InheritedCopilotHomeHostFactory : IsolatedHostFactory
{
    public InheritedCopilotHomeHostFactory()
    {
        Environment.SetEnvironmentVariable("SessionInsights__CopilotHome", null);
        Environment.SetEnvironmentVariable("COPILOT_HOME", Environment.SystemDirectory);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            Environment.SetEnvironmentVariable("COPILOT_HOME", null);
        }
    }
}

[Collection("IsolatedHost")]
public sealed class InheritedConfigurationErrorHostTests(InheritedCopilotHomeHostFactory copilot) : IClassFixture<InheritedCopilotHomeHostFactory>
{
    [Fact]
    public async Task ConfigurationErrorHost_CopilotFolderRefused_ErrorHost()
    {
        using var client = copilot.CreateClient();

        using var response = await client.GetAsync("/startup", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using var json = JsonDocument.Parse(body);
        json.RootElement.GetProperty("status").GetString().ShouldBe("configuration-error");
        var refused = json.RootElement.GetProperty("refused").EnumerateArray().ToList();
        refused.Select(i => i.GetProperty("option").GetString()).ShouldBe(["COPILOT_HOME"]);
        refused[0].GetProperty("reason").GetString().ShouldBe("other-owner");
        body.ShouldNotContain(Environment.SystemDirectory, Case.Insensitive);
    }
}
