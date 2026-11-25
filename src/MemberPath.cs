using System;
using System.Collections.Generic;

namespace PwrArchive;

/// <summary>
/// Cleans an entry name as stored in a container into the segments of a safe
/// member path. An entry name is data that came out of the file, so it is
/// treated as hostile here: this is the one place a crafted name stops.
/// </summary>
internal static class MemberPath
{
    /// <summary>
    /// The entry name split into segments, or null when the entry must not be
    /// shown: it walks out of the archive (".."), is rooted (a leading
    /// separator), carries a drive ("C:") or a UNC prefix, or has no usable
    /// name at all. This rejects what zip-slip would extract outside the
    /// destination; PwrArchive never extracts by itself, but the names reach
    /// the shell as paths and must not escape the drive.
    /// </summary>
    public static string[]? Split(string entryName)
    {
        // A stored leading separator means an absolute path (or a rooted tar
        // member); showing it would mislead, and it is a hallmark of a crafted
        // archive, so the whole entry is dropped before the split hides the
        // root among empty segments.
        if (IsRooted(entryName))
        {
            return null;
        }

        // Containers separate with '/' (zip always, tar always); backslash
        // arrives in zip files made by old Windows tools.
        string[] raw = entryName.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (raw.Length == 0)
        {
            return null;
        }

        var segments = new List<string>(raw.Length);
        foreach (string rawSegment in raw)
        {
            // "." contributes nothing; ".." escapes; a colon is a drive or an
            // NTFS stream; any other separator is impossible after the split.
            if (rawSegment == ".")
            {
                continue;
            }

            if (rawSegment == ".." || rawSegment.Contains(':'))
            {
                return null;
            }

            segments.Add(rawSegment);
        }

        return segments.Count > 0 ? segments.ToArray() : null;
    }

    /// <summary>The container's leading separator, which is data, not a root.</summary>
    public static bool IsRooted(string entryName) =>
        entryName.Length > 0 && (entryName[0] == '/' || entryName[0] == '\\');

    /// <summary>The segments joined with the container's separator.</summary>
    public static string Join(string[] segments) => string.Join('/', segments);
}
