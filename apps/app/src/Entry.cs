using System;
using System.IO;

namespace SessionInsights.App;

// What Main does, with the effects injected so the tests can see that a refused verb touches nothing.
internal static class Entry
{
    public static int Run(string[] args, TextWriter output, Func<int> start)
    {
        switch (Verbs.Parse(args))
        {
            case VerbKind.ListVerbs:
                foreach (var verb in Verbs.Supported)
                {
                    output.Write(verb);
                    output.Write('\n');
                }

                return Verbs.Done;
            case VerbKind.Start:
                return start();
            default:
                return Verbs.RefusedExitCode;
        }
    }
}
