using System;

namespace PwrArchive;

/// <summary>
/// One member of an archive as the drive shows it: the item objects of
/// Get-Item and Get-ChildItem on a PwrArchive drive. The engine adds PSPath,
/// PSChildName, PSIsContainer and friends to these on the way out.
/// </summary>
public sealed record ArchiveMember
{
    /// <summary>The member's name (its last path segment).</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Its path inside the archive, slash separated.</summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>True for a directory (real or implied by member paths).</summary>
    public bool IsContainer { get; init; }

    /// <summary>Uncompressed bytes; 0 for a directory and for formats that do not say.</summary>
    public long Length { get; init; }

    /// <summary>The stored time, with an Unspecified kind (containers store no zone).</summary>
    public DateTime LastWriteTime { get; init; }

    /// <summary>Stored bytes where the format keeps both; 0 when it does not.</summary>
    public long CompressedLength { get; init; }

    /// <summary>The unix permission text (rwx form), or null when the format stores none.</summary>
    public string? Mode { get; init; }

    /// <summary>The container's own handle for re-opening the member (opaque outside).</summary>
    internal string MemberKey { get; init; } = string.Empty;

    /// <summary>Shows the path inside the archive, which is what says where it is.</summary>
    public override string ToString() => Path;
}
