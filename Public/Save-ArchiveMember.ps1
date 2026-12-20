function Save-ArchiveMember {
    <#
    .SYNOPSIS
        Copy a member out of a mounted archive, byte for byte.
    .DESCRIPTION
        Streams one file from a PwrArchive drive to disk without decoding it,
        the faithful way out of an archive. Copy-Item does not copy across
        providers (the engine refuses source and destination in different
        providers), so this is the way: the member's bytes go out exactly as
        the container stored them. Get-Content -AsByteStream into
        Set-Content -AsByteStream works too; this is one call.
    .PARAMETER Path
        The member inside a PwrArchive drive, e.g. tools:\bin\tool.exe.
        Pipeline input and several paths are accepted.
    .PARAMETER Destination
        A file path, or a directory to drop the member's own name into.
        Missing parent directories are created.
    .EXAMPLE
        Save-ArchiveMember tools:\bin\tool.exe .\extracted
    .EXAMPLE
        Get-ChildItem tools:\bin | Save-ArchiveMember -Destination C:\temp
    .OUTPUTS
        System.IO.FileInfo for each file saved.

    .LINK
        https://shoji-labs.github.io/docs/pwrarchive/save-archivemember
    #>
    [CmdletBinding(HelpUri = 'https://shoji-labs.github.io/docs/pwrarchive/save-archivemember')]
    [OutputType([System.IO.FileInfo])]
    param(
        [Parameter(Mandatory, Position = 0, ValueFromPipeline)]
        [Alias('FullName', 'PSPath')]
        [string[]]$Path,

        [Parameter(Mandatory, Position = 1)]
        [string]$Destination
    )

    process {
        foreach ($member in $Path) {
            # Get-Item resolves through the provider, so relative paths and
            # pipeline input from Get-ChildItem work like anywhere else.
            $item = Get-Item -LiteralPath $member -ErrorAction Stop

            if ($item.PSProvider.Name -ne 'PwrArchive') {
                Write-Error "'$member' is not in a PwrArchive drive; mount the container with Mount-Archive first."
                continue
            }

            # The item's own Path property is the member key, kept in the
            # forward slashes container names use.
            $memberPath = $item.Path

            if ($item.IsContainer) {
                Write-Error "'$member' is a directory inside the archive; save the files themselves (Get-ChildItem -Recurse -File pipes them here)."
                continue
            }

            # The drive remembers the file behind it (ArchiveDriveInfo).
            $drive = Get-PSDrive -Name $item.PSDrive.Name -ErrorAction Stop
            if (-not $drive.ArchivePath) {
                Write-Error "Drive '$($drive.Name)' does not name an archive file."
                continue
            }

            $target = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
            if (Test-Path -LiteralPath $target -PathType Container) {
                $target = Join-Path $target ([System.IO.Path]::GetFileName($memberPath.Replace([char]47, [System.IO.Path]::DirectorySeparatorChar)))
            }

            Write-Verbose "$($drive.ArchivePath):$memberPath -> $target"
            [PwrArchive.ArchiveProbe]::SaveMember($drive.ArchivePath, $memberPath, $target)

            Get-Item -LiteralPath $target
        }
    }
}
