# PwrArchive

A read-only PowerShell provider over compressed containers: mount a zip, tar,
tar.gz or bare gz as a drive, and the plain shell works inside it. `Set-Location`,
`Get-ChildItem`, `Get-Content` and tab completion do not know they are reading
an archive, which is the point: nothing else had to be written to browse one.

**Documentation:** [shoji-labs.github.io/docs/pwrarchive](https://shoji-labs.github.io/docs/pwrarchive/). `Get-Help <command> -Online` opens a command's page.

Built for [VTree](https://github.com/shoji-labs/VTree) (press `V` on an archive
and it mounts through this provider) but a plain profile module on its own.

## Install

The clone builds itself on first import (`build.ps1` runs as `ScriptsToProcess`
and needs the .NET 10 SDK once). As a profile submodule:

```powershell
git submodule add git@github.com:shoji-labs/PwrArchive Modules/PwrArchive
```

## Use

```powershell
Mount-Archive ~/Downloads/tools.zip          # drive "tools:" over the zip
Get-ChildItem tools:\ -Recurse               # the members, with sizes and dates
Get-Content tools:\readme.md                 # a member, line by line
Get-Content tools:\bin\tool.exe -AsByteStream | Set-Content .\tool.exe -AsByteStream
Save-ArchiveMember tools:\bin\tool.exe .\    # the one-call byte-faithful copy out
Dismount-Archive tools
```

`Test-Archive` answers whether a file is a container PwrArchive reads, by
magic bytes rather than by name: a `.dat` that is a zip says true, a `.7z`
named like anything says false.

### What opens

| Format | How |
|---|---|
| `.zip` | `System.IO.Compression` |
| `.tar` | `System.Formats.Tar` |
| `.tar.gz`, `.tgz` | tar under a gzip stream |
| `.gz` (bare) | the decompressed bytes as a single member |
| `.msix`, `.appx`, `.vsix`, `.nupkg`, `.jar`, `.apk`, `.epub`, `.docx`, ... | they are zips; the zip engine takes them |

`.7z`, `.rar`, `.xz`, `.bz2` stay closed: PwrArchive carries no third-party
codec, only what the base class library ships.

### Get-Content switches

The provider publishes the reader switches FileSystem does, so these bind on
archive paths: `-Raw`, `-Encoding <name>`, `-Delimiter`, `-AsByteStream`.
`Get-ChildItem` gains `-File` and `-Directory`. (`-Tail`/`-Wait` stay
FileSystem's: the engine reserves them.)

### Reading is read-only

Writing into a container is refused with a message pointing at what works.
And one engine truth worth knowing: **Copy-Item does not copy across
providers** (the engine's own guard refuses it, in any provider pair). Out of
an archive the doors are `Save-ArchiveMember` (byte-faithful, streaming) and
`Get-Content -AsByteStream` / `Set-Content -AsByteStream`. Whole archive:
`Expand-Archive` for zips, `tar -xf` / `TarFile.ExtractToDirectory` for tars.

Crafted archives cannot walk out: entries whose names carry `..`, a drive or a
root are left out and counted, and the provider says so once per file.

## Development

```powershell
./build.ps1 -Force        # builds lib/PwrArchive.dll (dotnet build)
dotnet test               # unit + hosted-engine tests, fixtures are generated
```

The end-to-end smoke (generated fixtures for every format, the hostile cases,
byte-identity copy-out and a second-lane mirror) lives with the session
scratch pads; the xUnit project covers the same ground to stay honest in CI.
An open pwsh that imported the module holds the previous build: the rebuild
says so rather than fighting it.

## Design notes

- Detection is magic bytes, never extension: `PK\x03\x04`/`PK\x05\x06` zip,
  `1F 8B` gzip (peeking past it for a tar), `ustar` at 257 for tar.
- Layers: codec stream (gzip) under container (zip | tar) under provider.
  Adding a format means adding a container, not touching the provider.
- Member index per archive file, process-wide, validated against the file's
  write time and size; VTree's read lanes share it. Nothing open is kept:
  reading a member reopens the file, so a rebuilt archive reads fresh without
  remounting and no handle lingers.
- Provider dynamic parameters are the channel for the switches: the engine
  offers them per provider and binds them onto the object the provider handed
  out, exposed on the instance's `DynamicParameters` before it asks for a
  reader (the same mechanism FileSystem's `-Raw` rides).
