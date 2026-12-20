using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace SessionInsights.StatusLine;

// The file operations of the atomic write, behind a seam so a test can record and fail them.
internal interface IAllowanceFiles
{
    void CreateDirectory(string path);

    void WriteAllText(string path, string text);

    bool Exists(string path);

    void Replace(string source, string destination);

    void Move(string source, string destination);

    void Delete(string path);
}

internal static class AllowanceFile
{
    internal const string Name = "claude-allowance.json";

    // True when the file was written. The text goes to <file>.<pid>.tmp first, then replaces the file (or moves into place
    // when there is none), so a reader never sees half a file. A failure deletes this run's temporary file.
    internal static bool Write(string dataRoot, string json, int processId, IAllowanceFiles files)
    {
        var path = Path.Combine(dataRoot, Name);
        var temporary = path + "." + processId.ToString(CultureInfo.InvariantCulture) + ".tmp";
        try
        {
            files.CreateDirectory(dataRoot);
            files.WriteAllText(temporary, json);
            if (files.Exists(path))
            {
                files.Replace(temporary, path);
            }
            else
            {
                files.Move(temporary, path);
            }

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            try
            {
                files.Delete(temporary);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                // Nothing more can be done; the next run writes its own temporary file.
            }

            return false;
        }
    }
}

// The real files.
internal sealed class DiskAllowanceFiles : IAllowanceFiles
{
    private static readonly UTF8Encoding WithoutByteOrderMark = new(false);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void WriteAllText(string path, string text) => File.WriteAllText(path, text, WithoutByteOrderMark);

    public bool Exists(string path) => File.Exists(path);

    public void Replace(string source, string destination) => File.Replace(source, destination, null);

    public void Move(string source, string destination) => File.Move(source, destination);

    public void Delete(string path) => File.Delete(path);
}
