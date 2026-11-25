# PwrArchive

Read-only PowerShell provider over compressed containers (zip, tar, tar.gz/tgz,
bare gz; the zip-family aliases msix/appx/vsix/nupkg/jar/apk ride the zip
engine). Ships as one binary provider assembly plus four functions; the profile
submodule under `Modules/PwrArchive`.

## Decisions already made (do not relitigate)

- **BCL engines only.** No SharpCompress, no third-party codecs (user decision,
  2026-11-25). `.7z/.rar/.xz/.bz2` stay closed, even when someone asks. Whole
  zip extraction is native `Expand-Archive`; tar is `TarFile.ExtractToDirectory`.
- **Read-only.** No write-back into containers (v2 design, not yet).
- **Detection by magic bytes, never extension.**
- **Copy-Item does not cross providers** - the engine guard in
  `SessionStateContainer` refuses every cross-provider copy (verified against
  source, not folklore). Byte-faithful copy out is `Save-ArchiveMember` or
  `Get-Content -AsByteStream | Set-Content -AsByteStream`. Do not "fix" this by
  pretending Copy-Item works; README and the refusal messages say otherwise.
- **Provider dynamic parameters are how cmdlet switches arrive.** FileSystem's
  own dynamic-parameter types are internal and its reader's ctor takes a
  FileSystemProvider, so the provider publishes its own `IDynamicParameters`
  classes (`ArchiveContentReaderDynamicParameters`,
  `ArchiveChildItemDynamicParameters`) and reads the bound object from the
  instance's `DynamicParameters` property inside the provider methods. Return
  `null!` there and `-Raw`/`-Encoding`/`-Delimiter`/`-AsByteStream`/`-File`/
  `-Directory` silently stop binding on PwrArchive paths.
- PwrZTree integration is a `Viewers.psd1` `Show='Drive'` entry plus the
  provider itself; no archive code in PwrZTree.

## Layout

- `src/` - the provider: probe (magic bytes) -> containers (zip | tar | tar.gz
  | bare gz) -> `ArchiveProvider` over an `ArchiveIndex` (implied dirs,
  zip-slip rejection counted in `UnsafeSkipped`, format-unsupported entries in
  `UnsupportedSkipped`, duplicate names keep the last entry). `ArchiveCache`
  holds one index per file process-wide (PwrZTree's read lanes share it).
- `Public/` - `Test-Archive`, `Mount-Archive`, `Dismount-Archive`,
  `Save-ArchiveMember`.
- `build.ps1` - `ScriptsToProcess` build into `lib/` (gitignored) on first
  import; commit-stamped, and it warns when a live pwsh holds the previous
  build (.NET cannot unload; close or stage).
- `tests/PwrArchive.Tests` - xUnit + hosted PowerShell (Microsoft.PowerShell.SDK);
  every fixture is generated at test time (hostile zip entries, hand-spelled
  gzip FNAME headers, PAX symlinks). `dotnet test` at the root (`PwrArchive.slnx`).

## Traps learned the hard way

- `TarEntry` and `PosixTarEntry` are abstract (internal ctors); `V7TarEntry` is
  the concrete one to hand a `TarWriter`. The format enum says `Pax`, not `Posix`.
  `TarFile.CreateFromDirectory`'s third parameter is `includeBaseDirectory`.
  `GetNextEntry`'s argument is positional (`GetNextEntry(true)`).
- `Stream.Skip` and `ZipArchiveEntry.VersionMadeBy` are NOT in the stable
  net10 ref pack; do not trust the store SDK or reflection from the preview
  runtime pwsh happens to ship. Unix modes come from `ExternalAttributes >> 16`.
- GZipStream never writes an FNAME header; tests that exercise the name splice
  the header in by hand (`ArchiveFixture.CreateGzWithFname`).
- PowerShell scripts here: ASCII-only string literals, scratch-pad scripts for
  anything longer than a one-liner, `${drive}:` brace rule, `Join-Path` always.
- The smoke test (end-to-end, generated fixtures, copy-out hashes, lane mirror)
  lives at the session scratch pad `Stage-Smoke.ps1` pattern: stage a clone to
  temp and build there whenever an open pwsh holds the real `lib/`.

## Releasing

release-please owns versions (`PwrArchive.psd1` carries the
`x-release-please-version` marker); CI and Release are the shared
`shoji-labs/infrastructure` workflows. Commit subjects follow Conventional
Commits (`feat:`/`fix:`/`docs:`); `docs:`/`chore:` do not bump.
