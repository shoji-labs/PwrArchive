using System.Management.Automation;

namespace PwrArchive;

/// <summary>
/// The switches Get-ChildItem gains on a PwrArchive path. -File and
/// -Directory are not cmdlet parameters but the FileSystem provider's
/// dynamic ones, so a provider that wants them honored (and PwrZTree's file
/// window filters by them) has to publish and read them itself, the same way
/// <see cref="ArchiveContentReaderDynamicParameters"/> carries Get-Content's
/// switches.
/// </summary>
public sealed class ArchiveChildItemDynamicParameters : IDynamicParameters
{
    /// <summary>The switches are this object's own properties.</summary>
    public object GetDynamicParameters() => this;

    /// <summary>List only the files, not the directories.</summary>
    [Parameter]
    public SwitchParameter File { get; set; }

    /// <summary>List only the directories, not the files.</summary>
    [Parameter]
    public SwitchParameter Directory { get; set; }

    /// <summary>
    /// Whether this kind of member passes the switches: -File keeps files,
    /// -Directory keeps directories, and both together (like FileSystem)
    /// keep everything.
    /// </summary>
    internal bool Matches(bool isContainer)
    {
        if (File.IsPresent && Directory.IsPresent)
        {
            return true;
        }

        return File.IsPresent ? !isContainer : !Directory.IsPresent || isContainer;
    }
}
