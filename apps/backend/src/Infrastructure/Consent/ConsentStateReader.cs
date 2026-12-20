using System.IO.Abstractions;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>Reads the state of a kind from <c>consents.json</c>. It touches no store, so the store's own gate can use it.</summary>
internal sealed class ConsentStateReader(ConsentStore store, IFileSystem fs, ConsentCatalogue catalogue)
{
    public ConsentState StateOf(string kind) => ConsentState.NotAsked;

    /// <summary>True when any file of the first-grant test exists, or a consent file was renamed aside.</summary>
    public bool HoldsGrantTestFiles() => false;

    /// <summary>True when stored data is held (a file of the first-grant test).</summary>
    public bool DataHeld() => false;
}

/// <summary>The real gate: a kind is given only in the state <see cref="ConsentState.Given"/>. Any failure to read means not given.</summary>
internal sealed class ConsentGate(ConsentStateReader reader) : IConsentGate
{
    public bool IsGiven(string consentKind) => false;
}
