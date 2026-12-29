using System;
using System.Globalization;
using System.Linq;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// Where the withdrawal of one insights kind stands (ADR-0021, amendment of #619; issue #627). Pure: the consent record and the time
/// in the kind's withdrawal record in, the answers out. A missing or unreadable consent record holds no withdrawal and no consent.
/// </summary>
/// <param name="WithdrawnAt">The time of the latest <c>withdraw</c>, or null when there is none.</param>
/// <param name="Pending">That withdrawal is not the one in the withdrawal record: its delete is not complete.</param>
/// <param name="HasConsent">The latest answer that is not a <c>decline</c> is a <c>give</c>.</param>
internal sealed record KindWithdrawal(DateTimeOffset? WithdrawnAt, bool Pending, bool HasConsent)
{
    /// <summary>There is a <c>withdraw</c> and no <c>give</c> stands after it, by its place in the list and not by its time.</summary>
    public bool Withdrawn => WithdrawnAt is not null && !HasConsent;

    /// <summary>A <c>give</c> stands after the latest <c>withdraw</c>.</summary>
    public bool GiveFollows => WithdrawnAt is not null && HasConsent;

    /// <summary>A time as the answers are written: UTC, to the millisecond.</summary>
    public static string Text(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /// <param name="completed">The time in the withdrawal record, or null when there is no readable record.</param>
    public static KindWithdrawal Of(ConsentRecord record, string kind, DateTimeOffset? completed)
    {
        // An unreadable record has an empty document, so it gives no answers, like a missing one.
        var answers = record.Answers(kind);
        var hasConsent = answers.LastOrDefault(a => a.Action != ConsentAction.Decline)?.Action == ConsentAction.Give;
        var withdrawnAt = ConsentRules.WithdrawnAt(answers);

        // Equality and never "later than": a clock set back must not keep data after a withdrawal. As text, so that a time with
        // more digits than the record holds cannot keep a kind pending for ever.
        var pending = withdrawnAt is { } at && (completed is not { } done || Text(done) != Text(at));
        return new(withdrawnAt, pending, hasConsent);
    }
}
