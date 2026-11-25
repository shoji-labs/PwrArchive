using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace PwrArchive;

/// <summary>
/// A bare gzip of one file, presented as a container with a single member:
/// the drive opens a .gz the same way it opens anything else, and the member
/// stream is the decompressed bytes.
/// </summary>
/// <remarks>
/// The member's name is the gzip header's original name (RFC 1952 2.3.1,
/// the FNAME field) when the compressor stored one, and the file's own name
/// without the .gz otherwise. Its length is the trailer's ISIZE (RFC 1952
/// 2.5: the original size mod 2^32), 0 when that reads as a wrap (a payload
/// at or past 4 GB reports what a gzip trailer can say about it, which is
/// nothing).
/// </remarks>
internal sealed class GzipSingleFileContainer : IArchiveContainer
{
    private readonly string _filePath;

    public GzipSingleFileContainer(string filePath) => _filePath = filePath;

    public ArchiveKind Kind => ArchiveKind.Gzip;

    // One member, always shown.
    public int UnsupportedSkipped => 0;

    public IEnumerable<RawMember> Scan()
    {
        yield return new RawMember(
            EntryName: MemberName(),
            IsContainer: false,
            Length: OriginalSize(),
            LastWriteTime: new FileInfo(_filePath).LastWriteTime,
            CompressedLength: new FileInfo(_filePath).Length,
            Mode: null,
            MemberKey: MemberName());
    }

    public Stream OpenMember(ArchiveMember member)
    {
        // The member is the whole payload: GZipStream skips the header itself
        // and stops at the trailer.
        FileStream file = ArchiveProbe.OpenShared(_filePath);
        try
        {
            var gzip = new GZipStream(file, CompressionMode.Decompress, leaveOpen: false);
            return new OwnershipStream(gzip, gzip);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        // Nothing held: the member stream opens its own handle.
    }

    private string MemberName()
    {
        string? stored = ReadStoredName();
        if (!string.IsNullOrEmpty(stored))
        {
            // FNAME should be a base name, but a compressor may have written a
            // path; the member is its last segment (a segment count, not a
            // filesystem split: this is container data).
            string[] segments = MemberPath.Split(stored!) ?? [stored!];
            return segments[^1];
        }

        string baseName = Path.GetFileNameWithoutExtension(_filePath);
        return baseName.Length > 0 ? baseName : "content";
    }

    /// <summary>The header's FNAME field, or null when it holds none.</summary>
    private string? ReadStoredName()
    {
        using FileStream file = ArchiveProbe.OpenShared(_filePath);

        Span<byte> start = stackalloc byte[10]; // ID1 ID2 CM FLG MTIME(4) XFL OS: RFC 1952 2.3
        if (ReadOrThrow(file, start) != 10)
        {
            return null;
        }

        byte flags = start[3];
        if ((flags & 0x04) != 0) // FEXTRA: SI1 SI2 LEN(2, little endian) then LEN data bytes
        {
            Span<byte> extraLength = stackalloc byte[2];
            if (ReadOrThrow(file, extraLength) != 2)
            {
                return null;
            }

            file.Position += extraLength[0] | (extraLength[1] << 8);
        }

        if ((flags & 0x08) == 0) // FNAME absent
        {
            return null;
        }

        // FNAME is a NUL-terminated latin-1 string (RFC 1952 2.3.1).
        var name = new MemoryStream();
        int b;
        while ((b = file.ReadByte()) > 0)
        {
            name.WriteByte((byte)b);
        }

        return b < 0 || name.Length == 0 ? null : System.Text.Encoding.Latin1.GetString(name.ToArray());
    }

    private long OriginalSize()
    {
        var info = new FileInfo(_filePath);
        if (info.Length < 8) // shorter than CRC32 + ISIZE: not a whole gzip stream
        {
            return 0;
        }

        using FileStream file = ArchiveProbe.OpenShared(_filePath);
        file.Position = info.Length - 4;
        Span<byte> isize = stackalloc byte[4];
        if (ReadOrThrow(file, isize) != 4)
        {
            return 0;
        }

        // ISIZE is little endian and mod 2^32: 0 means a multiple of 4 GB,
        // which is not a useful size to show.
        uint size = (uint)(isize[0] | (isize[1] << 8) | (isize[2] << 16) | (isize[3] << 24));
        return size;
    }

    private static int ReadOrThrow(Stream stream, Span<byte> buffer)
    {
        int total = 0;
        int read;
        while (total < buffer.Length && (read = stream.Read(buffer[total..])) > 0)
        {
            total += read;
        }

        return total;
    }
}
