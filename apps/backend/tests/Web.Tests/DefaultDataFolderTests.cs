using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary>A server with a configured data folder writes nothing to the default data folder, so a test run never touches the developer's real data.</summary>
[Collection("IsolatedHost")]
public sealed class DefaultDataFolderTests
{
    [Fact]
    public async Task A_server_with_a_configured_data_folder_writes_nothing_to_the_default_one()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await SeparateHost.StartAsync(configureDataRoot: true, ct);
        foreach (var path in AnonymousSurfaceTests.Rows.Select(row => row.Data.Item1))
        {
            foreach (var method in AnonymousSurfaceTests.Methods)
            {
                using var request = new HttpRequestMessage(method, path);
                using var response = await host.Client.SendAsync(request, ct);
            }
        }

        using var page = await host.Client.GetAsync("/", ct);
        page.StatusCode.ShouldBe(HttpStatusCode.OK);

        (await host.StopAndListDefaultDataFilesAsync()).ShouldBeEmpty();
        Directory.Exists(Path.Combine(host.DataRoot, "logs")).ShouldBeTrue("the server should log under the configured data folder");
    }

    [Fact]
    public async Task A_server_without_a_configured_data_folder_is_seen_writing_to_the_default_one()
    {
        // Proves that the previous test can fail: it looks in the folder that the server really uses by default.
        await using var host = await SeparateHost.StartAsync(configureDataRoot: false, TestContext.Current.CancellationToken);

        (await host.StopAndListDefaultDataFilesAsync()).ShouldContain(file => file.StartsWith("logs" + Path.DirectorySeparatorChar));
    }
}
