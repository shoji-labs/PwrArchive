using System.Formats.Tar;
using System.IO.Compression;
using System.Text;

namespace PwrArchive.Tests;

/// <summary>
/// A temp directory holding a generated payload tree, plus the container
/// builders the tests write into it: every fixture is made with the BCL
/// writers (plus hand-spelled header bytes where a format feature needs
/// one), so the repo carries no archive blobs and each test gets its own
/// fresh file.
/// </summary>
internal sealed class ArchiveFixture : IDisposable
{
    // The payload's text: two lines and a trailing newline, LF endings kept
    // byte-for-byte so copy-out can be asserted against these exact bytes.
    public const string ReadmeText = "hello archive\nsecond line\n";
    public const string SecondLine = "second line";

    // First line plus its newline: the byte offset the content-reader seek
    // tests land on to stand at the second line.
    public const int SecondLineOffset = 14;

    public const int BinarySize = 4096;
    public const ushort MzSignature = 0x5A4D; // 'MZ', the pretend-PE tell

    public string Root { get; }
    public string PayloadDir { get; }
    public byte[] ReadmeBytes { get; }
    public byte[] BinaryBytes { get; }

    public ArchiveFixture()
    {
        Root = Path.Join(Path.GetTempPath(), "PwrArchive.Tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        PayloadDir = Path.Join(Root, "payload");

        ReadmeBytes = Encoding.UTF8.GetBytes(ReadmeText);
        BinaryBytes = PatternedBytes(BinarySize);
        BinaryBytes[0] = 0x4D;
        BinaryBytes[1] = 0x5A;

        Directory.CreateDirectory(Path.Join(PayloadDir, "bin"));
        Directory.CreateDirectory(Path.Join(PayloadDir, "assets"));
        File.WriteAllBytes(Path.Join(PayloadDir, "readme.md"), ReadmeBytes);
        File.WriteAllBytes(Path.Join(PayloadDir, "bin", "tool.exe"), BinaryBytes);
        File.WriteAllBytes(Path.Join(PayloadDir, "assets", "pixel.png"), [1, 2]);
    }

    /// <summary>A zip of the payload tree, plus whatever extra entries a test asks for.</summary>
    public string CreateZip(string fileName = "tools.zip", Action<ZipArchive>? addExtraEntries = null)
    {
        string zipPath = Path.Join(Root, fileName);
        using FileStream file = File.Create(zipPath);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        foreach (string source in Directory.EnumerateFiles(PayloadDir, "*", SearchOption.AllDirectories))
        {
            string entryName = Path.GetRelativePath(PayloadDir, source).Replace('\\', '/');
            zip.CreateEntryFromFile(source, entryName);
        }

        addExtraEntries?.Invoke(zip);
        return zipPath;
    }

    // Stored twice by the zip builder below; the index must keep the last.
    public const string DuplicateFileName = "dup.txt";
    public const string DuplicateFirstCopy = "first copy";
    public const string DuplicateSecondCopy = "second copy wins";

    /// <summary>Adds the twice-stored name, first copy then last.</summary>
    public void AddDuplicateEntry(ZipArchive zip)
    {
        foreach (string text in new[] { DuplicateFirstCopy, DuplicateSecondCopy })
        {
            using StreamWriter writer = new(zip.CreateEntry(DuplicateFileName).Open());
            writer.Write(text);
        }
    }

    private const int NoUnixMode = 0;

    /// <summary>Adds one stored entry with the given text and (optionally) unix st_mode.</summary>
    public static void AddEntry(ZipArchive zip, string name, string text, ushort? unixMode = null)
    {
        ZipArchiveEntry entry = zip.CreateEntry(name);

        // st_mode rides in the high 16 bits of the external attributes
        // (PKZIP APPNOTE 4.5.5, the unix extra-field convention). None is
        // what a Windows tool stores; left alone, .NET on unix stamps its own.
        entry.ExternalAttributes = unixMode is { } mode ? (int)((uint)mode << 16) : NoUnixMode;

        using StreamWriter writer = new(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(text);
    }

    /// <summary>A plain tar of the payload tree, members at the tar's root.</summary>
    public string CreateTar(string fileName = "plain.tar")
    {
        string tarPath = Path.Join(Root, fileName);
        // includeBaseDirectory false: the members sit at the tar's root.
        TarFile.CreateFromDirectory(PayloadDir, tarPath, includeBaseDirectory: false);
        return tarPath;
    }

    /// <summary>The tar under a gzip layer (what .tar.gz and .tgz are).</summary>
    public string CreateTarGz(string fileName = "packed.tar.gz")
    {
        byte[] tarBytes = File.ReadAllBytes(CreateTar("for-gz.tar"));
        string gzPath = Path.Join(Root, fileName);
        using FileStream file = File.Create(gzPath);
        using var gzip = new GZipStream(file, CompressionLevel.Optimal);
        gzip.Write(tarBytes);
        return gzPath;
    }

    /// <summary>A bare gzip of raw bytes, written by GZipStream (which stores no FNAME).</summary>
    public string CreateGz(string fileName, byte[] payload)
    {
        string gzPath = Path.Join(Root, fileName);
        using FileStream file = File.Create(gzPath);
        using var gzip = new GZipStream(file, CompressionLevel.Optimal);
        gzip.Write(payload);
        return gzPath;
    }

    /// <summary>
    /// A bare gzip with the FNAME header field spelled by hand: GZipStream
    /// never writes one (RFC 1952 2.3.1), so the header is built around its
    /// output, ten bytes in, FLG flagged, name and NUL inserted before the
    /// deflate data.
    /// </summary>
    public string CreateGzWithFname(string fileName, string storedName, byte[] payload)
    {
        byte[] bare;
        using (var bareMs = new MemoryStream())
        {
            using (var gzip = new GZipStream(bareMs, CompressionLevel.Optimal, leaveOpen: true))
            {
                gzip.Write(payload);
            }

            bare = bareMs.ToArray();
        }

        const int fixedHeaderLength = 10; // ID1 ID2 CM FLG MTIME(4) XFL OS
        const byte flagFname = 0x08;

        using var withName = new MemoryStream();
        withName.Write(bare[..3]);
        withName.WriteByte((byte)(bare[3] | flagFname));
        withName.Write(bare[4..fixedHeaderLength]); // byte 4 is MTIME's first: skip it and the name shifts a char
        withName.Write(Encoding.Latin1.GetBytes(storedName));
        withName.WriteByte(0);
        withName.Write(bare[fixedHeaderLength..]);
        string gzPath = Path.Join(Root, fileName);
        File.WriteAllBytes(gzPath, withName.ToArray());
        return gzPath;
    }

    /// <summary>Any bytes with a repeating pattern: compressible, and checkable position by position.</summary>
    public static byte[] PatternedBytes(int count) =>
        Enumerable.Range(0, count).Select(static i => (byte)(i % 256)).ToArray();

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // A window that will not close takes its temp directory with it
            // eventually; a test run must not fail over litter.
        }
    }
}
