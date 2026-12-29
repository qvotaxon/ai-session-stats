using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using SessionInsights.Infrastructure.Insights;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>The byte rules of the probe, on built files. <see cref="DatabaseVersionProbeSqliteTests"/> compares it with SQLite itself.</summary>
public sealed class DatabaseVersionProbeTests
{
    private const int Highest = 1;
    private const uint LittleEndianMagic = 0x377f0682;
    private const uint BigEndianMagic = 0x377f0683;

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void Classify_MainFileOnly_ComparesItsVersionWithTheHighest(int version, bool newer) =>
        Classify(Page(version), wal: null)
            .ShouldBe(new DatabaseProbe(newer ? DatabaseState.Newer : DatabaseState.Current, version));

    [Fact]
    public void Classify_ZeroLengthMainFile_IsEmptyWhateverTheWalHolds() =>
        Classify([], Wal(LittleEndianMagic, 4096, Frame(1, 2, Page(99)))).ShouldBe(new DatabaseProbe(DatabaseState.Empty));

    [Theory]
    [InlineData(LittleEndianMagic, 512)]
    [InlineData(LittleEndianMagic, 4096)]
    [InlineData(BigEndianMagic, 4096)]
    [InlineData(BigEndianMagic, 65536)]
    public void Classify_CommittedPageOneInTheWal_WinsOverTheMainFile(uint magic, int pageSize) =>
        Classify(Page(1, pageSize), Wal(magic, pageSize, Frame(1, 1, Page(99, pageSize))))
            .ShouldBe(new DatabaseProbe(DatabaseState.Newer, 99));

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Classify_Mark_IsReadFromThePageThatGaveTheVersion(bool markInMain, bool markInWal)
    {
        var main = Page(1);
        var frame = Page(1);
        BinaryPrimitives.WriteInt32BigEndian((markInMain ? main : frame).AsSpan(68), OwnInsightsFiles.DatabaseApplicationId);

        Classify(main, wal: null).HasOwnMark.ShouldBe(markInMain);
        Classify(main, Wal(LittleEndianMagic, 4096, Frame(1, 1, frame))).HasOwnMark.ShouldBe(markInWal);
    }

    [Fact]
    public void Classify_PageOneBeforeTheCommitFrame_Counts() =>
        Classify(Page(1), Wal(LittleEndianMagic, 4096, Frame(1, 0, Page(99)), Frame(2, 2, new byte[4096]))).Version.ShouldBe(99);

    [Fact]
    public void Classify_PageOneAfterTheLastCommit_DoesNotCount() =>
        Classify(Page(1), Wal(LittleEndianMagic, 4096, Frame(1, 1, Page(1)), Frame(1, 0, Page(99))))
            .ShouldBe(new DatabaseProbe(DatabaseState.Current, 1));

    [Theory]
    [InlineData(0)] // magic
    [InlineData(8)] // page size
    [InlineData(16)] // salt
    [InlineData(24)] // header checksum
    public void Classify_BadWalHeader_IsIgnored(int offset) =>
        Classify(Page(1), Flip(Wal(LittleEndianMagic, 4096, Frame(1, 1, Page(99))), offset)).Version.ShouldBe(1);

    [Theory]
    [InlineData(32 + 8)] // frame salt
    [InlineData(32 + 16)] // frame checksum
    [InlineData(32 + 24 + 200)] // page content
    public void Classify_FrameThatFails_StopsTheWalk(int offset) =>
        Classify(Page(1), Flip(Wal(LittleEndianMagic, 4096, Frame(1, 1, Page(99))), offset)).Version.ShouldBe(1);

    [Fact]
    public void Classify_FrameForPageZero_StopsTheWalk() =>
        Classify(Page(1), Wal(LittleEndianMagic, 4096, Frame(0, 1, Page(5)), Frame(1, 1, Page(99)))).Version.ShouldBe(1);

    [Fact]
    public void Classify_WalWithoutACommitFrame_GivesNothing() =>
        Classify(Page(1), Wal(LittleEndianMagic, 4096, Frame(1, 0, Page(99)))).Version.ShouldBe(1);

