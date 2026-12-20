function Test-Archive {
    <#
    .SYNOPSIS
        Test whether a file is a container PwrArchive can read.
    .DESCRIPTION
        Checks the file's magic bytes (and, inside a gzip, the bytes past it)
        rather than its name, so a .dat that is a zip says true and a .7z says
        false no matter what it is called. Returns $true/$false per file.
        Accepts pipeline input, including FileInfo objects from Get-ChildItem.
    .PARAMETER Path
        One or more file paths to test. Relative paths resolve against the
        current location. Missing or unreadable files return $false.
    .EXAMPLE
        Test-Archive ./tools.zip
    .EXAMPLE
        Get-ChildItem ~/Downloads | Where-Object { $_ | Test-Archive }

    .LINK
        https://shoji-labs.github.io/docs/pwrarchive/test-archive
    #>
    [CmdletBinding(HelpUri = 'https://shoji-labs.github.io/docs/pwrarchive/test-archive')]
    [OutputType([bool])]
    param(
        [Parameter(Mandatory, Position = 0, ValueFromPipeline, ValueFromPipelineByPropertyName)]
        [Alias('FullName', 'PSPath')]
        [string[]]$Path
    )

    process {
        foreach ($item in $Path) {
            $resolved = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($item)

            if (-not (Test-Path -LiteralPath $resolved -PathType Leaf)) {
                Write-Verbose "Not a file: $resolved"
                $false
                continue
            }

            [PwrArchive.ArchiveProbe]::IsArchive($resolved)
        }
    }
}
