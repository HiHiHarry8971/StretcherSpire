# Build the Stretcher Spire mod and copy it into <game>\mods\StretcherSpire\.
# Remove it again with -Uninstall. Only the mod's own files are copied; no game files are touched.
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
# Our DLL and manifest, plus ONNX Runtime (managed + native, MIT) for running the teammates' networks.
$files = "StretcherSpire.dll", "StretcherSpire.json", "banter.txt", "visuals.txt", "Microsoft.ML.OnnxRuntime.dll", "onnxruntime.dll", "onnxruntime_providers_shared.dll", "System.Numerics.Tensors.dll"
foreach ($f in $files) {
    $p = Join-Path $out $f
    if (Test-Path $p) { Copy-Item $p $target -Force } elseif ($f -notlike "onnxruntime_providers*") { throw "missing build output: $f" }
}
# The Ironclad network (made by dev\export_onnx.py) and AlphaDefect's vocabulary, which the teammates' encoder needs.
$catalog = Join-Path $root "upstream\AlphaDefect-Public\game-v0.114.0\engine\catalog"
$data = @((Join-Path $root "out\onnx\ironclad.onnx"), (Join-Path $catalog "vocab.txt"), (Join-Path $catalog "aliases.txt"), (Join-Path $catalog "no_downside_relics.txt"))
foreach ($p in $data) {
    if (-not (Test-Path $p)) { throw "missing $p (ironclad.onnx: .venv\Scripts\python.exe dev\export_onnx.py; vocabulary: scripts\setup_windows.ps1)" }
    Copy-Item $p $target -Force
}
"Installed to $target"
"Log: $env:APPDATA\SlayTheSpire2\StretcherSpire\spike.log"
