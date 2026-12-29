using System;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// Deletes the shared salt when no insights kind has consent and no insights data is left (ADR-0021, amendment of #619; issue #627),
/// and the temp files that a crashed salt creation left. The caller holds no kind lock: all three are taken here, and only when
/// there is something that may go, so a user with nothing gets no lock file.
/// </summary>
internal sealed class InsightsSaltRemoval(
    IFileSystem fs, string root, IConsentGate gate, ConsentStore record, InsightsLocks locks, ILogger logger)
{
    private static readonly string[] Kinds =
        [InsightsConsentKinds.PromptRecords, InsightsConsentKinds.BuildTestOutcomes, InsightsConsentKinds.EffortRatings];

    private string Folder => fs.Path.Combine(root, OwnInsightsFiles.SaltFolderName);

    private string SaltPath => fs.Path.Combine(Folder, OwnInsightsFiles.SaltFileName);

    /// <summary>A failure is logged and leaves the salt; the next start tries again.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (InsightsFiles.OwnSaltTemps(fs, Folder).Any() || (HoldsSalt() && MayGo()))
            {
                await locks.AllAsync(Remove, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The insights salt could not be removed ({ExceptionType})", ex.GetType().Name);
        }
    }

    private bool Remove()
    {
        var deleted = InsightsFiles.DeleteSaltTemps(fs, logger, Folder);

        // Again, under the locks: a kind may have been given, or data written, since the look.
        if (HoldsSalt() && MayGo())
        {
            fs.File.Delete(SaltPath);
            deleted = true;
        }

        // Only after a delete of ours: an empty folder that was not emptied here may be somebody else's.
        if (deleted && fs.Directory.Exists(Folder) && !fs.Directory.EnumerateFileSystemEntries(Folder).Any())
        {
            fs.Directory.Delete(Folder);
        }

        return deleted;
    }

    /// <summary>A file under the salt's name that is not provably somebody else's, readable or not.</summary>
    private bool HoldsSalt() => fs.File.Exists(SaltPath) && !InsightsFiles.IsForeign(fs, SaltPath, OwnInsightsFiles.Salt);

    /// <summary>
    /// No data, and no consent by the stored answers and by the gate. While the consent record cannot be read it is unknown whether
    /// a kind has consent, so the salt stays.
    /// </summary>
    private bool MayGo()
    {
        if (InsightsFiles.HoldsInsightsData(fs, root))
        {
            return false;
        }

        var consents = record.Load();
        return consents.Health != ConsentFileHealth.Unreadable
            && !Kinds.Any(kind => KindWithdrawal.Of(consents, kind, null).HasConsent)
            && !Kinds.Any(gate.IsGiven);
    }
}
