namespace PwrArchive.Tests;

/// <summary>
/// The tree built over raw entries: implied directories, the unsafe count,
/// the duplicate rule, and the stored-directory update. A scripted container
/// drives it, so every case is exact instead of dependent on a writer's
/// ordering.
/// </summary>
public sealed class ArchiveIndexTests
{
    private static readonly DateTime FallbackTime = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified);
    private static readonly DateTime StoredDirTime = new(2025, 6, 7, 8, 9, 10, DateTimeKind.Unspecified);

    private const long FirstLength = 10;
    private const long SecondLength = 20;

    /// <summary>A container whose entries are handed to it, for index math.</summary>
    private sealed class ScriptedContainer(params RawMember[] members) : IArchiveContainer
    {
        public ArchiveKind Kind => ArchiveKind.Zip;

        public int UnsupportedSkipped => 0;

        public IEnumerable<RawMember> Scan() => members;

        public Stream OpenMember(ArchiveMember member) =>
            throw new NotSupportedException("The index never opens members.");

        public void Dispose()
        {
        }
    }

    private static RawMember File(string name, long length = FirstLength) =>
        new(name, IsContainer: false, length, FallbackTime, length, Mode: null, MemberKey: name);

    [Fact]
    public void A_deep_name_implies_its_directories()
    {
        var index = ArchiveIndex.Build(new ScriptedContainer(File("a/b/c.txt")), FallbackTime);

        Assert.True(index.TryGet("a/b/c.txt", out ArchiveMember? leaf));
        Assert.False(leaf!.IsContainer);
        Assert.True(index.TryGet("a/b", out ArchiveMember? inner));
        Assert.True(inner!.IsContainer);
        Assert.Equal(FallbackTime, inner.LastWriteTime); // implied directories carry no date of their own
        Assert.Single(index.ChildrenOf("a/b"));
        Assert.Single(index.ChildrenOf(""));
    }

    [Fact]
    public void Unsafe_names_are_left_out_and_counted()
    {
        var index = ArchiveIndex.Build(new ScriptedContainer(
            File("ok.txt"),
            File("../out.bin"),
            File("/rooted.bin"),
            File("C:/drive.bin")), FallbackTime);

        Assert.Equal(3, index.UnsafeSkipped);
        Assert.True(index.TryGet("ok.txt", out _));
        Assert.False(index.TryGet("out.bin", out _));
        Assert.False(index.TryGet("rooted.bin", out _));
    }

    [Fact]
    public void A_name_stored_twice_keeps_the_last_value_in_the_first_slot()
    {
        var index = ArchiveIndex.Build(new ScriptedContainer(
            File("dup.txt", FirstLength),
            File("mid.txt"),
            File("dup.txt", SecondLength)), FallbackTime);

        Assert.True(index.TryGet("dup.txt", out ArchiveMember? dup));
        Assert.Equal(SecondLength, dup!.Length); // what an extract would leave on disk
        IReadOnlyList<ArchiveMember> siblings = index.ChildrenOf("");
        Assert.Equal(2, siblings.Count); // one slot for the name, not two
        Assert.Equal("dup.txt", siblings[0].Name); // the first entry's position holds
        Assert.Equal(SecondLength, siblings[0].Length); // and carries the last value
    }

    [Fact]
    public void A_stored_directory_updates_the_implied_one()
    {
        // The file first, as zip tools usually order: the directory exists as
        // implied by then; the stored entry brings the date and openable key.
        var index = ArchiveIndex.Build(new ScriptedContainer(
            File("d/f.txt"),
            new RawMember("d/", IsContainer: true, 0, StoredDirTime, 0, Mode: null, MemberKey: "d/")), FallbackTime);

        Assert.True(index.TryGet("d", out ArchiveMember? dir));
        Assert.True(dir!.IsContainer);
        Assert.Equal(StoredDirTime, dir.LastWriteTime);
        Assert.Equal("d/", dir.MemberKey);
        Assert.Single(index.ChildrenOf("")); // implied and stored do not double the directory
    }

    [Fact]
    public void Combine_walks_with_the_containers_separator()
    {
        Assert.Equal("a", ArchiveIndex.Combine(parent: "", name: "a"));
        Assert.Equal("a/b", ArchiveIndex.Combine(parent: "a", name: "b"));
    }
}
