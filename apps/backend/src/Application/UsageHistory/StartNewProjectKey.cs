using System;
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
        return answer switch
        {
            { Code: { } code, Detail: { } detail } => throw new ConflictException(detail, code),
            { Result: { } created } => new ResultDto(created),
            _ => throw new InvalidOperationException("A project key answer holds a result or a refusal."),
        };
    }
}
