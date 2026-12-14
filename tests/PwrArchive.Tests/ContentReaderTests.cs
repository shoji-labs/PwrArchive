using System.Management.Automation;

namespace PwrArchive.Tests;

/// <summary>
/// The content channel Get-Content rides: lines by default, and the
/// switches the provider publishes (-Raw, -Delimiter, -Encoding,
/// -AsByteStream) honored the way the FileSystem reader honors them.
/// </summary>
public sealed class ContentReaderTests : IDisposable
{
    private const long ReadPlenty = 10;

    private readonly ArchiveFixture _fx = new();
    private readonly string _zipPath;
    private readonly ArchiveMember _readme;

    public ContentReaderTests()
    {
        _zipPath = _fx.CreateZip();
        using IArchiveContainer container = ArchiveProbe.Open(_zipPath);
        var index = ArchiveIndex.Build(container, DateTime.UnixEpoch);
        Assert.True(index.TryGet("readme.md", out ArchiveMember? readme));
        _readme = readme!;
    }

    /// <summary>Byte offset of the last line plus its newline, derived not restated.</summary>
    private static int LastLineWithNewline => ArchiveFixture.SecondLine.Length + 1;

    private ArchiveContentReader Reader(ArchiveContentReaderDynamicParameters? options = null) =>
        new(_zipPath, _readme, options);

    [Fact]
    public void Lines_until_the_end_then_nothing()
    {
        using ArchiveContentReader reader = Reader();
        System.Collections.IList first = reader.Read(ReadPlenty);
        Assert.Equal(2, first.Count);
        Assert.Equal("hello archive", first[0]);
        Assert.Equal(ArchiveFixture.SecondLine, first[1]);
        Assert.Empty(reader.Read(ReadPlenty)); // the end stays empty, it does not restart
    }

    [Fact]
    public void Raw_is_the_whole_text_as_one_piece()
    {
        using ArchiveContentReader reader = Reader(new ArchiveContentReaderDynamicParameters { Raw = (SwitchParameter)true });
        System.Collections.IList pieces = reader.Read(ReadPlenty);
        Assert.Equal(ArchiveFixture.ReadmeText, Assert.Single(pieces));
    }

    [Fact]
    public void Delimiter_pieces_rejoin_to_the_whole()
    {
        using ArchiveContentReader reader = Reader(new ArchiveContentReaderDynamicParameters { Delimiter = " " });
        string joined = string.Concat(reader.Read(ReadPlenty).Cast<object>());
        Assert.Equal(ArchiveFixture.ReadmeText, joined); // every piece keeps its delimiter
    }

    [Fact]
    public void AsByteStream_hands_out_the_undecoded_bytes()
    {
        using ArchiveContentReader reader = Reader(new ArchiveContentReaderDynamicParameters { AsByteStream = (SwitchParameter)true });
        var piece = Assert.Single(reader.Read(ReadPlenty));
        Assert.Equal(_fx.ReadmeBytes, Assert.IsType<byte[]>(piece));
    }

    [Fact]
    public void Raw_with_AsByteStream_is_the_bytes_too_as_for_a_file()
    {
        using ArchiveContentReader reader = Reader(new ArchiveContentReaderDynamicParameters { Raw = (SwitchParameter)true, AsByteStream = (SwitchParameter)true });
        var piece = Assert.Single(reader.Read(ReadPlenty));
        Assert.Equal(_fx.ReadmeBytes, Assert.IsType<byte[]>(piece));
    }

    [Theory]
    [MemberData(nameof(ConflictingSwitches))]
    public void Switches_that_cannot_mean_one_thing_together_are_refused(ArchiveContentReaderDynamicParameters options) =>
        Assert.Throws<ArgumentException>(() => Reader(options).Dispose());

    public static IEnumerable<object[]> ConflictingSwitches() =>
    [
        [new ArchiveContentReaderDynamicParameters { Raw = (SwitchParameter)true, Delimiter = "x" }],
        [new ArchiveContentReaderDynamicParameters { AsByteStream = (SwitchParameter)true, Delimiter = "x" }],
    ];

    [Fact]
    public void Seek_lands_where_the_byte_offset_says()
    {
        using ArchiveContentReader reader = Reader();
        reader.Read(1); // stand past the first line first, then place by offset
        reader.Seek(ArchiveFixture.SecondLineOffset, SeekOrigin.Begin);
        Assert.Equal(ArchiveFixture.SecondLine, Assert.Single(reader.Read(1)));
    }

    [Fact]
    public void Seeking_from_the_end_counts_back_from_the_members_size()
    {
        using ArchiveContentReader reader = Reader();
        reader.Seek(-LastLineWithNewline, SeekOrigin.End);
        Assert.Equal(ArchiveFixture.SecondLine, Assert.Single(reader.Read(1)));
    }

    [Fact]
    public void An_explicit_encoding_decodes_the_member()
    {
        using ArchiveContentReader reader = Reader(new ArchiveContentReaderDynamicParameters { Encoding = "ascii" });
        Assert.Equal("hello archive", Assert.Single(reader.Read(1)));
    }

    public void Dispose() => _fx.Dispose();
}
