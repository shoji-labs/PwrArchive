using System.Management.Automation;

namespace PwrArchive.Tests;

/// <summary>
/// The provider the way pwsh and VTree use it: the built assembly loaded
/// into a hosted engine, a drive mounted on it, the tree and content read
/// through plain commands, writes refused, and two separate lanes (the
/// ProviderSpace mirror shape) reading the same file.
/// </summary>
public sealed class ProviderRunspaceTests : IDisposable
{
    private readonly ArchiveFixture _fx;
    private readonly string _zipPath;

    public ProviderRunspaceTests()
    {
        _fx = new ArchiveFixture();
        _zipPath = _fx.CreateZip(addExtraEntries: _fx.AddDuplicateEntry);
    }

    /// <summary>A shell with the built assembly imported, which is what registers the provider.</summary>
    private static PowerShell NewPwrArchiveShell()
    {
        PowerShell shell = PowerShell.Create();
        // Import-Module has no -LiteralPath; -Name takes the path.
        shell.AddCommand("Import-Module")
            .AddParameter("Name", typeof(ArchiveProvider).Assembly.Location)
            .AddParameter("Force")
            .Invoke();
        AssertNoErrors(shell, "Import-Module");
        return shell;
    }

    private static void AssertNoErrors(PowerShell shell, string what)
    {
        // The message must not touch Error[0] until there is one: arguments
        // are built before Assert ever runs.
        if (shell.Streams.Error.Count > 0)
        {
            Assert.Fail($"{what} wrote errors: {shell.Streams.Error[0]}");
        }
    }

    private static List<T> Invoke<T>(PowerShell shell, string script)
    {
        var result = new List<T>(shell.AddScript(script).Invoke<T>());
        AssertNoErrors(shell, script);
        return result;
    }

    private void Mount(PowerShell shell, string driveName) =>
        Invoke<object>(shell, $"New-PSDrive -Name {driveName} -PSProvider PwrArchive -Root '{_zipPath}' -Scope Global | Out-Null");

    [Fact]
    public void A_mounted_drive_browses_reads_and_refuses_writes()
    {
        using PowerShell shell = NewPwrArchiveShell();
        Mount(shell, "zip");

        List<string> top = Invoke<string>(shell, "Get-ChildItem -LiteralPath zip:\\ -Name");
        Assert.Contains("bin", top);
        Assert.Contains("readme.md", top);
        Assert.Contains("dup.txt", top);

        string raw = Assert.Single(Invoke<string>(shell, @"Get-Content -Raw -LiteralPath zip:\readme.md"));
        Assert.Equal(ArchiveFixture.ReadmeText, raw);

        bool writeRefused = Assert.Single(Invoke<bool>(shell,
            "$refused = $false; try { New-Item -LiteralPath zip:\\nope.txt -ItemType File -ErrorAction Stop | Out-Null } catch { $refused = $true }; $refused"));
        Assert.True(writeRefused);
    }

    [Fact]
    public void An_item_is_found_again_by_the_path_PowerShell_gave_it()
    {
        const string drive = "zip";
        const string directory = "bin";
        const string member = "tool.exe";
        const string readme = "readme.md";
        using PowerShell shell = NewPwrArchiveShell();
        Mount(shell, drive);

        // PSPath names the provider and no drive: what a caller keeps to come back to an item.
        string viaItsPath = Assert.Single(Invoke<string>(shell,
            $@"Get-Content -Raw -LiteralPath (Get-Item -LiteralPath {drive}:\{readme}).PSPath"));
        Assert.Equal(ArchiveFixture.ReadmeText, viaItsPath);

        List<string> below = Invoke<string>(shell,
            $@"Get-ChildItem -LiteralPath (Get-Item -LiteralPath {drive}:\{directory}).PSPath -Name");
        Assert.Contains(member, below);
    }

    [Fact]
    public void The_provider_switches_work_through_the_shell()
    {
        using PowerShell shell = NewPwrArchiveShell();
        Mount(shell, "zip");

        // -File and -Directory exist because the provider publishes them.
        List<string> files = Invoke<string>(shell, "Get-ChildItem -LiteralPath zip:\\ -File -Name");
        Assert.DoesNotContain("bin", files);
        List<string> directories = Invoke<string>(shell, "Get-ChildItem -LiteralPath zip:\\ -Directory -Name");
        Assert.Contains("bin", directories);

        // -Raw, -Encoding: the reader switches the same reasoning gives Get-Content.
        string raw = Assert.Single(Invoke<string>(shell, @"Get-Content -Raw -Encoding utf8NoBOM -LiteralPath zip:\readme.md"));
        Assert.Equal(ArchiveFixture.ReadmeText, raw);

        // The twice-stored name reads as the last entry through the channel.
        string dup = Assert.Single(Invoke<string>(shell, @"Get-Content -Raw -LiteralPath zip:\dup.txt"));
        Assert.Equal(ArchiveFixture.DuplicateSecondCopy, dup);
    }

    [Fact]
    public void Two_lanes_mirror_the_same_archive_and_read_the_same_bytes()
    {
        using PowerShell first = NewPwrArchiveShell();
        using PowerShell second = NewPwrArchiveShell();
        Mount(first, "lane1");
        Mount(second, "lane2");

        // Same member paths from both lanes: the drives are separate, the
        // archive and its index are not (the ProviderSpace mirror shape).
        const string treeScript = "Get-ChildItem -LiteralPath {0}:\\ -Recurse -File | ForEach-Object Path";
        List<string> firstTree = Invoke<string>(first, string.Format(treeScript, "lane1"));
        List<string> secondTree = Invoke<string>(second, string.Format(treeScript, "lane2"));
        Assert.NotEmpty(firstTree);
        Assert.Equal(secondTree, firstTree);

        // The reader hands out the member as one byte[] object, so collect
        // objects; a typed Invoke<byte> would split the chunk on conversion.
        object chunk = Assert.Single(Invoke<object>(first, @"Get-Content -LiteralPath lane1:\bin\tool.exe -AsByteStream"));
        if (chunk is PSObject wrapped)
        {
            chunk = wrapped.BaseObject; // Invoke<object> keeps the PSObject shell
        }

        Assert.Equal(_fx.BinaryBytes, Assert.IsType<byte[]>(chunk));
    }

    [Fact]
    public void SaveMember_streams_a_member_out_byte_faithfully()
    {
        string outDir = Path.Join(_fx.Root, "out");
        string saved = Path.Join(outDir, "tool.exe"); // the parent does not exist yet
        ArchiveProbe.SaveMember(_zipPath, "bin/tool.exe", saved);
        Assert.Equal(_fx.BinaryBytes, File.ReadAllBytes(saved));
    }

    public void Dispose() => _fx.Dispose();
}
