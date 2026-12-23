using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.UsageHistory;

/// <summary>The handler asks the port once and maps its answer through the pure <c>ProjectKeyAnswer</c> (#554, D15).</summary>
public sealed class StartNewProjectKeyTests
{
    private readonly IUsageHistoryProjectKey _projectKey = Substitute.For<IUsageHistoryProjectKey>();

    private ValueTask<ResultDto> HandleAsync() =>
        new StartNewProjectKeyCommandHandler(_projectKey).Handle(new StartNewProjectKeyCommand(), CancellationToken.None);

    [Fact]
    public async Task StartNewProjectKey_Created_ReturnsCreated()
    {
        _projectKey.StartNewProjectKeyAsync(Arg.Any<CancellationToken>()).Returns(NewProjectKeyResult.Created);

        var result = await HandleAsync();

        result.Result.ShouldBe("created");
        await _projectKey.Received(1).StartNewProjectKeyAsync(Arg.Any<CancellationToken>());
    }

    public static TheoryData<NewProjectKeyResult, string, string> Refusals => new()
    {
        { NewProjectKeyResult.NotGiven, UsageHistoryCodes.HistoryNotRecording, "Usage history is not being recorded, so no project key can be started." },
        { NewProjectKeyResult.ClearPending, UsageHistoryCodes.ClearNotFinished, "The Clear is not finished." },
        { NewProjectKeyResult.SaltPresent, UsageHistoryCodes.ProjectKeyPresent, "There is already a project key." },
        { NewProjectKeyResult.SaltUnreadable, UsageHistoryCodes.ProjectKeyUnreadable, "The project key cannot be read, so no new key is started." },
        { NewProjectKeyResult.WatermarkUnreadable, UsageHistoryCodes.ClearTimeUnreadable, "The time of the last Clear cannot be read, so no new key is started." },
        { NewProjectKeyResult.FolderNotRestricted, UsageHistoryCodes.FolderNotRestricted, "The usage history folder could not be limited to your user account." },
        { NewProjectKeyResult.Failed, UsageHistoryCodes.ProjectKeyFailed, "A file could not be written. No project key was started; trying again is safe." },
    };

    [Fact]
    public void StartNewProjectKey_RefusalsCoverEverythingButCreated() =>
        Refusals.Select(row => row.Data.Item1)
            .ShouldBe(System.Enum.GetValues<NewProjectKeyResult>().Where(value => value != NewProjectKeyResult.Created), ignoreOrder: true);

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task StartNewProjectKey_Refused_ThrowsConflictWithCode(NewProjectKeyResult refusal, string code, string detail)
    {
        _projectKey.StartNewProjectKeyAsync(Arg.Any<CancellationToken>()).Returns(refusal);

        var thrown = await Should.ThrowAsync<ConflictException>(async () => await HandleAsync());

        thrown.Code.ShouldBe(code);
        thrown.Message.ShouldBe(detail);
    }
}
