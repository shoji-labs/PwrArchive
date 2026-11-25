using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace PwrArchive;

/// <summary>
/// A zip container read through System.IO.Compression: every archive that is
/// a zip under another name (msix, appx, vsix, nupkg, jar, apk, epub, the
/// Office formats) opens here, which is why the format list is a short one.
/// </summary>
internal sealed class ZipContainer : IArchiveContainer
{
    private readonly ZipArchive _archive;
    private readonly Dictionary<string, ZipArchiveEntry> _entries = new(StringComparer.Ordinal);

    public ZipContainer(string filePath)
    {
        FileStream file = ArchiveProbe.OpenShared(filePath);
        try
        {
            // entryNameEncoding null is the cmdlet's own choice (what
            // Microsoft.PowerShell.Archive does): UTF-8 when the entry carries
            // the EFS flag, the system default code page when it does not.
            _archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: false, entryNameEncoding: null);
        }
        catch
        {
            file.Dispose();
            throw;
        }

        // Duplicate names: the last one is what an extract would leave, and
        // OpenMember must open that one.
        foreach (ZipArchiveEntry entry in _archive.Entries)
        {
            _entries[entry.FullName] = entry;
        }
    }

    public ArchiveKind Kind => ArchiveKind.Zip;

    // The zip engine lists every entry it holds: nothing is classed out.
    public int UnsupportedSkipped => 0;

    public IEnumerable<RawMember> Scan()
    {
        foreach (ZipArchiveEntry entry in _archive.Entries)
        {
            // A zip's own root entry ("" or "/") is the drive root, not a child.
            if (entry.FullName.Trim('/').Length == 0)
            {
                continue;
            }

            bool isDirectory = entry.FullName.EndsWith('/');
            yield return new RawMember(
                EntryName: entry.FullName,
                IsContainer: isDirectory,
                Length: entry.Length,
                LastWriteTime: entry.LastWriteTime.DateTime,
                CompressedLength: entry.CompressedLength,
                Mode: isDirectory ? null : UnixModeOf(entry),
                MemberKey: entry.FullName);
        }
    }

    public Stream OpenMember(ArchiveMember member)
    {
        if (!_entries.TryGetValue(member.MemberKey, out ZipArchiveEntry? entry))
        {
            throw new FileNotFoundException($"No member '{member.Path}' in this archive.", member.Path);
        }

        // The entry's stream reads over the archive's file handle, which the
        // ZipArchive (and behind it the FileStream) must outlive: Dispose the
        // entry stream, then the archive, then the file.
        Stream data = entry.Open();
        return new OwnershipStream(data, _archive);
    }

    public void Dispose() => _archive.Dispose();

    private static string? UnixModeOf(ZipArchiveEntry entry)
    {
        // The type bits of the stored st_mode (unix S_IFREG 0x8000, S_IFDIR
        // 0x4000, PKZIP APPNOTE.D 4.5.5 - BC_FILEATTR_UNIX) are the tell that
        // the entry came from a unix tool; only those entries carry real
        // permissions to show.
        ushort stMode = (ushort)(entry.ExternalAttributes >> 16);
        return (stMode & 0xF000) switch
        {
            0x8000 or 0x4000 => PermissionsText((UnixFileMode)(stMode & 0x1FF)),
            _ => null,
        };
    }

    /// <summary>The rwxrwxrwx text of unix permission bits (st_mode's low nine).</summary>
    internal static string PermissionsText(UnixFileMode mode)
    {
        char Bit(UnixFileMode flag, char on) => mode.HasFlag(flag) ? on : '-';
        return string.Concat(
            Bit(UnixFileMode.UserRead, 'r'), Bit(UnixFileMode.UserWrite, 'w'), Bit(UnixFileMode.UserExecute, 'x'),
            Bit(UnixFileMode.GroupRead, 'r'), Bit(UnixFileMode.GroupWrite, 'w'), Bit(UnixFileMode.GroupExecute, 'x'),
            Bit(UnixFileMode.OtherRead, 'r'), Bit(UnixFileMode.OtherWrite, 'w'), Bit(UnixFileMode.OtherExecute, 'x'));
    }
}
