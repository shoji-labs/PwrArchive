using System.Formats.Tar;

namespace PwrArchive.Tests;

/// <summary>
/// tar over the BCL reader, plain and under gzip, and the entries the drive
/// has no shape for (links, devices) which must vanish rather than pose as
/// their target.
/// </summary>
public sealed class TarContainerTests : IDisposable
{
    private readonly ArchiveFixture _fx = new();

    [Fact]
    public void A_plain_tar_lists_its_members()
    {
        string tarPath = _fx.CreateTar();
        using IArchiveContainer container = ArchiveProbe.Open(tarPath);
        Assert.Equal(ArchiveKind.Tar, container.Kind);

        var index = ArchiveIndex.Build(container, DateTime.UnixEpoch);
        Assert.True(index.TryGet("readme.md", out ArchiveMember? readme));
        Assert.Equal(_fx.ReadmeBytes.LongLength, readme!.Length);
        Assert.True(index.TryGet("bin/tool.exe", out ArchiveMember? exe));
        Assert.False(exe!.IsContainer);
    }

    [Fact]
    public void A_member_reads_back_byte_for_byte()
    {
        string tarPath = _fx.CreateTar();
        using IArchiveContainer container = ArchiveProbe.Open(tarPath);
        var index = ArchiveIndex.Build(container, DateTime.UnixEpoch);
        Assert.True(index.TryGet("bin/tool.exe", out ArchiveMember? exe));

        using Stream member = container.OpenMember(exe!);
        using var copy = new MemoryStream();
        member.CopyTo(copy);
        Assert.Equal(_fx.BinaryBytes, copy.ToArray());
    }

    [Fact]
    public void A_tgz_is_the_same_tar_under_the_gzip_layer()
    {
        string tgzPath = _fx.CreateTarGz("packed.tgz");
        using IArchiveContainer container = ArchiveProbe.Open(tgzPath);
        Assert.Equal(ArchiveKind.TarGzip, container.Kind);

        var index = ArchiveIndex.Build(container, DateTime.UnixEpoch);
        Assert.True(index.TryGet("bin/tool.exe", out ArchiveMember? exe));
        using Stream member = container.OpenMember(exe!); // re-inflates to reach it
        using var copy = new MemoryStream();
        member.CopyTo(copy);
        Assert.Equal(_fx.BinaryBytes, copy.ToArray());
    }

    [Fact]
    public void Links_and_devices_are_left_out_not_faked()
    {
        string tarPath = Path.Join(_fx.Root, "links.tar");
        using (FileStream file = File.Create(tarPath))
        using (var writer = new TarWriter(file, TarEntryFormat.Gnu))
        {
            writer.WriteEntry(Path.Join(_fx.PayloadDir, "readme.md"), "readme.md");
            // TarEntry and PosixTarEntry are abstract in this BCL; V7TarEntry
            // is the concrete, public-ctor sibling the writer converts anyway.
            var symlink = new V7TarEntry(TarEntryType.SymbolicLink, "readme-alias") { LinkName = "readme.md" };
            writer.WriteEntry(symlink);
        }

        using IArchiveContainer container = ArchiveProbe.Open(tarPath);
        var index = ArchiveIndex.Build(container, DateTime.UnixEpoch);

        Assert.True(index.TryGet("readme.md", out _));
        Assert.False(index.TryGet("readme-alias", out _)); // a symlink is not its target
        Assert.Equal(1, index.UnsupportedSkipped);
    }

    public void Dispose() => _fx.Dispose();
}
