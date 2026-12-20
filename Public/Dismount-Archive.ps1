function Dismount-Archive {
    <#
    .SYNOPSIS
        Remove a PwrArchive drive.
    .DESCRIPTION
        Removes a mounted archive drive (Remove-PSDrive by another name). The
        archive file is untouched: the drive only ever read it.
    .PARAMETER Name
        The drive to remove: a name, a PSDriveInfo, or pipeline input.
    .EXAMPLE
        Dismount-Archive tools
    .EXAMPLE
        Get-PSDrive -PSProvider PwrArchive | Dismount-Archive

    .LINK
        https://shoji-labs.github.io/docs/pwrarchive/dismount-archive
    #>
    [CmdletBinding(HelpUri = 'https://shoji-labs.github.io/docs/pwrarchive/dismount-archive')]
    param(
        [Parameter(Mandatory, Position = 0, ValueFromPipeline, ValueFromPipelineByPropertyName)]
        [Alias('Name')]
        [string[]]$DriveName
    )

    process {
        foreach ($drive in $DriveName) {
            Remove-PSDrive -Name $drive -Force -ErrorAction Stop
        }
    }
}
