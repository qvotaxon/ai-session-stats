using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Abstractions;
using System.Numerics;

namespace SessionInsights.Infrastructure.Insights;

internal enum DatabaseState
{
    Empty,
    Current,
    Newer,
    Corrupt,
    Unreadable,
}

/// <summary>
/// What the probe read. <paramref name="Version"/> is <c>user_version</c> and is 0 unless a page 1 gave one.
/// <paramref name="HasOwnMark"/> says whether that same page 1 holds our <c>application_id</c>; it never changes the state.
/// </summary>
internal sealed record DatabaseProbe(DatabaseState State, int Version = 0, string? ErrorType = null, bool HasOwnMark = false);

/// <summary>
/// Tells which version a SQLite database is from the bytes of the file and its <c>-wal</c>, without a SQLite open (ADR-0021, amendment
/// of #619). A missing or zero-length main file is an empty database, whatever its <c>-wal</c> holds. Otherwise page 1 comes from the
/// last committed frame of a valid <c>-wal</c>, else from the main file. <c>-shm</c> is not read. A caller holds the lock of the kind
/// and has cleared the connection pools.
/// </summary>
internal static class DatabaseVersionProbe
{
    /// <summary>The bytes of page 1 that <see cref="ReadHeader"/> needs: up to and including <c>application_id</c>.</summary>
    public const int MarkedHeaderLength = 72;

    private const int DatabaseHeaderLength = 100;
    private const int WalHeaderLength = 32;
    private const int FrameHeaderLength = 24;

    // The lowest bit of the magic says which byte order the checksums read their words in: set is big-endian.
    private const uint WalMagic = 0x377f0682;

    public static DatabaseProbe Probe(IFileSystem fs, string path, int highestVersion)
    {
        try
        {
            using var main = OpenRead(fs, path);
            if (main is null || main.Length == 0)
            {
                return new(DatabaseState.Empty);
            }

            using var wal = OpenRead(fs, path + OwnInsightsFiles.WalSuffix);
            return Classify(main, wal, highestVersion);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(DatabaseState.Unreadable, ErrorType: e.GetType().Name);
        }
    }

    /// <summary>True when the last committed page 1 of <paramref name="wal"/> holds our <c>application_id</c>.</summary>
    public static bool WalHasOwnMark(Stream wal) => CommittedPage(wal) is { Marked: true };

    public static DatabaseProbe Classify(Stream main, Stream? wal, int highestVersion)
    {
        if (main.Length == 0)
        {
            return new(DatabaseState.Empty);
        }

        var page = (wal is null ? null : CommittedPage(wal)) ?? MainPage(main);
        return page is { } p
            ? new(p.Version > highestVersion ? DatabaseState.Newer : DatabaseState.Current, p.Version, HasOwnMark: p.Marked)
            : new(DatabaseState.Corrupt);
    }

    private static FileSystemStream? OpenRead(IFileSystem fs, string path)
    {
        try
        {
            return fs.File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static (int Version, bool Marked)? MainPage(Stream main)
    {
        Span<byte> header = stackalloc byte[DatabaseHeaderLength];
        return Fill(main, header) ? ReadHeader(header) : null;
    }

    /// <summary>
    /// The version and our mark from the start of page 1, at least <see cref="MarkedHeaderLength"/> bytes, or nothing when it is no
    /// SQLite header.
    /// </summary>
    public static (int Version, bool Marked)? ReadHeader(ReadOnlySpan<byte> page)
    {
        if (!page.StartsWith("SQLite format 3\0"u8))
        {
            return null;
        }

        int pageSize = BinaryPrimitives.ReadUInt16BigEndian(page[16..]);
        return IsPageSize(pageSize == 1 ? 65536 : pageSize)
            ? (BinaryPrimitives.ReadInt32BigEndian(page[60..]),
                BinaryPrimitives.ReadInt32BigEndian(page[68..]) == OwnInsightsFiles.DatabaseApplicationId)
            : null;
    }

    private static bool IsPageSize(long size) => size is >= 512 and <= 65536 && BitOperations.IsPow2(size);

    /// <summary>What the last page 1 of the committed part holds, or nothing. Frames are read one at a time.</summary>
    private static (int Version, bool Marked)? CommittedPage(Stream wal)
    {
        Span<byte> header = stackalloc byte[WalHeaderLength];
        if (!Fill(wal, header))
        {
            return null;
        }

        var magic = BinaryPrimitives.ReadUInt32BigEndian(header);
        long pageSize = BinaryPrimitives.ReadUInt32BigEndian(header[8..]);
        if ((magic & ~1u) != WalMagic || !IsPageSize(pageSize))
        {
            return null;
        }

        var bigEndian = (magic & 1) != 0;
        var sum = Checksum(default, header[..24], bigEndian);
        if (!Matches(sum, header[24..]))
        {
            return null;
        }

        var frame = new byte[FrameHeaderLength + (int)pageSize];
        (int Version, bool Marked)? last = null;
        (int Version, bool Marked)? committed = null;
        while (Fill(wal, frame))
        {
            var page = BinaryPrimitives.ReadUInt32BigEndian(frame);
            if (page == 0 || !frame.AsSpan(8, 8).SequenceEqual(header.Slice(16, 8)))
            {
                break;
            }

            sum = Checksum(sum, frame.AsSpan(0, 8), bigEndian);
            sum = Checksum(sum, frame.AsSpan(FrameHeaderLength), bigEndian);
            if (!Matches(sum, frame.AsSpan(16)))
            {
                break;
            }

            if (page == 1)
            {
                last = ReadHeader(frame.AsSpan(FrameHeaderLength));
            }

            // A commit frame holds the size of the database after the commit; every other frame holds 0.
            if (BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(4)) != 0)
            {
                committed = last;
            }
        }

        return committed;
    }

    private static bool Fill(Stream stream, Span<byte> buffer) =>
        stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false) == buffer.Length;

    private static (uint First, uint Second) Checksum((uint First, uint Second) sum, ReadOnlySpan<byte> data, bool bigEndian)
    {
        var (first, second) = sum;
        for (var i = 0; i < data.Length; i += 8)
        {
            first += Word(data[i..], bigEndian) + second;
            second += Word(data[(i + 4)..], bigEndian) + first;
        }

        return (first, second);
    }

    private static uint Word(ReadOnlySpan<byte> data, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(data) : BinaryPrimitives.ReadUInt32LittleEndian(data);

    private static bool Matches((uint First, uint Second) sum, ReadOnlySpan<byte> stored) =>
        sum.First == BinaryPrimitives.ReadUInt32BigEndian(stored) && sum.Second == BinaryPrimitives.ReadUInt32BigEndian(stored[4..]);
}
