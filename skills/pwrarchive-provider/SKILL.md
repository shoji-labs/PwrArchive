---
name: pwrarchive-provider
description: "Read when looking inside a zip, tar, tar.gz/tgz or bare .gz file from PowerShell without extracting it, or when the file is a zip in disguise (msix, appx, vsix, nupkg, jar, apk, epub, docx); when the user mentions PwrArchive, Mount-Archive, Test-Archive or Save-ArchiveMember; or when copying a member out of an archive drive. Covers mounting an archive as a read-only drive browsed with Get-ChildItem and Get-Content, detection by magic bytes rather than extension, why Copy-Item cannot copy out of it and what to use instead, the Get-Content and Get-ChildItem switches that work there, the formats deliberately left out (7z, rar, xz, bz2), and the build on first import. Not for creating or modifying archives: use Compress-Archive or tar."
---

# PwrArchive - an archive as a read-only drive

PwrArchive mounts a compressed container as a PSDrive, so `Set-Location`,
`Get-ChildItem`, `Get-Content` and tab completion work inside it with no
extraction.

```powershell
Mount-Archive .\tools.zip                      # drive tools: (the file's base name)
Mount-Archive .\release.tar.gz -Name rel       # or a name of your own
Get-ChildItem tools:\ -Recurse -File           # members, with sizes and dates
Get-Content tools:\docs\readme.md -Raw
Save-ArchiveMember tools:\bin\tool.exe .\out\  # byte-faithful copy out
Dismount-Archive tools
```

`Test-Archive -Path <file>` says whether PwrArchive can open a file. It reads
the magic bytes, never the extension: a `.dat` that is a zip is true, and a
`.7z` is false whatever its name.

## What opens

| Format | Engine |
|---|---|
| `.zip` and zip-based files (`.msix`, `.appx`, `.vsix`, `.nupkg`, `.jar`, `.apk`, `.epub`, `.docx`, ...) | `System.IO.Compression` |
| `.tar` | `System.Formats.Tar` |
| `.tar.gz`, `.tgz` | tar inside a gzip stream |
| bare `.gz` | the decompressed bytes as one member |

`.7z`, `.rar`, `.xz` and `.bz2` are left out on purpose: the module uses
only codecs the .NET base class library ships. Do not suggest adding them.

## Copying out: never Copy-Item

PowerShell refuses every `Copy-Item` between two different providers, so
`Copy-Item tools:\x .\` fails. Use:

- `Save-ArchiveMember <archive path> <destination>`: streaming and
  byte-faithful, takes several paths.
- `Get-Content <member> -AsByteStream | Set-Content <file> -AsByteStream`.
- The whole archive: `Expand-Archive` for a zip, `tar -xf` for a tar.

## Switches that work on archive paths

`Get-Content`: `-Raw`, `-Encoding`, `-Delimiter`, `-AsByteStream`.
`Get-ChildItem`: `-File`, `-Directory`. `-Tail` and `-Wait` stay
FileSystem-only.

## Behaviour worth knowing

- **Read-only.** Writing into a container is refused with a message.
- **Hostile entries are dropped.** Names with `..`, a drive or a root are left
  out and counted, and the provider says so once per file.
- **Nothing stays open.** Each read reopens the file, so a rebuilt archive
  reads fresh without remounting, and no handle blocks deleting it.
- **First import builds.** A clone builds `lib/` on its first import (needs
  the .NET 10 SDK once). A running pwsh keeps the build it loaded; start a new
  session after upgrading the module.
- VTree opens archives through this provider (`V` on an archive).
