using System;
using Shouldly;
using SessionInsights.Domain.Sessions;
using Xunit;

namespace SessionInsights.Application.Tests;

public sealed class RepositoryIdentityTests
{
    [Fact]
    public void Equals_SamePathInAnotherCase_IsEqualOnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Paths ignore case on Windows only.");
        var first = new RepositoryIdentity(@"C:\Work\Demo\.git", isRepository: true);
        var second = new RepositoryIdentity(@"c:\work\demo\.git", isRepository: true);

        second.ShouldBe(first);
        second.GetHashCode().ShouldBe(first.GetHashCode());
    }

    [Fact]
    public void Equals_RepositoryAndFolderWithOnePath_AreNotEqual() =>
        new RepositoryIdentity(@"C:\work\demo", isRepository: true)
            .ShouldNotBe(new RepositoryIdentity(@"C:\work\demo", isRepository: false));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToString_DoesNotHoldThePath(bool isRepository) =>
        new RepositoryIdentity(@"C:\work\secret-name", isRepository).ToString().ShouldNotContain("secret-name");
}
