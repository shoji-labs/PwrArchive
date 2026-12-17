@{
    RootModule        = 'PwrArchive.psm1'

    # Built by build.ps1 on the first import (ScriptsToProcess runs before NestedModules loads it).
    # One portable assembly: the base class library does the reading on every platform.
    NestedModules     = @('lib/PwrArchive.dll')
    ScriptsToProcess  = @('build.ps1')

    ModuleVersion     = '0.3.0' # x-release-please-version
    GUID              = '1ff73c24-d7ed-473c-bea4-c1bdd98b480c'
    Author            = 'Shoji Labs'
    CompanyName       = 'Shoji Labs'
    Copyright         = 'Copyright (C) 2026 Shoji Labs'
    Description       = 'A read-only PowerShell provider over compressed containers: mount a zip, tar, tar.gz/tgz or bare gz as a drive and browse it with Get-ChildItem, read members with Get-Content, copy files out with Save-ArchiveMember. msix, appx, vsix, nupkg, jar and the rest of the zip family open too, because they are zips.'

    # pwsh 7.6+ only; Windows PowerShell 5.1 is not supported.
    PowerShellVersion = '7.6'
    CompatiblePSEditions = @('Core')

    CmdletsToExport   = @()
    FunctionsToExport = @('Test-Archive', 'Mount-Archive', 'Dismount-Archive', 'Save-ArchiveMember')
    VariablesToExport = @()
    AliasesToExport   = @()

    PrivateData       = @{
        PSData = @{
            Tags       = @('archive', 'zip', 'tar', 'tgz', 'msix', 'provider', 'psdrive')
            ProjectUri = 'https://github.com/shoji-labs/PwrArchive'
            LicenseUri = 'https://github.com/shoji-labs/PwrArchive/blob/main/LICENSE'
        }
    }
}
