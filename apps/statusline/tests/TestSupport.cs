using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SessionInsights.StatusLine.Tests;

// An in-memory file system that records every operation, and can fail one. No test touches a real folder.
internal sealed class RecordingFiles : IAllowanceFiles
{
    public Dictionary<string, string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Operations { get; } = [];

    public string? FailOn { get; set; }

    public void CreateDirectory(string path) => Do("CreateDirectory " + path);

    public void WriteAllText(string path, string text)
    {
        Do("WriteAllText " + path);
        Files[path] = text;
    }

    public bool Exists(string path) => Files.ContainsKey(path);

    public void Replace(string source, string destination)
    {
        Do("Replace " + source + " -> " + destination);
        Files[destination] = Files[source];
        Files.Remove(source);
    }

    public void Move(string source, string destination)
    {
        Do("Move " + source + " -> " + destination);
        Files[destination] = Files[source];
        Files.Remove(source);
    }

    public void Delete(string path)
    {
        Operations.Add("Delete " + path);
        Files.Remove(path);
    }

    private void Do(string operation)
    {
        Operations.Add(operation);
        if (FailOn is not null && operation.StartsWith(FailOn, StringComparison.Ordinal))
        {
            throw new IOException("Injected failure on " + operation);
        }
    }
}

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

// A stdin that fails the test when anything reads it.
internal sealed class UnreadableStream : Stream
{
    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new InvalidOperationException("stdin was read");

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

// Spaces without end (up to a length), counting what was read.
internal sealed class CountingStream(long length) : Stream
{
    public long BytesRead { get; private set; }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => length;

    public override long Position
    {
        get => BytesRead;
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var take = (int)Math.Min(count, length - BytesRead);
        Array.Fill(buffer, (byte)' ', offset, take);
        BytesRead += take;
        return take;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

internal static class Hook
{
    internal const string DataRoot = @"C:\made-up\SessionInsights";
    internal const string Variable = "SessionInsights__DataRoot";

    internal static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    internal static string AllowancePath => Path.Combine(DataRoot, AllowanceFile.Name);

    internal static (int ExitCode, RecordingFiles Files) Run(byte[] input, params string[] args)
    {
        var files = new RecordingFiles();
        var exitCode = HookHost.Run(
            args,
            new MemoryStream(input),
            name => name == Variable ? DataRoot : null,
            () => throw new InvalidOperationException("The local application data folder was read."),
            new FixedClock(Now),
            files,
            4242);
        return (exitCode, files);
    }

    internal static (int ExitCode, RecordingFiles Files) Run(string input, params string[] args) =>
        Run(new UTF8Encoding(false).GetBytes(input), args);
}
