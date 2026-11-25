using System;
using System.Collections.Generic;
using System.IO;

namespace PwrArchive;

/// <summary>One raw entry of a container, exactly as the file stores it.</summary>
/// <param name="EntryName">The stored full name inside the container, uncleaned: it is data, and <see cref="MemberPath"/> judges it.</param>
/// <param name="IsContainer">True for a directory entry.</param>
/// <param name="Length">Uncompressed bytes; 0 when the format does not say.</param>
/// <param name="LastWriteTime">The stored time; the kind is Unspecified (containers store no zone).</param>
/// <param name="CompressedLength">Stored bytes; 0 when the format does not say.</param>
/// <param name="Mode">The unix permission text (rwx form), or null when the format stores none.</param>
/// <param name="MemberKey">The container's own handle for re-opening it, opaque to the tree.</param>
internal sealed record RawMember(
    string EntryName,
    bool IsContainer,
    long Length,
    DateTime LastWriteTime,
    long CompressedLength,
    string? Mode,
    string MemberKey);

/// <summary>
/// A container PwrArchive reads: it lists its raw entries once and opens any
/// one of them as a stream. Containers are opened, read and closed per use;
/// nothing in them is kept between pipelines.
/// </summary>
internal interface IArchiveContainer : IDisposable
{
    /// <summary>The format the probe picked.</summary>
    ArchiveKind Kind { get; }

    /// <summary>
    /// Entries Scan left out because the format marks them as neither file
    /// nor directory (links, devices, fifos). Counted during the scan, so it
    /// reads what the listing actually passed over.
    /// </summary>
    int UnsupportedSkipped { get; }

    /// <summary>Every entry, in the container's own order.</summary>
    IEnumerable<RawMember> Scan();

    /// <summary>Opens the member's bytes: the returned stream starts at its first byte.</summary>
    Stream OpenMember(ArchiveMember member);
}
