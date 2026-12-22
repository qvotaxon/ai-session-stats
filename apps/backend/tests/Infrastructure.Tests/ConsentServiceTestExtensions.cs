using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>
/// The shapes the service had before it took the shown text: they pass the text the catalogue calls current, shown in the default folder
/// on the prompt. The tests that do not care which text was shown keep these calls.
/// </summary>
internal static class ConsentServiceTestExtensions
{
    public static ConsentShown CurrentText(this ConsentService service, string kind, ConsentSurface surface = ConsentSurface.Prompt) =>
        new(service.Catalogue.CurrentVersion(kind), service.Catalogue.CurrentRevision(kind), ConsentTextVariant.DefaultFolder, ConsentTextForm.Normal, surface);

    public static Task<ConsentChangeResult> GiveAsync(this ConsentService service, string kind, CancellationToken ct) =>
        service.GiveAsync(kind, service.CurrentText(kind), ct);

    public static Task<ConsentChangeResult> DeclineAsync(this ConsentService service, string kind, CancellationToken ct) =>
        service.DeclineAsync(kind, service.CurrentText(kind), ct);

    public static Task<ConsentChangeResult> WithdrawAsync(this ConsentService service, string kind, CancellationToken ct) =>
        service.WithdrawAsync(kind, ConsentSurface.Prompt, ct);
}
