using System;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary>The assembly fixture linked from <c>Infrastructure.Tests/TestProcessEnvironment.cs</c> ran before any host was built.</summary>
[Collection("IsolatedHost")]
public sealed class TestProcessEnvironmentTests
{
    [Fact]
    public void TestProcess_InheritedFolderVariablesAreCleared()
    {
        Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR").ShouldBeNull();
        Environment.GetEnvironmentVariable("COPILOT_HOME").ShouldBeNull();
    }
}
