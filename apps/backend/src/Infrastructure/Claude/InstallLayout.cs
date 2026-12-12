using System;
using System.IO.Abstractions;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Claude;

public sealed class InstallLayout : IInstallLayout
{
    public InstallLayout(IFileSystem fs, IOptions<SessionInsightsOptions> options, string baseDirectory)
    {
        AppPath = Trim(fs, fs.Path.GetFullPath(baseDirectory));
        var dataRoot = Trim(fs, fs.Path.GetFullPath(options.Value.ResolveDataRoot()));
        IsInstalled = string.Equals(AppPath, fs.Path.Combine(dataRoot, "app"), StringComparison.OrdinalIgnoreCase);
        ToolsPath = fs.Path.Combine(dataRoot, "tools");
    }

    public bool IsInstalled { get; }

    public string AppPath { get; }

    public string ToolsPath { get; }

    private static string Trim(IFileSystem fs, string path) =>
        path.TrimEnd(fs.Path.DirectorySeparatorChar, fs.Path.AltDirectorySeparatorChar);
}
