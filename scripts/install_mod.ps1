# Build the Stretcher Spire mod and copy it into <game>\mods\StretcherSpire\.
# Remove it again with -Uninstall. Only our own DLL and manifest are copied; no game files are touched.
param(
    [Parameter(Mandatory = $true)][string]$GameDir,
    [switch]$Uninstall
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$target = Join-Path $GameDir "mods\StretcherSpire"

if ($Uninstall) {
    if (Test-Path $target) { Remove-Item -Recurse -Force -Confirm:$false $target; "Removed $target" } else { "Not installed." }
    return
}
if (-not (Test-Path (Join-Path $GameDir "data_sts2_windows_x86_64\sts2.dll"))) { throw "sts2.dll not found under $GameDir" }

$dotnet = Join-Path $root ".tools\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) { $dotnet = "dotnet" }
$out = Join-Path $root "out\mod"
& $dotnet build (Join-Path $root "mod\StretcherSpire\StretcherSpire.csproj") -c Release "-p:Sts2GameDir=$GameDir" -o $out --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "build failed" }

New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item (Join-Path $out "StretcherSpire.dll"), (Join-Path $out "StretcherSpire.json") $target -Force
"Installed to $target"
"Log: $env:APPDATA\SlayTheSpire2\StretcherSpire\spike.log"
