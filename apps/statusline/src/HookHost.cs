using System;
using System.IO;

namespace SessionInsights.StatusLine;

// Connects the rules to the real process facts, which the tests replace: stdin, the environment, the clock, the files.
// Returns the exit code: 0 written, 1 refused or failed, 2 an argument was given. It prints nothing on any path.
internal static class HookHost
{
    internal const string DataRootVariable = "SessionInsights__DataRoot";

    internal static int Run(
        string[] args,
        Stream standardInput,
        Func<string, string?> environment,
        Func<string> localApplicationData,
        TimeProvider clock,
        IAllowanceFiles files,
        int processId)
    {
        if (args.Length > 0)
        {
            return 2;
        }

        try
        {
            var input = ReadCapped(standardInput);
            if (input is null)
            {
                return 1;
            }

            var json = AllowanceInput.ToSnapshotJson(input, clock.GetUtcNow());
            if (json is null)
            {
                return 1;
            }

            var dataRoot = DataRootRule.Resolve(environment(DataRootVariable), localApplicationData);
            return AllowanceFile.Write(dataRoot, json, processId, files) ? 0 : 1;
        }
        catch (Exception)
        {
            return 1;
        }
    }

    // All of stdin up to the cap; null when there is more.
    private static byte[]? ReadCapped(Stream standardInput)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = standardInput.Read(chunk, 0, chunk.Length)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > AllowanceInput.MaxBytes)
            {
                return null;
            }
        }

        return buffer.ToArray();
    }
}
