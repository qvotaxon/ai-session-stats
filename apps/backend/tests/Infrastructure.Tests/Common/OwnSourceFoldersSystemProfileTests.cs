using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>Missing source folders directly in a profile that another account owns do not stop the start (issue #751).</summary>
public sealed class OwnSourceFoldersSystemProfileTests
{
    private const string ClaudeFolder = @"C:\Users\example-user\.claude";
    private const string CopilotFolder = @"C:\Users\example-user\.copilot";

    [Fact]
    public void Validate_ConfiguredMissingFoldersInProfile_Accepted()
    {
        var options = new SessionInsightsOptions
        {
            ClaudeRoot = ClaudeFolder + @"\projects",
            ClaudeConfigDir = ClaudeFolder,
            CopilotRoot = CopilotFolder + @"\session-state",
            CopilotHome = CopilotFolder,
        };

        OwnSourceFolders.Validate(options, new SystemOwnedProfile().Check).ShouldBeEmpty();
    }

    [Fact]
    public void Validate_InheritedMissingFoldersInProfile_Accepted() =>
        OwnSourceFolders.Validate(
            new SessionInsightsOptions(),
            new SystemOwnedProfile().Check,
            name => name switch
            {
                SessionInsightsOptions.ClaudeConfigDirVariable => ClaudeFolder,
                SessionInsightsOptions.CopilotHomeVariable => CopilotFolder,
                _ => null,
            }).ShouldBeEmpty();
}
