using System.IO.Compression;

namespace PwrArchive.Tests;

/// <summary>
/// The magic-byte probe: a file is what its bytes say, not what its
/// extension claims, and what PwrArchive cannot read has to say so.
/// </summary>
public sealed class ProbeTests : IDisposable
{
    private readonly ArchiveFixture _fx = new();

    [Fact]
    public void Zip_is_a_zip_whatever_the_extension()
    {
        string zipPath = _fx.CreateZip("any.dat");
        Assert.Equal(ArchiveKind.Zip, ArchiveProbe.Detect(zipPath));
        Assert.True(ArchiveProbe.IsArchive(zipPath));
    }

    [Fact]
    public void An_empty_zip_is_still_a_zip()
    {
        // PK 05 06: the end-of-central-directory signature, what zip with no
        // entries at all consists of.
        string emptyZip = Path.Join(_fx.Root, "empty.zip");
        using (new ZipArchive(File.Create(emptyZip), ZipArchiveMode.Create))
        {
        }

        Assert.Equal(ArchiveKind.Zip, ArchiveProbe.Detect(emptyZip));
    }

    [Fact]
    public void Plain_tar_is_detected_as_tar()
    {
        string tarPath = _fx.CreateTar();
        Assert.Equal(ArchiveKind.Tar, ArchiveProbe.Detect(tarPath));
    }

    [Fact]
    public void Tar_under_gzip_is_detected_through_the_gzip()
    {
        string tgzPath = _fx.CreateTarGz("packed.tgz");
        Assert.Equal(ArchiveKind.TarGzip, ArchiveProbe.Detect(tgzPath));
    }

    [Fact]
    public void Bare_gzip_is_a_single_member_container()
    {
        string gzPath = _fx.CreateGz("readme.gz", _fx.ReadmeBytes);
        Assert.Equal(ArchiveKind.Gzip, ArchiveProbe.Detect(gzPath));
    }

    [Fact]
    public void Loose_text_is_not_a_container()
    {
        string textPath = Path.Join(_fx.Root, "notes.txt");
        File.WriteAllText(textPath, ArchiveFixture.ReadmeText);
        Assert.Null(ArchiveProbe.Detect(textPath));
        Assert.False(ArchiveProbe.IsArchive(textPath));
    }

    [Fact]
    public void An_extension_cannot_make_a_stranger_open()
    {
        // The .7z the smoke test promises to leave alone: named like an
        // archive, holding prose.
        string fakePath = Path.Join(_fx.Root, "fake.7z");
        File.WriteAllText(fakePath, "not really 7z");
        Assert.False(ArchiveProbe.IsArchive(fakePath));
    }

    public void Dispose() => _fx.Dispose();
}
