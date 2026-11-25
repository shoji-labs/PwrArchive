namespace PwrArchive.Tests;

/// <summary>
/// The bare gzip as a one-member container: the member takes its name from
/// the header where the compressor stored one (RFC 1952 2.3.1) and from the
/// file otherwise, and its size from the trailer's ISIZE.
/// </summary>
public sealed class GzipSingleFileTests : IDisposable
{
    private readonly ArchiveFixture _fx = new();

    [Fact]
    public void The_headers_fname_names_the_member()
    {
        string gzPath = _fx.CreateGzWithFname("letter.gz", "original.txt", _fx.ReadmeBytes);
        using IArchiveContainer container = ArchiveProbe.Open(gzPath);

        RawMember member = Assert.Single(container.Scan());
        Assert.Equal("original.txt", member.EntryName);
    }

    [Fact]
    public void A_fname_carrying_a_path_yields_its_last_segment()
    {
        // FNAME should be a base name, but compressors have shipped paths in it.
        string gzPath = _fx.CreateGzWithFname("letter.gz", "src/deep/orig.txt", _fx.ReadmeBytes);
        using IArchiveContainer container = ArchiveProbe.Open(gzPath);

        RawMember member = Assert.Single(container.Scan());
        Assert.Equal("orig.txt", member.EntryName);
    }

    [Fact]
    public void Without_a_fname_the_file_names_the_member()
    {
        // GZipStream never writes an FNAME, so this exercises the fallback:
        // readme.gz means a member named readme.
        string gzPath = _fx.CreateGz("readme.gz", _fx.ReadmeBytes);
        using IArchiveContainer container = ArchiveProbe.Open(gzPath);

        RawMember member = Assert.Single(container.Scan());
        Assert.Equal("readme", member.EntryName);
    }

    [Fact]
    public void The_trailer_reports_the_original_size()
    {
        string gzPath = _fx.CreateGz("readme.gz", _fx.ReadmeBytes);
        using IArchiveContainer container = ArchiveProbe.Open(gzPath);

        RawMember member = Assert.Single(container.Scan());
        Assert.Equal(_fx.ReadmeBytes.LongLength, member.Length);
    }

    [Fact]
    public void The_member_stream_is_the_decompressed_bytes()
    {
        string gzPath = _fx.CreateGz("tool.gz", _fx.BinaryBytes);
        using IArchiveContainer container = ArchiveProbe.Open(gzPath);
        var index = ArchiveIndex.Build(container, DateTime.UnixEpoch);
        Assert.True(index.TryGet("tool", out ArchiveMember? member));

        using Stream stream = container.OpenMember(member!);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        Assert.Equal(_fx.BinaryBytes, copy.ToArray());
    }

    public void Dispose() => _fx.Dispose();
}
