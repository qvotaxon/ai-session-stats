using System.Collections.Generic;
using System.Linq;

namespace SessionInsights.Application.Insights;

/// <summary>
/// The stable names of the four consent kinds for AI analysis and data sources (ADR-0021, amendment of #872). A kind without a text in
/// the consent catalogue cannot be given. A caller asks the consent gate before it reads a transcript or scans a folder for one of
/// these, not only before the AI call: the gate answers a question and cannot stop a read that has already happened.
/// </summary>
public static class AnalysisConsentKinds
{
    public const string AiPromptAnalysis = "ai-prompt-analysis";

    public const string BuildFolderSizes = "build-folder-sizes";

    public const string RepositorySetup = "repository-setup";

    public const string GitHistory = "git-history";

    public static IReadOnlyList<string> All { get; } = [AiPromptAnalysis, BuildFolderSizes, RepositorySetup, GitHistory];

    public static bool Contains(string kind) => All.Contains(kind);
}
