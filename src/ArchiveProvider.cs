using System;
using System.Collections.Generic;
using System.IO;
using System.Management.Automation;
using System.Management.Automation.Provider;

namespace PwrArchive;

/// <summary>A PwrArchive drive: the archive file it reads, decided at mount.</summary>
public sealed class ArchiveDriveInfo : PSDriveInfo
{
    public ArchiveDriveInfo(PSDriveInfo drive, string archivePath)
        : base(drive)
    {
        ArchivePath = archivePath;
    }

    /// <summary>The full path of the archive file behind the drive.</summary>
    public string ArchivePath { get; }
}

/// <summary>
/// A read-only PowerShell provider over a compressed container: a drive whose
/// root is the archive file and whose tree is its members.
///
///   New-PSDrive AR -PSProvider PwrArchive -Root C:\dl\tools.zip
///   Get-ChildItem AR:\bin            Set-Location AR:\docs
///   Get-Content AR:\readme.md        Save-ArchiveMember AR:\bin\tool.exe .\
///
/// The file is never written: every member opens from a fresh shared handle
/// and each call reads the file again, so nothing hangs off a mounted drive
/// and a rebuilt archive reads fresh without remounting.
/// </summary>
[CmdletProvider("PwrArchive", ProviderCapabilities.None)]
public sealed class ArchiveProvider : NavigationCmdletProvider, IContentCmdletProvider
{
    // The one sentence every refused write says, so the message points at
    // what works instead of only at what does not.
    private const string ReadOnlyMessage =
        "PwrArchive reads archives; it does not change them. Copy what you need out "
        + "(Save-ArchiveMember, or Get-Content for text and -AsByteStream for bytes), "
        + "or expand the whole archive with Expand-Archive (zip).";

    // Files whose unsafe-name warning has already been said: once per file,
    // not once per pipeline (the provider instance lives per pipeline).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> s_warnedFiles = new(StringComparer.Ordinal);

    private const string RootKey = "";

    #region Drive lifetime

    protected override PSDriveInfo NewDrive(PSDriveInfo drive)
    {
        if (drive is null)
        {
            WriteError(new ErrorRecord(new ArgumentNullException(nameof(drive)), "NullDrive", ErrorCategory.InvalidArgument, null));
            return null!;
        }

        if (string.IsNullOrWhiteSpace(drive.Root))
        {
            WriteError(new ErrorRecord(
                new ArgumentException("A PwrArchive drive needs -Root: the archive file to read."),
                "NoRoot", ErrorCategory.InvalidArgument, drive));
            return null!;
        }

        // Resolve a relative root against the caller's location: the mount
        // remembers the file, not the current directory it was typed from.
        string archivePath = SessionState.Path.GetUnresolvedProviderPathFromPSPath(drive.Root);

        if (!ArchiveProbe.IsArchive(archivePath))
        {
            WriteError(new ErrorRecord(
                new ArgumentException($"{archivePath} is not a container PwrArchive reads (zip, tar, tar.gz/tgz, or a bare gz). Test-Archive checks a file."),
                "NotAnArchive", ErrorCategory.InvalidArgument, drive));
            return null!;
        }

        return new ArchiveDriveInfo(drive, archivePath);
    }

    protected override PSDriveInfo RemoveDrive(PSDriveInfo drive) => drive;

    private ArchiveDriveInfo ArchiveDrive =>
        PSDriveInfo as ArchiveDriveInfo
        ?? throw new InvalidOperationException("The PwrArchive drive is not available in this context.");

    #endregion

    #region Paths

    /// <summary>
    /// The member path a provider path names: the drive's root (the archive
    /// file path, which PowerShell hands us prepended) comes off, the rest
    /// splits on either separator and rejoins as container paths keep it.
    /// </summary>
    private string ParseMemberPath(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return RootKey;
        }

        string rest = path;
        string root = ArchiveDrive.ArchivePath;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (rest.StartsWith(root, comparison))
        {
            rest = rest[root.Length..];
        }

