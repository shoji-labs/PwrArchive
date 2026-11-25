# Load the public functions. The provider itself (ArchiveProvider) is a binary
# provider registered automatically when NestedModules loads lib/PwrArchive.dll.
$publicRoot = Join-Path $PSScriptRoot 'Public'
if (Test-Path $publicRoot) {
    Get-ChildItem -Path $publicRoot -Filter '*.ps1' | ForEach-Object {
        . $_.FullName
    }
}

Export-ModuleMember -Function 'Test-Archive', 'Mount-Archive', 'Dismount-Archive', 'Save-ArchiveMember'
