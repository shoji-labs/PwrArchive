function Mount-Archive {
    <#
    .SYNOPSIS
        Mount a compressed container as a PwrArchive PSDrive.
    .DESCRIPTION
        Convenience wrapper over New-PSDrive -PSProvider PwrArchive. The drive
        is read-only: browse with Get-ChildItem, read with Get-Content, save
        members out byte-identically with Save-ArchiveMember (Copy-Item does
        not cross providers; the engine refuses it). It stays mounted until
        Dismount-Archive or Remove-PSDrive (VTree logs it like any drive in
        the meantime).
    .PARAMETER Path
        Path of the container file (zip, tar, tar.gz/tgz, bare gz, msix and
        the rest of the zip family).
    .PARAMETER Name
        Drive name to create. Defaults to the file's base name without the
        container extension.
    .PARAMETER Scope
        PSDrive scope (Global, Local, Script). Defaults to Global so the drive
        outlives the calling function.
    .EXAMPLE
        Mount-Archive ~/Downloads/tools.zip
        Get-ChildItem tools:\bin
    .EXAMPLE
        Mount-Archive ./bundle.msixbundle -Name bundle

    .LINK
        https://shoji-labs.github.io/docs/pwrarchive/mount-archive
    #>
    [CmdletBinding(HelpUri = 'https://shoji-labs.github.io/docs/pwrarchive/mount-archive')]
    [OutputType([System.Management.Automation.PSDriveInfo])]
    param(
        [Parameter(Mandatory, Position = 0)]
        [string]$Path,

        [Parameter(Position = 1)]
        [string]$Name,

        [ValidateSet('Global', 'Local', 'Script')]
        [string]$Scope = 'Global'
    )

    $resolved = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)

    if (-not (Test-Archive -Path $resolved)) {
        Write-Error "'$resolved' is not a container PwrArchive reads (zip, tar, tar.gz/tgz, or a bare gz)."
        return
    }

    if (-not $Name) {
        # foo.tar.gz names the drive foo, not foo.tar: strip the container
        # extension and then the plain .tar that is left under it.
        $Name = [System.IO.Path]::GetFileNameWithoutExtension($resolved)
        if ([System.IO.Path]::GetExtension($Name) -eq '.tar') {
            $Name = [System.IO.Path]::GetFileNameWithoutExtension($Name)
        }
    }

    New-PSDrive -Name $Name -PSProvider PwrArchive -Root $resolved -Scope $Scope
}
