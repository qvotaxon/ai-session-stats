using System;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>The assembly fixture of <c>TestProcessEnvironment.cs</c> ran before this test.</summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class TestProcessEnvironmentTests
{
    [Fact]
    public void TestProcess_InheritedFolderVariablesAreCleared()
    {
        Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR").ShouldBeNull();
        Environment.GetEnvironmentVariable("COPILOT_HOME").ShouldBeNull();
    }
}
