using System;
using System.Collections.Generic;
using System.IO;

namespace PwrArchive;

/// <summary>
/// The tree built over a container's raw entries: member paths to members,
/// parents to children, with the directories a container does not store
/// synthesized on the way in (zip lists only files; a name "a/b/c" implies the
/// containers "a" and "a/b").
/// </summary>
/// <remarks>
/// <para>
/// Member paths and names compare with the container's own order: archive
/// names are data written by any tool on any platform, so "Readme" and
/// "README" can both legitimately live in one zip; the drive shows them apart,
/// as the format means them.
/// </para>
/// <para>
/// An entry whose name is unsafe (see <see cref="MemberPath.Split"/>) is left
/// out and counted; the provider says the count once per read pass. A name
/// stored twice keeps the last entry, which is what expanding the archive
/// would leave on disk.
/// </para>
/// </remarks>
internal sealed class ArchiveIndex
{
    private const string RootKey = "";

    private readonly Dictionary<string, ArchiveMember> _byPath = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<ArchiveMember>> _children = new(StringComparer.Ordinal);
    private readonly HashSet<string> _childNamesSeen = new(StringComparer.Ordinal);

    /// <summary>Entries left out because their names were unsafe.</summary>
    public int UnsafeSkipped { get; private set; }

    /// <summary>Entries the container left out because the format marks them as neither file nor directory (symlinks, devices...).</summary>
    public int UnsupportedSkipped { get; private set; }

    /// <summary>How many members the index lists (files and directories).</summary>
    public int Count => _byPath.Count;

    /// <summary>The archive's members under one parent path ("" for the drive root), in first-seen order.</summary>
    public IReadOnlyList<ArchiveMember> ChildrenOf(string parentPath) =>
        _children.TryGetValue(parentPath.Length == 0 ? RootKey : parentPath, out List<ArchiveMember>? list)
            ? list
            : (IReadOnlyList<ArchiveMember>)Array.Empty<ArchiveMember>();

    /// <summary>The member at a slash-separated path, or null.</summary>
    public bool TryGet(string memberPath, out ArchiveMember? member)
    {
        string key = Normalize(memberPath);
        return _byPath.TryGetValue(key.Length == 0 ? RootKey : key, out member);
    }

    /// <summary>Builds the tree over a container's scan.</summary>
    /// <param name="container">The open container.</param>
    /// <param name="fallbackTime">The date given to implied directories, which carry none (the archive file's).</param>
    public static ArchiveIndex Build(IArchiveContainer container, DateTime fallbackTime)
    {
        var index = new ArchiveIndex();
        foreach (RawMember raw in container.Scan())
        {
            string[]? segments = MemberPath.Split(raw.EntryName);
            if (segments is null)
            {
                index.UnsafeSkipped++;
                continue;
            }

            // Implied containers first, so a child always finds its parent.
            for (int depth = 1; depth < segments.Length; depth++)
            {
                index.AddDirectory(segments[..depth], fallbackTime, memberKey: string.Empty);
            }

            if (raw.IsContainer)
            {
                index.AddDirectory(segments, raw.LastWriteTime, raw.MemberKey);
            }
            else
            {
                index.AddFile(segments, raw);
            }
        }

        // Read after the walk: the containers count during their own scan.
        index.UnsupportedSkipped = container.UnsupportedSkipped;
        return index;
    }

    /// <summary>Joins a parent and a member name the way container paths are written.</summary>
    public static string Combine(string parent, string name) =>
        parent.Length == 0 ? name : parent + "/" + name;

    private static string Normalize(string memberPath) =>
        memberPath.Replace('\\', '/').Trim('/');

    private void AddDirectory(string[] segments, DateTime lastWriteTime, string memberKey)
    {
        string path = MemberPath.Join(segments);
        string key = path.Length == 0 ? RootKey : path;
        if (_byPath.TryGetValue(key, out ArchiveMember? existing))
        {
            // A stored directory entry carries a date the implied one lacked.
            if (memberKey.Length > 0 && !string.Equals(existing.MemberKey, memberKey, StringComparison.Ordinal))
            {
                _byPath[key] = existing with { MemberKey = memberKey, LastWriteTime = lastWriteTime };
                ReplaceInParent(existing, _byPath[key]);
            }

            return;
        }

        Add(segments, new ArchiveMember
        {
            Name = segments[^1],
            Path = path,
            IsContainer = true,
            Length = 0,
            LastWriteTime = lastWriteTime,
            Mode = null,
            MemberKey = memberKey,
        });
    }

