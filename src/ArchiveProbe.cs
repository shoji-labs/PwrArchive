using System;
using System.IO;

namespace PwrArchive;

/// <summary>The container formats PwrArchive reads, chosen by magic bytes.</summary>
public enum ArchiveKind
{
    /// <summary>A zip container (and everything that is a zip under another name: msix, appx, vsix, nupkg...).</summary>
    Zip,

    /// <summary>A plain tar.</summary>
    Tar,

    /// <summary>A tar inside gzip: .tar.gz and .tgz.</summary>
    TarGzip,

    /// <summary>A bare gzip of a single file: presented as a container with one member.</summary>
    Gzip,
}

/// <summary>
/// Recognizes containers by their magic bytes and opens them, and saves one
/// member to a file (the byte-faithful copy-out; Copy-Item across providers
/// goes through the engine's text content channel).
/// </summary>
/// <remarks>
/// Detection never trusts the extension: a .dat that is a zip opens as a zip,
/// and a payload the base class library cannot decode (7z, rar, xz, bzip2) is
/// left alone. The bytes: zip "PK\x03\x04" (or "PK\x05\x06" for an empty
/// archive, PKZIP APPNOTE.D 8.3.3); gzip 0x1F 0x8B 0x08 (RFC 1952 2.3); tar
/// "ustar" at byte 257 of the first 512-byte block (POSIX 1003.1 ustar, and
/// GNU tar keeps the same offset).
/// </remarks>
public static class ArchiveProbe
{
    /// <summary>True when the file is a container PwrArchive can read; IO trouble is a false, not an error.</summary>
    public static bool IsArchive(string path)
    {
        try
        {
            return Detect(path) is not null;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (InvalidDataException) { return false; }
    }

    /// <summary>The kind of container the file holds, or null when it is not one PwrArchive reads.</summary>
    public static ArchiveKind? Detect(string filePath)
    {
        using FileStream file = OpenShared(filePath);

        byte[] header = ReadBlock(file, 512);
        if (header.Length < 4)
        {
            return null;
        }

        if (header[0] == 0x50 && header[1] == 0x4B && header[2] is 0x03 or 0x05 && header[3] is 0x04 or 0x06)
        {
            return ArchiveKind.Zip;
        }

        if (header[0] == 0x1F && header[1] == 0x8B)
        {
            // A gzip is either the single-file codec or the wrapper of a tar;
            // peek past it. GZipStream consumes the header itself, and the
            // file stream rewound, so a fresh open peeks without wear.
            file.Position = 0;
            using var gzip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Decompress, leaveOpen: true);
            byte[] inner = ReadBlock(gzip, 512);
            return IsTarBlock(inner) ? ArchiveKind.TarGzip : ArchiveKind.Gzip;
        }

        return IsTarBlock(header) ? ArchiveKind.Tar : null;
    }

    /// <summary>
    /// Opens the file as its detected container. Throws InvalidDataException
    /// for a file that is not one PwrArchive reads.
    /// </summary>
    internal static IArchiveContainer Open(string filePath)
    {
        ArchiveKind? kind = Detect(filePath)
            ?? throw new InvalidDataException($"{filePath} is not a container PwrArchive reads (zip, tar, tar.gz, gz).");
        return Open(filePath, kind.Value);
    }

    /// <summary>Opens the file as the given container kind, without checking the magic bytes again.</summary>
    internal static IArchiveContainer Open(string filePath, ArchiveKind kind) => kind switch
    {
        ArchiveKind.Zip => new ZipContainer(filePath),
        ArchiveKind.Tar => new TarContainer(filePath, ArchiveKind.Tar),
        ArchiveKind.TarGzip => new TarContainer(filePath, ArchiveKind.TarGzip),
        ArchiveKind.Gzip => new GzipSingleFileContainer(filePath),
        _ => throw new InvalidDataException($"Unknown archive kind {kind}."),
    };

    /// <summary>
    /// Copies one member out, byte for byte: the archive is opened on its file
    /// path and the member addressed by its path inside the container (slash
    /// or backslash separated, as the drive shows it).
    /// </summary>
    public static void SaveMember(string archivePath, string memberPath, string destinationFile)
    {
        using IArchiveContainer container = Open(archivePath);
        ArchiveIndex index = ArchiveIndex.Build(container, File.GetLastWriteTimeUtc(archivePath));
        if (!index.TryGet(memberPath, out ArchiveMember? member) || member!.IsContainer)
        {
            throw new FileNotFoundException($"No file '{memberPath}' in {archivePath}.", memberPath);
        }

        string? parent = Path.GetDirectoryName(destinationFile);
        if (parent is not null)
        {
            Directory.CreateDirectory(parent);
        }

        using Stream source = container.OpenMember(member);
        using FileStream destination = File.Create(destinationFile);
        source.CopyTo(destination);
    }

    internal static FileStream OpenShared(string filePath) =>
        // PwrZTree's posture (ViewerSources.FileByteSource): read without
        // freezing the file. The archive may be written, renamed or deleted
        // while a drive on it stays mounted.
        new(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static byte[] ReadBlock(Stream stream, int count)
    {
        byte[] buffer = new byte[count];
        int total = 0;
        int read;
        while (total < count && (read = stream.Read(buffer, total, count - total)) > 0)
        {
            total += read;
        }

        if (total == count)
        {
            return buffer;
        }

        Array.Resize(ref buffer, total);
        return buffer;
    }

    private static bool IsTarBlock(byte[] block) =>
        block.Length >= 265
        && block[257] == (byte)'u' && block[258] == (byte)'s' && block[259] == (byte)'t'
        && block[260] == (byte)'a' && block[261] == (byte)'r'
        // The version bytes: POSIX ustar has "00", GNU tar has " " or NUL
        // where the standard has digits (GNU tar's own magic is "ustar  \0").
        && (block[263] is 0x00 or 0x20 or 0x30) && (block[264] is 0x00 or 0x20 or 0x30);
}
