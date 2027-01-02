using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Mediator;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Application.UsageHistory;

/// <summary>One raised folder kind the user ticked, as the labels the consent view answered.</summary>
public sealed record OwnSessionsChoiceDto(string? Source, string? Kind);

/// <summary>
/// The answer to a consent question (#555). The fields are the labels of the consent view, so that the record names the text the user saw.
/// A withdrawal needs <see cref="Kind"/>, <see cref="Action"/> and <see cref="Surface"/> only.
/// </summary>
public sealed record AnswerConsentCommand(
    string? Kind,
    string? Action,
    int? TextVersion,
    int? TextRevision,
    string? TextVariant,
    string? TextForm,
    string? Surface,
    IReadOnlyList<OwnSessionsChoiceDto?>? OwnSessions) : ICommand<ConsentAnswerDto>;

/// <summary>What a withdrawal deleted. A count that is not known is null, never 0.</summary>
public sealed record ConsentDeletedDto(int? Months, int? Rows, long? Bytes, int? NameRows);

/// <summary><see cref="Deleted"/> is null for a give and a decline, which delete nothing.</summary>
public sealed record ConsentAnswerDto(ConsentDeletedDto? Deleted);

public sealed class AnswerConsentCommandHandler(
    IConsentService consent,
    ISnapshotStore store,
    IUsageHistoryFiles files,
    ConsentCatalogue catalogue,
    ILogger<AnswerConsentCommandHandler> logger) : ICommandHandler<AnswerConsentCommand, ConsentAnswerDto>
{
    public async ValueTask<ConsentAnswerDto> Handle(AnswerConsentCommand command, CancellationToken cancellationToken)
    {
        var answer = ConsentAnswerRules.Parse(command, catalogue);
        return answer.Shown is { } shown
            ? await GiveOrDeclineAsync(answer, shown, cancellationToken)
            : await WithdrawAsync(answer, cancellationToken);
    }

    private async Task<ConsentAnswerDto> GiveOrDeclineAsync(ParsedConsentAnswer answer, ConsentShown shown, CancellationToken cancellationToken)
    {
        ConsentChangeResult result;
        try
        {
            ConsentAnswerRules.EnsureAllowed(
                answer, catalogue, ConsentTexts.VariantFor(files.Read().FolderFlags), consent.StateOf(answer.Kind));
            result = answer.Action == ConsentAction.Give
                ? await consent.GiveAsync(answer.Kind, shown, cancellationToken)
                : await consent.DeclineAsync(answer.Kind, shown, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("A consent answer could not be saved ({ExceptionType})", ex.GetType().Name);
            throw ConsentAnswerRules.NotSaved(consent.RecordProblem());
        }

        ConsentAnswerRules.EnsureDone(result);
        return new ConsentAnswerDto(null);
    }

    private async Task<ConsentAnswerDto> WithdrawAsync(ParsedConsentAnswer answer, CancellationToken cancellationToken)
    {
        // Storing stops before anything else happens, so that a request that is cut off leaves it stopped (#924).
        consent.StopStoring(answer.Kind);

        // The consent layer returns no counts, so they are read just before the withdrawal.
        ConsentDeletedDto deleted;
        try
        {
            deleted = await CountAsync(answer.Kind, cancellationToken);
        }
        catch
        {
            consent.StopStoring(answer.Kind);
            throw;
        }

        ConsentChangeResult result;
        try
        {
            result = await consent.WithdrawAsync(answer.Kind, answer.Surface, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The answer is written before anything is deleted, so the state says which of the two failed.
            logger.LogWarning("A withdrawal did not finish ({ExceptionType})", ex.GetType().Name);
            throw consent.StateOf(answer.Kind) == ConsentState.Withdrawn
                ? ConsentAnswerRules.NotFinished(answer.Kind)
                : ConsentAnswerRules.WithdrawalNotSaved(answer.Kind, consent.RecordProblem());
        }

        if (result == ConsentChangeResult.FileNotRestricted)
        {
            throw ConsentAnswerRules.WithdrawalNotSaved(answer.Kind, consent.RecordProblem());
        }

        ConsentAnswerRules.EnsureDone(result);
        return new ConsentAnswerDto(deleted);
    }

    /// <summary>
    /// What a withdrawal of this kind is about to delete. A count that cannot be known (an unfinished Clear, an unreadable store) is null.
    /// A withdrawal of the names deletes name rows only: no month and no row, and a number of bytes that is not known.
    /// </summary>
    private async Task<ConsentDeletedDto> CountAsync(string kind, CancellationToken cancellationToken)
    {
        var history = kind == ConsentKinds.UsageHistory;
        long? bytes = null;
        SnapshotRead? read = null;
        try
        {
            if ((await store.ReadClearMarkerAsync(cancellationToken)).State == ClearMarkerState.Missing)
            {
                bytes = files.Read().StoreBytes;
                read = await store.ReadAsync(cancellationToken);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The usage history could not be counted before a withdrawal ({ExceptionType})", ex.GetType().Name);
        }

        var rows = read is { Health: SnapshotHealth.Ok } ? read : null;
        return history
            ? new ConsentDeletedDto(
                rows?.Rows.Select(row => (row.Day.Year, row.Day.Month)).Distinct().Count(), rows?.Rows.Count, bytes, rows?.Names.Count)
            : new ConsentDeletedDto(0, 0, null, rows?.Names.Count);
    }
}