        string[] segments = rest.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 0 ? RootKey : string.Join('/', segments);
    }

    private static string Join(string parent, string child) =>
        parent.Length == 0
            ? child
            : parent.TrimEnd('/', '\\') + Path.DirectorySeparatorChar + child;

    private ArchiveIndex Index() => ArchiveCache.For(ArchiveDrive.ArchivePath);

    #endregion

    #region Reading

    protected override bool IsValidPath(string path) => true;

    protected override bool ItemExists(string path)
    {
        string memberPath = ParseMemberPath(path);
        return memberPath == RootKey || Index().TryGet(memberPath, out _);
    }

    protected override bool IsItemContainer(string path)
    {
        string memberPath = ParseMemberPath(path);
        if (memberPath == RootKey)
        {
            return true;
        }

        return Index().TryGet(memberPath, out ArchiveMember? member) && member!.IsContainer;
    }

    protected override bool HasChildItems(string path)
    {
        string memberPath = ParseMemberPath(path);
        if (memberPath != RootKey && (!Index().TryGet(memberPath, out ArchiveMember? member) || !member!.IsContainer))
        {
            return false;
        }

        return Index().ChildrenOf(memberPath).Count > 0;
    }

    protected override void GetItem(string path)
    {
        string memberPath = ParseMemberPath(path);
        if (memberPath == RootKey)
        {
            WriteItemObject(DescribeArchive(), path, isContainer: true);
            return;
        }

        if (Index().TryGet(memberPath, out ArchiveMember? member))
        {
            WriteItemObject(member!, path, member!.IsContainer);
        }
    }

    /// <summary>What the drive root is: the archive file, its kind, and how much is in it.</summary>
    private PSObject DescribeArchive()
    {
        ArchiveIndex index = Index();
        long bytes = 0;
        foreach (ArchiveMember member in index.ChildrenOf(RootKey))
        {
            bytes += member.Length;
        }

        var root = new PSObject();
        root.Properties.Add(new PSNoteProperty("Archive", ArchiveDrive.ArchivePath));
        root.Properties.Add(new PSNoteProperty("Kind", ArchiveCache.KindOf(ArchiveDrive.ArchivePath).ToString()));
        root.Properties.Add(new PSNoteProperty("Members", index.Count));
        root.Properties.Add(new PSNoteProperty("Bytes", bytes));
        return root;
    }

    protected override void GetChildItems(string path, bool recurse)
    {
        WarnOnceAboutUnsafeNames();
        WriteChildren(Index(), ParseMemberPath(path), path, recurse, TypeFilter());
    }

    protected override void GetChildNames(string path, ReturnContainers returnContainers)
    {
        WarnOnceAboutUnsafeNames();
        ArchiveIndex index = Index();
        ArchiveChildItemDynamicParameters? filter = TypeFilter();
        string memberPath = ParseMemberPath(path);
        foreach (ArchiveMember child in index.ChildrenOf(memberPath))
        {
            if (filter?.Matches(child.IsContainer) == false)
            {
                continue;
            }

            WriteItemObject(child.Name, Join(path, child.Name), child.IsContainer);
        }
    }

    // The engine binds the switches onto the object returned below and
    // exposes it here while the command runs, as for content parameters.
    private ArchiveChildItemDynamicParameters? TypeFilter() =>
        DynamicParameters as ArchiveChildItemDynamicParameters;

    protected override object GetChildItemsDynamicParameters(string path, bool recurse) => new ArchiveChildItemDynamicParameters();

    protected override object GetChildNamesDynamicParameters(string path) => new ArchiveChildItemDynamicParameters();

    private void WriteChildren(ArchiveIndex index, string memberPath, string path, bool recurse, ArchiveChildItemDynamicParameters? filter)
    {
        foreach (ArchiveMember child in index.ChildrenOf(memberPath))
        {
            if (filter?.Matches(child.IsContainer) == false)
            {
                // A filtered-out file still leaves its directory's recursion
                // untouched: -File asks for files wherever they sit.
                if (recurse && child.IsContainer)
                {
                    WriteChildren(index, ArchiveIndex.Combine(memberPath, child.Name), Join(path, child.Name), recurse, filter);
                }

                continue;
            }

            string childPath = Join(path, child.Name);
            WriteItemObject(child, childPath, child.IsContainer);
            if (recurse && child.IsContainer)
            {
                WriteChildren(index, ArchiveIndex.Combine(memberPath, child.Name), childPath, recurse, filter);
            }
        }
    }

    private void WarnOnceAboutUnsafeNames()
    {
        ArchiveIndex index = Index();
        if (index.UnsafeSkipped == 0 && index.UnsupportedSkipped == 0)
        {
            return;
        }

        if (!s_warnedFiles.TryAdd(ArchiveDrive.ArchivePath, 0))
        {
            return;
        }

        var reasons = new List<string>();
        if (index.UnsafeSkipped > 0)
        {
            reasons.Add($"{index.UnsafeSkipped} whose names walk out of the archive ('..' or a drive in the name)");
        }

        if (index.UnsupportedSkipped > 0)
        {
            reasons.Add($"{index.UnsupportedSkipped} that are links or devices rather than files and directories");
        }

        WriteWarning($"{ArchiveDrive.ArchivePath}: left out {string.Join("; ", reasons)}.");
    }

    #endregion

    #region Writing (refused)

    protected override void NewItem(string path, string itemTypeName, object newItemValue) =>
        throw new NotSupportedException(ReadOnlyMessage);

    protected override void RemoveItem(string path, bool recurse) =>
        throw new NotSupportedException(ReadOnlyMessage);

    protected override void SetItem(string path, object value) =>
        throw new NotSupportedException(ReadOnlyMessage);

    #endregion

    #region Content (IContentCmdletProvider)

    IContentReader IContentCmdletProvider.GetContentReader(string path)
    {
        string memberPath = ParseMemberPath(path);
        if (memberPath == RootKey || !Index().TryGet(memberPath, out ArchiveMember? member) || member is null)
        {
            throw new ItemNotFoundException($"Cannot find path '{path}' because it does not exist.");
        }

        if (member.IsContainer)
        {
            throw new ArgumentException($"'{path}' is a directory in the archive; its files have content, directories do not.");
        }

        // The engine binds the switches onto the object this instance handed
        // out for the path and exposes it here before asking for the reader
        // (the same channel FileSystemProvider reads its -Raw from). Direct
        // InvokeProvider.Content calls, like PwrZTree's viewer, carry none.
        return new ArchiveContentReader(
            ArchiveDrive.ArchivePath,
            member,
            DynamicParameters as ArchiveContentReaderDynamicParameters);
    }

    IContentWriter IContentCmdletProvider.GetContentWriter(string path) =>
        throw new NotSupportedException(ReadOnlyMessage);

    void IContentCmdletProvider.ClearContent(string path) =>
        throw new NotSupportedException(ReadOnlyMessage);

    // Returning a real object is what makes Get-Content gain -Raw,
    // -Encoding, -Delimiter and -AsByteStream on PwrArchive paths: the
    // engine offers them per provider, and null here is why they did not
    // bind. A fresh instance per path, as the binding lands on this one.
    object IContentCmdletProvider.GetContentReaderDynamicParameters(string path) => new ArchiveContentReaderDynamicParameters();

    object IContentCmdletProvider.GetContentWriterDynamicParameters(string path) => null!;

    object IContentCmdletProvider.ClearContentDynamicParameters(string path) => null!;

    #endregion
}
