namespace SessionInsights.Application.AiCalls;

/// <summary>
/// What an AI call is for (ADR-0033). One type per purpose, passed to the gate as a type argument, so that a reflection test can pin
/// each purpose to its one caller.
/// </summary>
public interface IAiCallPurpose
{
    static abstract string Name { get; }

    /// <summary>The consent kind the call needs, or null when it needs none and no consent file is read for it.</summary>
    static abstract string? RequiredConsent { get; }
}
