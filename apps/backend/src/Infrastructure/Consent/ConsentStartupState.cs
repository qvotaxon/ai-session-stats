namespace SessionInsights.Infrastructure.Consent;

/// <summary>
/// Whether the start-up invariant of the consent layer ran to the end (ADR-0008, "Durable writes, pauses and the start order").
/// The usage history writer runs no pass until it has: a start-up that failed and returned normally must not let the writer write
/// next to data that start-up had still to recover or delete.
/// </summary>
internal sealed class ConsentStartupState
{
    private volatile bool finished;

    public bool Finished => finished;

    public void MarkFinished() => finished = true;
}
