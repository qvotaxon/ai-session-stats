using System;
using System.IO;

namespace SessionInsights.Desktop;

public static class DataRoot
{
    public const string EnvironmentVariable = "SessionInsights__DataRoot";

    private const int TokenLength = 43;

    // The token file: the data root the environment names, else <local app data>\SessionInsights, then "token".
    public static string TokenPath(Func<string, string?> getEnvironmentVariable, string localAppData)
    {
        var root = getEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrEmpty(root))
        {
            root = Path.Combine(localAppData, "SessionInsights");
        }

        return Path.Combine(root, "token");
    }

    // The trimmed token when it is 43 characters of A-Z, a-z, 0-9, '_' and '-'; otherwise null.
    public static string? ValidToken(string? fileText)
    {
        var token = fileText?.Trim();
        if (token is null || token.Length != TokenLength)
        {
            return null;
        }

        foreach (var character in token)
        {
            if (!(character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-'))
            {
                return null;
            }
        }

        return token;
    }
}
