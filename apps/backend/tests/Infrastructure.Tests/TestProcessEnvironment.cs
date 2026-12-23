using System;
using SessionInsights.Testing;
using Xunit;

[assembly: AssemblyFixture(typeof(InheritedFolderVariablesCleared))]

namespace SessionInsights.Testing
{
    /// <summary>
    /// Clears CLAUDE_CONFIG_DIR and COPILOT_HOME for the test process before any test runs, and puts them back when all tests are done.
    /// The start check reads both variables (issue #658), so without this every test that runs the check or builds a host would depend
    /// on the machine it runs on. It is not a switch that skips the check: the check runs in full, only the machine's input is removed,
    /// and production code has no such path. A test that needs a variable sets it itself and restores it to this cleared state.
    /// </summary>
    public sealed class InheritedFolderVariablesCleared : IDisposable
    {
        private const string Claude = "CLAUDE_CONFIG_DIR";
        private const string Copilot = "COPILOT_HOME";
        private readonly string? claude = Environment.GetEnvironmentVariable(Claude);
        private readonly string? copilot = Environment.GetEnvironmentVariable(Copilot);

        public InheritedFolderVariablesCleared()
        {
            Environment.SetEnvironmentVariable(Claude, null);
            Environment.SetEnvironmentVariable(Copilot, null);
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable(Claude, claude);
            Environment.SetEnvironmentVariable(Copilot, copilot);
        }
    }
}
