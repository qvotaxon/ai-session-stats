using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Snapshots;

public sealed class ProjectHasherTests
{
    private static readonly byte[] Salt = [1, 2, 3, 4, 5, 6, 7, 8];

    [Theory]
    [InlineData(@"C:\Work\App\", "C:/work/app")]
    [InlineData("c:/work/app", "C:\\WORK\\APP")]
    [InlineData("c:/work/app//", "c:/work/app")]
    public void ProjectHasher_SamePathDifferentCaseOrTrailingSlash_SameHash(string a, string b)
    {
        var hasher = new ProjectHasher("salt-1", Salt);

        hasher.Hash(a).ShouldBe(hasher.Hash(b));
    }

    [Fact]
    public void ProjectHasher_OtherPathOrOtherSalt_OtherHash()
    {
        var hasher = new ProjectHasher("salt-1", Salt);
        var other = new ProjectHasher("salt-2", [9, 9, 9, 9]);

        hasher.Hash("c:/work/app").ShouldNotBe(hasher.Hash("c:/work/other"));
        hasher.Hash("c:/work/app").ShouldNotBe(other.Hash("c:/work/app"));
    }

    [Fact]
    public void ProjectHasher_Hash_IsLowercaseHexAndHoldsNoPath()
    {
        var hash = new ProjectHasher("salt-1", Salt).Hash("c:/work/app");

        hash.Length.ShouldBe(64);
        hash.ShouldBe(hash.ToLowerInvariant());
        hash.ShouldNotContain("work");
    }
}
