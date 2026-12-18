# Asilo dos Doido opening checks

The opening check reads the new-game entry and its area list from the local configuration. It checks the candidate maps and reports unresolved imports separately. Backup files do not establish which map the game loaded.

## Build and run the synthetic tests

Use the .NET 9 SDK and a sibling checkout of [Demake Harness](https://github.com/Engrenagens-do-Passado/demake-harness). Run the commands from the game project's root in PowerShell. Set `$work` to a fresh private directory outside both repositories. In Sweet Storage environments, use the absolute path returned by your lease. The tests do not need a game installation.

~~~powershell
$project = (Get-Location).Path
$env:TEMP = $env:TMP = $env:TMPDIR = $work
$env:DOTNET_PROCESSOR_COUNT = '1'
dotnet build "tools/OpeningAudit/OpeningAudit.csproj" -c Release -m:1 --disable-build-servers --artifacts-path "$work/sdk"
$tool = "$work/sdk/bin/OpeningAudit/release/OpeningAudit.dll"
dotnet $tool self-test
~~~

For a different checkout layout, add `"-p:Ue3HarnessRoot=$harnessRoot"` to the build and use that checkout's CLI project below. The project references the shared C# library in `helengine.demake.unreal3`.

## Check a local installation

~~~powershell
dotnet build ../demake-harness/src/Ue3Harness/Ue3Harness.csproj -c Release -m:1 --disable-build-servers --artifacts-path "$work/shared"
$harness = "$work/shared/bin/Ue3Harness/release/ue3-harness.dll"
dotnet $harness steam --app 35140
~~~

Set `$installation` to the absolute installation directory from the manifest. Check that the download is complete. Use a new output path for every run.

~~~powershell
dotnet $tool --installation $installation --settings "$project/settings/opening-audit.json" --output "$work/opening.json"
dotnet $tool summary "$work/opening.json"
~~~

## Reading the results

The audit reads the explicit `FE_NewGame` command in `DefaultGame.ini` as Latin-1, records the line and file hash, and checks the entry package and declared areas by exact case-insensitive basename. Backup and archive candidates are listed separately. Multiple matches remain ambiguous.

Each selected package must pass signature, byte-order, 576/21 revision, expansion and table checks. The report records the reader hash and the identities, classes and hashes of candidate event, action, sequence and interpolation exports. Root package imports are listed with possible file matches. An unmatched name can refer to a native or script package. This audit does not recursively read every possible dependency.

Exit code 0 means the requested tables passed. Code 2 marks missing, ambiguous or unreadable packages. Code 1 reports invalid input or a fatal error. The area list does not establish the order of visits or their timing. The synthetic checks exercise duplicate declarations, unsafe names, backup exclusion, line provenance, event identity, truncation and neighboring versions.

Keep personal reports, game files, inputs, recordings and build artifacts out of Git.
