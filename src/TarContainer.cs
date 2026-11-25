using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;

namespace PwrArchive;

/// <summary>
/// A tar container read through TarReader, plain or under gzip (.tar.gz,
/// .tgz). TarReader streams forward, so finding a member means walking the
/// container again: cheap for a plain tar (each header follows the last
/// block), a full re-inflate for a tar.gz, which is what the format's own
/// stream structure demands.
/// </summary>
internal sealed class TarContainer : IArchiveContainer
{
    private readonly string _filePath;

    public TarContainer(string filePath, ArchiveKind kind)
    {
        _filePath = filePath;
        Kind = kind;
    }

    public ArchiveKind Kind { get; }

    public int UnsupportedSkipped { get; private set; }

    public IEnumerable<RawMember> Scan()
    {
        UnsupportedSkipped = 0;
        TarReader reader = OpenReader();
        try
        {
            TarEntry? entry;
            while ((entry = reader.GetNextEntry(true)) is not null)
            {
                RawMember? member = Classify(entry);
                if (member is not null)
                {
                    yield return member;
                }
                else
                {
                    UnsupportedSkipped++;
                }
            }
        }
        finally
        {
            reader.Dispose();
        }
    }

    public Stream OpenMember(ArchiveMember member)
    {
        TarReader reader = OpenReader();
        try
        {
            // Walk forward to the wanted member, then hand out its
            // DataStream with the reader (and the chain under it) owned by
            // the caller's Dispose.
            TarEntry? entry;
            while ((entry = reader.GetNextEntry(true)) is not null)
            {
                if (NameEquals(entry.Name, member.MemberKey) && entry.DataStream is { } data)
                {
                    return new OwnershipStream(data, reader);
                }
            }
        }
        catch
        {
            reader.Dispose();
            throw;
        }

        reader.Dispose();
        throw new FileNotFoundException($"No member '{member.Path}' in this archive.", member.Path);
    }

    public void Dispose()
    {
        // Nothing held: Scan and OpenMember each open afresh.
    }

    /// <summary>A reader over a fresh handle to the file, gzip stream under it when the kind says so.</summary>
    private TarReader OpenReader()
    {
        // The reader owns the chain it is handed: disposing it closes the
        // gzip stream and the file with it.
        FileStream file = ArchiveProbe.OpenShared(_filePath);
        try
        {
            Stream source = Kind == ArchiveKind.TarGzip ? new GZipStream(file, CompressionMode.Decompress, leaveOpen: false) : file;
            return new TarReader(source, leaveOpen: false);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    private static bool NameEquals(string stored, string wanted) =>
        // Tar names arrive with their own separators and sometimes a trailing
        // slash for directories; the drive shows paths with the host's.
        string.Equals(
            stored.Replace('\\', '/').TrimEnd('/'),
            wanted.Replace('\\', '/').TrimEnd('/'),
            StringComparison.Ordinal);

    private static RawMember? Classify(TarEntry entry) => entry.EntryType switch
    {
        TarEntryType.Directory => new RawMember(
            EntryName: entry.Name,
            IsContainer: true,
            Length: 0,
            LastWriteTime: entry.ModificationTime.DateTime,
            CompressedLength: 0,
            Mode: ZipContainer.PermissionsText(entry.Mode),
            MemberKey: entry.Name),

        TarEntryType.RegularFile or TarEntryType.ContiguousFile => new RawMember(
            EntryName: entry.Name,
            IsContainer: false,
            Length: entry.Length,
            LastWriteTime: entry.ModificationTime.DateTime,
            CompressedLength: entry.Length, // tar stores members uncompressed: both sizes are the one size
            Mode: ZipContainer.PermissionsText(entry.Mode),
            MemberKey: entry.Name),

        // Hard links, symlinks, devices, fifos: the drive has no shape for
        // them, and pretending a symlink is its target would lie.
        _ => null,
    };
}
