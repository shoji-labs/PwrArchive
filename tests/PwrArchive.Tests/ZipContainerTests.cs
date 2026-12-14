namespace PwrArchive.Tests;

/// <summary>
/// The zip engine: names as the format means them, the duplicate rule at
/// open time, and the sizes a zip is the one format to know both of.
/// </summary>
public sealed class ZipContainerTests : IDisposable
{
    // A name built from its code point, so this source file stays ASCII:
    // "datos n.txt" with a real n-tilde.
    private const string Utf8EntryName = "datos \u00F1.txt";
    private const string Utf8EntryText = "accent test";

    // 0x8000 is S_IFREG (PKZIP APPNOTE 4.5.5): the mark that the high
    // attributes are a unix st_mode; 0o755 beside it.
    private const ushort UnixModeRegular755 = 0x8000 | 0x1ED;
    private const string Mode755Text = "rwxr-xr-x";

    private const int PadLength = 10_000;

    private readonly ArchiveFixture _fx = new();

    [Fact]
    public void A_name_written_in_utf8_comes_back_in_utf8()
    {
        string zipPath = _fx.CreateZip(addExtraEntries: zip =>
            ArchiveFixture.AddEntry(zip, Utf8EntryName, Utf8EntryText));

        using IArchiveContainer container = ArchiveProbe.Open(zipPath);
        RawMember member = Assert.Single(container.Scan(), m => m.EntryName == Utf8EntryName);
        Assert.Equal(Utf8EntryText.Length, member.Length);
    }

    [Fact]
    public void Unix_modes_survive_and_windows_entries_have_none()
    {
        const string madeOnWindows = "made-on-windows.txt";
        string zipPath = _fx.CreateZip(addExtraEntries: zip =>
        {
            ArchiveFixture.AddEntry(zip, "run.sh", "#!/bin/sh", UnixModeRegular755);
            ArchiveFixture.AddEntry(zip, madeOnWindows, "no mode stored");
        });

        using IArchiveContainer container = ArchiveProbe.Open(zipPath);
        var scan = container.Scan().ToList();

        RawMember script = scan.Single(m => m.EntryName == "run.sh");
        Assert.Equal(Mode755Text, script.Mode);
        RawMember windowsFile = scan.Single(m => m.EntryName == madeOnWindows);
        Assert.Null(windowsFile.Mode); // no unix bits, nothing honest to show
    }

    [Fact]
    public void An_explicit_directory_entry_is_a_directory()
    {
        string zipPath = _fx.CreateZip(addExtraEntries: zip =>
            ArchiveFixture.AddEntry(zip, "empty/", string.Empty));

        using IArchiveContainer container = ArchiveProbe.Open(zipPath);
        Assert.Contains(container.Scan(), m => m is { EntryName: "empty/", IsContainer: true });
    }

    [Fact]
    public void A_name_stored_twice_opens_as_the_last_entry()
    {
        string zipPath = _fx.CreateZip(addExtraEntries: _fx.AddDuplicateEntry);
        using IArchiveContainer container = ArchiveProbe.Open(zipPath);
        var index = ArchiveIndex.Build(container, DateTime.UnixEpoch);
        Assert.True(index.TryGet(ArchiveFixture.DuplicateFileName, out ArchiveMember? dup));

        using Stream member = container.OpenMember(dup!);
        using var reader = new StreamReader(member);
        Assert.Equal(ArchiveFixture.DuplicateSecondCopy, reader.ReadToEnd());
    }

    [Fact]
    public void Zip_knows_both_sizes_of_a_deflated_member()
    {
        string pad = new('A', PadLength);
        string zipPath = _fx.CreateZip(addExtraEntries: zip =>
            ArchiveFixture.AddEntry(zip, "pad.txt", pad));

        using IArchiveContainer container = ArchiveProbe.Open(zipPath);
        RawMember padMember = container.Scan().Single(m => m.EntryName == "pad.txt");
        Assert.Equal(PadLength, padMember.Length);
        Assert.True(padMember.CompressedLength < padMember.Length);
    }

    public void Dispose() => _fx.Dispose();
}
