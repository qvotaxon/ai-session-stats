using SessionInsights.Infrastructure.Insights;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

public sealed class OwnInsightsFilesTests
{
    [Theory]
    [InlineData("insights.corrupt-20261229T101500Z.db")]
    [InlineData("insights.corrupt-20261229T101500Z-1.db")]
    [InlineData("insights.corrupt-20261229T101500Z.db-wal")]
    [InlineData("insights.corrupt-20261229T101500Z.db-shm")]
    [InlineData("insights.corrupt-20261229T101500Z-12.db-journal")]
    [InlineData("INSIGHTS.CORRUPT-20261229T101500Z.DB")]
    public void CorruptCopy_WholeNameOfACopyOrItsSideFile_Matches(string name) =>
        OwnInsightsFiles.CorruptCopy().IsMatch(name).ShouldBeTrue();

    [Theory]
    [InlineData("insights.db")]
    [InlineData("insights.corrupt-20261229.db")]
    [InlineData("insights.corrupt-20261229T101500Z.db.bak")]
    [InlineData("insights.corrupt-20261229T101500Z.db-other")]
    [InlineData("insights.corrupt-20261229T101500Z-.db")]
    [InlineData("insights.corrupt-20261229T101500Z.db\n")]
    [InlineData("my-insights.corrupt-20261229T101500Z.db")]
    public void CorruptCopy_AnyOtherName_DoesNotMatch(string name) => OwnInsightsFiles.CorruptCopy().IsMatch(name).ShouldBeFalse();
}
