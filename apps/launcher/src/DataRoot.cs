using System;

namespace SessionInsights.Open;

internal static class DataRoot
{
    public const string EnvironmentVariable = "SessionInsights__DataRoot";

    // The token file: the data root the environment names, else <local app data>\SessionInsights, then "token".
    public static string TokenPath(Func<string, string?> getEnvironmentVariable, string localAppData) =>
        throw new NotImplementedException();

    // The trimmed token when it is 43 characters of A-Z, a-z, 0-9, '_' and '-'; otherwise null.
    public static string? ValidToken(string? fileText) => throw new NotImplementedException();
}
