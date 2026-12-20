using System.Collections.Generic;

namespace SessionInsights.App;

internal enum VerbKind
{
    Start,
    ListVerbs,
    Refused,
}

// The verbs of SessionInsights.exe and the exit codes. An unknown verb or option is refused by this rule alone, before
// anything else runs: no task is touched, no process is started and no file is written (ADR-0028). Every later slice
// adds its verbs here, and --verbs reports them, so a script can ask before it calls one.
internal static class Verbs
{
    public const int Done = 0;
    public const int Failed = 1;
    public const int RefusedExitCode = 2;

    public const string Start = "start";
    public const string ListOption = "--verbs";

    public static IReadOnlyList<string> Supported { get; } = [Start];

    // No argument is the default verb, start. Names are exact: the case, a second argument or any other option refuses.
    public static VerbKind Parse(string[] args)
    {
        if (args.Length == 0)
        {
            return VerbKind.Start;
        }

        if (args.Length != 1)
        {
            return VerbKind.Refused;
        }

        return args[0] switch
        {
            Start => VerbKind.Start,
            ListOption => VerbKind.ListVerbs,
            _ => VerbKind.Refused,
        };
    }
}
