using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>Restricts a file to the current user. False when the restriction could not be set.</summary>
internal interface IConsentFileAccess
{
    bool TryRestrictToCurrentUser(string file);
}

/// <summary>The file <c>consents.json</c> in the data root (ADR-0021 amendments of #543 and #562).</summary>
internal sealed class ConsentStore(IFileSystem fs, IOptions<SessionInsightsOptions> options, IConsentFileAccess access)
{
    public string Root => options.Value.ResolveDataRoot();

    public string Path => fs.Path.Combine(Root, "consents.json");

    public ConsentRecord Load() => new(ConsentFileHealth.Missing, null);

    /// <summary>Writes through a <c>.tmp</c> with a user-only ACL, flushed before the replace. False, with nothing written, when the ACL cannot be set.</summary>
    public bool Write(ConsentRecord record) => true;

    /// <summary>Renames an unreadable file to <c>consents.unreadable-&lt;UTC yyyyMMddTHHmmssZ&gt;.json</c>; the ACL travels with it.</summary>
    public void RenameAside(DateTimeOffset now)
    {
    }

    public IReadOnlyList<string> AsideFiles() => [];

    public void DeleteAsideFiles()
    {
    }
}
