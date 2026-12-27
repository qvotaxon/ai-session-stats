using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Security;

public interface IApiTokenProvider
{
    string Token { get; }

    bool IsValid(string? candidate);
}

/// <summary>
/// Generates a random token on first run and stores it in DataRoot\token with a user-only ACL.
/// A token issued before this release is replaced once; the file DataRoot\token.v2 records that.
/// Uses the real file system on purpose: the ACL cannot be faked.
/// </summary>
internal sealed class ApiTokenProvider : IApiTokenProvider
{
    private readonly byte[] tokenBytes;
    private readonly ILogger<ApiTokenProvider> logger;

    public ApiTokenProvider(IOptions<SessionInsightsOptions> options, ILogger<ApiTokenProvider> logger)
    {
        this.logger = logger;
        var path = Path.Combine(options.Value.ResolveDataRoot(), "token");
        try
        {
            Token = LoadOrCreate(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The framework logs a startup exception as it is, and a file exception names the full path (ADR-0021 item 7):
            // no message of the original and no inner exception.
            throw new InvalidOperationException(
                $"The access token file 'token' in the data folder could not be read or created ({ex.GetType().Name}, 0x{ex.HResult:X8}). " +
                "Close any program that holds the file, check that it is not read-only and that no folder has its name, " +
                "and check that your account may write to the data folder.");
        }

        tokenBytes = Encoding.UTF8.GetBytes(Token);
    }

    public string Token { get; }

    public bool IsValid(string? candidate)
    {
        if (string.IsNullOrEmpty(candidate))
        {
            return false;
        }

        var bytes = Encoding.UTF8.GetBytes(candidate);
        return bytes.Length == tokenBytes.Length && CryptographicOperations.FixedTimeEquals(bytes, tokenBytes);
    }

    private string LoadOrCreate(string path)
    {
        // A token issued before this release has no marker next to it and is replaced once.
        var markerPath = path + ".v2";
        if (File.Exists(path) && File.Exists(markerPath))
        {
            var existing = File.ReadAllText(path).Trim();
            if (existing.Length >= 32)
            {
                return existing;
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

        if (OperatingSystem.IsWindows())
        {
            var security = new FileSecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl, AccessControlType.Allow));
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            using var stream = FileSystemAclExtensions.Create(new FileInfo(path), FileMode.CreateNew, FileSystemRights.FullControl, FileShare.None, 4096, FileOptions.None, security);
            stream.Write(Encoding.UTF8.GetBytes(token));
        }
        else
        {
            File.WriteAllText(path, token);
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        WriteMarker(markerPath);
        return token;
    }

    // Written after the token. A failure leaves the marker missing, so the token is replaced once more on the next start.
    private void WriteMarker(string markerPath)
    {
        try
        {
            File.WriteAllBytes(markerPath, []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not write the API token marker file ({ExceptionType}); the token is replaced again on the next start", ex.GetType().Name);
        }
    }
}