    private void AddFile(string[] segments, RawMember raw)
    {
        string path = MemberPath.Join(segments);
        if (_byPath.TryGetValue(path, out ArchiveMember? existing))
        {
            // The name is stored twice: keep the last (what an extract would
            // leave), in the first entry's position among its siblings.
            ArchiveMember replaced = existing with
            {
                Length = raw.Length,
                LastWriteTime = raw.LastWriteTime,
                CompressedLength = raw.CompressedLength,
                Mode = raw.Mode,
                MemberKey = raw.MemberKey,
            };
            _byPath[path] = replaced;
            ReplaceInParent(existing, replaced);
            return;
        }

        Add(segments, new ArchiveMember
        {
            Name = segments[^1],
            Path = path,
            IsContainer = false,
            Length = raw.Length,
            LastWriteTime = raw.LastWriteTime,
            CompressedLength = raw.CompressedLength,
            Mode = raw.Mode,
            MemberKey = raw.MemberKey,
        });
    }

    private void Add(string[] segments, ArchiveMember member)
    {
        string key = member.Path.Length == 0 ? RootKey : member.Path;
        _byPath[key] = member;
        string parentKey = segments.Length > 1 ? MemberPath.Join(segments[..^1]) : RootKey;

        // The same name may still appear once per parent even when the dedupe
        // above has not run; the first entry of a name holds the sibling slot.
        string siblingKey = parentKey + "\n" + member.Name;
        if (_childNamesSeen.Add(siblingKey))
        {
            if (!_children.TryGetValue(parentKey, out List<ArchiveMember>? list))
            {
                list = [];
                _children[parentKey] = list;
            }

            list.Add(member);
        }
    }

    private void ReplaceInParent(ArchiveMember old, ArchiveMember updated)
    {
        int cut = old.Path.LastIndexOf('/');
        string parentKey = cut < 0 ? RootKey : old.Path[..cut];
        if (_children.TryGetValue(parentKey, out List<ArchiveMember>? list))
        {
            int at = list.IndexOf(old);
            if (at >= 0)
            {
                list[at] = updated;
            }
        }
    }
}

/// <summary>
/// The entry indexes built so far, keyed by the archive file: reading a big
/// zip's central directory once, rather than once per Get-ChildItem, is the
/// difference between a snappy drive and a stalling one. Entries are checked
/// against the file (write time and length) and rebuilt when it changed.
/// </summary>
/// <remarks>
/// Shared for the whole process on purpose: PwrZTree reads through runspaces
/// in separate lanes (ProviderSpace) that mirror the drive into each, and the
/// lanes are in this process, so one index serves them all. Nothing open is
/// kept: the index is pure data, and reading a member re-opens the file.
/// </remarks>
internal static class ArchiveCache
{
    private sealed record Entry(DateTime WriteTimeUtc, long Length, ArchiveIndex Index);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Entry> s_entries = new(StringComparer.Ordinal);

    /// <summary>The index for an archive file, built on first use and rebuilt when the file changed.</summary>
    public static ArchiveIndex For(string filePath)
    {
        var write = File.GetLastWriteTimeUtc(filePath);
        var length = new FileInfo(filePath).Length;
        if (s_entries.TryGetValue(filePath, out Entry? cached) && cached.WriteTimeUtc == write && cached.Length == length)
        {
            return cached.Index;
        }

        using IArchiveContainer container = ArchiveProbe.Open(filePath);
        var index = ArchiveIndex.Build(container, write);
        s_entries[filePath] = new Entry(write, length, index);
        return index;
    }

    /// <summary>The container's format for an archive file (the probe is cheap; it is not cached).</summary>
    public static ArchiveKind KindOf(string filePath) =>
        ArchiveProbe.Detect(filePath) ?? throw new InvalidDataException($"{filePath} is not a container PwrArchive reads.");
}
