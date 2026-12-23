using System.Text.RegularExpressions;

namespace SessionInsights.Infrastructure.Common;

/// <summary>The names with a variable part, each a whole name. Digits are <c>[0-9]</c>, never <c>\d</c>, which matches other scripts' digits.</summary>
internal static partial class OwnDataNames
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"^consents\.unreadable-[0-9]{8}T[0-9]{6}Z\.json\z", Options)]
    public static partial Regex ConsentAside();

    [GeneratedRegex(@"^claude-allowance\.json\.[0-9]+\.tmp\z", Options)]
    public static partial Regex ClaudeAllowanceTemp();

    [GeneratedRegex(@"^notifications-state\.[0-9a-f]{32}\.tmp\z", Options)]
    public static partial Regex NotificationStateTemp();

    [GeneratedRegex(@"^[0-9]{4}-(0[1-9]|1[0-2])\.jsonl\z", Options)]
    public static partial Regex Month();

    [GeneratedRegex(@"^v(?<version>[1-9][0-9]{0,8})\.(json|md)\z", Options)]
    public static partial Regex Report();

    [GeneratedRegex(@"^session-insights-[0-9]{8}(_[0-9]{3})?\.log\z", Options)]
    public static partial Regex Log();
}