    [Theory]
    [InlineData(1000)]
    [InlineData(256)]
    [InlineData(131072)]
    public void Classify_WalPageSizeThatIsNoValidPageSize_IsIgnored(int pageSize) =>
        Classify(Page(1), Wal(LittleEndianMagic, pageSize, Frame(1, 1, Page(99, pageSize)))).Version.ShouldBe(1);

    [Fact]
    public void Classify_MainFileWithAnInvalidPageSize_HasNoValidPageOne() =>
        Classify(Page(1, 1000), wal: null).ShouldBe(new DatabaseProbe(DatabaseState.Corrupt));

    [Fact]
    public void Classify_CommittedPageOneWithoutTheSqliteHeader_FallsBackToTheMainFile() =>
        Classify(Page(1), Wal(LittleEndianMagic, 4096, Frame(1, 1, new byte[4096])))
            .ShouldBe(new DatabaseProbe(DatabaseState.Current, 1));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Classify_NoValidPageOneInEitherPlace_IsCorrupt(bool withWalOfAnotherPage)
    {
        var wal = withWalOfAnotherPage ? Wal(LittleEndianMagic, 4096, Frame(2, 2, new byte[4096])) : Garbage(5000);

        Classify(Garbage(4096), wal).ShouldBe(new DatabaseProbe(DatabaseState.Corrupt));
    }

    [Fact]
    public void Classify_MainFileShorterThanTheHeader_IsCorrupt() =>
        Classify(Page(1)[..99], wal: null).State.ShouldBe(DatabaseState.Corrupt);

    private static DatabaseProbe Classify(byte[] main, byte[]? wal)
    {
        using var mainStream = new MemoryStream(main);
        using var walStream = wal is null ? null : new MemoryStream(wal);
        return DatabaseVersionProbe.Classify(mainStream, walStream, Highest);
    }

    private static byte[] Page(int version, int pageSize = 4096)
    {
        var page = new byte[pageSize];
        "SQLite format 3\0"u8.CopyTo(page);
        BinaryPrimitives.WriteUInt16BigEndian(page.AsSpan(16), pageSize == 65536 ? (ushort)1 : (ushort)pageSize);
        BinaryPrimitives.WriteInt32BigEndian(page.AsSpan(60), version);
        return page;
    }

    private static byte[] Garbage(int length) => Enumerable.Range(0, length).Select(i => (byte)((i * 7) + 3)).ToArray();

    private static byte[] Flip(byte[] bytes, int offset)
    {
        bytes[offset] ^= 0xFF;
        return bytes;
    }

    private static (uint Page, uint Commit, byte[] Content) Frame(uint page, uint commit, byte[] content) => (page, commit, content);

    private static byte[] Wal(uint magic, int pageSize, params (uint Page, uint Commit, byte[] Content)[] frames)
    {
        var bigEndian = magic == BigEndianMagic;
        var header = new byte[32];
        BinaryPrimitives.WriteUInt32BigEndian(header, magic);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), 3007000);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(8), (uint)pageSize);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16), 0x01020304);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(20), 0x05060708);
        uint first = 0, second = 0;
        Sum(header.AsSpan(0, 24));
        WriteSum(header.AsSpan(24));

        using var wal = new MemoryStream();
        wal.Write(header);
        foreach (var (page, commit, content) in frames)
        {
            var frame = new byte[24];
            BinaryPrimitives.WriteUInt32BigEndian(frame, page);
            BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(4), commit);
            header.AsSpan(16, 8).CopyTo(frame.AsSpan(8));
            Sum(frame.AsSpan(0, 8));
            Sum(content);
            WriteSum(frame.AsSpan(16));
            wal.Write(frame);
            wal.Write(content);
        }

        return wal.ToArray();

        void Sum(ReadOnlySpan<byte> data)
        {
            for (var i = 0; i + 8 <= data.Length; i += 8)
            {
                first += Word(data[i..]) + second;
                second += Word(data[(i + 4)..]) + first;
            }
        }

        uint Word(ReadOnlySpan<byte> data) =>
            bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(data) : BinaryPrimitives.ReadUInt32LittleEndian(data);

        void WriteSum(Span<byte> target)
        {
            BinaryPrimitives.WriteUInt32BigEndian(target, first);
            BinaryPrimitives.WriteUInt32BigEndian(target[4..], second);
        }
    }
}
