using System.Threading;
using System.Threading.Tasks;
using Mediator;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Application.UsageHistory;

/// <summary>The new project key of <c>POST /api/v1/usage-history/project-key</c> (#554, D15).</summary>
public sealed record StartNewProjectKeyCommand : ICommand<ResultDto>;

public sealed class StartNewProjectKeyCommandHandler(IUsageHistoryProjectKey projectKey) : ICommandHandler<StartNewProjectKeyCommand, ResultDto>
{
    public async ValueTask<ResultDto> Handle(StartNewProjectKeyCommand command, CancellationToken cancellationToken)
    {
        var answer = ProjectKeyAnswer.From(await projectKey.StartNewProjectKeyAsync(cancellationToken));
        return answer.Code is null
            ? new ResultDto(answer.Result!)
            : throw new ConflictException(answer.Detail!, answer.Code);
    }
}
