# Build the Stretcher Spire mod and copy it into <game>\mods\StretcherSpire\.
# Remove it again with -Uninstall. Only the mod's own files are copied; no game files are touched.
# Ships every character network that passed the checks (docs/characters.md) with fp16 weights
# (out\onnx\<character>.fp16w.onnx, about 39 MB each, docs/model-size.md), installed as <character>.onnx;
# -Fp32Model ships the full fp32 exports instead (about 73 MB each). A network not exported yet is skipped with a
# warning (teammates of that character then play by the simple rules); the Ironclad one is required.
param(
    [Parameter(Mandatory = $true)][string]$GameDir,
    [switch]$Uninstall,
    [switch]$Fp32Model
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
$files = "StretcherSpire.dll", "StretcherSpire.json", "banter.txt", "visuals.txt", "Microsoft.ML.OnnxRuntime.dll", "onnxruntime.dll", "onnxruntime_providers_shared.dll", "System.Numerics.Tensors.dll",
    "THIRD_PARTY_NOTICES.txt", "onnxruntime_ThirdPartyNotices.txt", "System.Numerics.Tensors_THIRD-PARTY-NOTICES.txt"
foreach ($f in $files) {
    $p = Join-Path $out $f
    if (Test-Path $p) { Copy-Item $p $target -Force } elseif ($f -notlike "onnxruntime_providers*") { throw "missing build output: $f" }
}
# The mod's own pictures for the rest site (assets\campfire_*.png, original art; docs/campfire-storyboard.md).
$art = Get-ChildItem (Join-Path $out "assets") -Filter "campfire_*.png" -ErrorAction SilentlyContinue
if (-not $art) { throw "missing build output: assets\campfire_*.png" }
New-Item -ItemType Directory -Force (Join-Path $target "assets") | Out-Null
foreach ($a in $art) { Copy-Item $a.FullName (Join-Path $target "assets") -Force }
# The character networks (made by dev\export_onnx.py; the same list as Ai\TeammatePolicy.cs Nets) and AlphaDefect's
# vocabulary, which the teammates' encoder needs.
$catalog = Join-Path $root "upstream\AlphaDefect-Public\game-v0.114.0\engine\catalog"
$nets = "ironclad", "defect", "regent", "silent", "necrobinder", "fool"
$shipped = @()
$bytes = 0
foreach ($n in $nets) {
    $model = Join-Path $root ("out\onnx\" + $(if ($Fp32Model) { "$n.onnx" } else { "$n.fp16w.onnx" }))
    if (-not (Test-Path $model)) {
        if ($n -eq "ironclad") { throw "missing $model (.venv\Scripts\python.exe dev\export_onnx.py, then dev\compress_onnx.py for the fp16 one)" }
        Write-Warning "missing $model, $n teammates will use the simple rules"
        Remove-Item (Join-Path $target "$n.onnx") -Force -ErrorAction SilentlyContinue
        continue
    }
    Copy-Item $model (Join-Path $target "$n.onnx") -Force
    $shipped += $n
    $bytes += (Get-Item $model).Length
}
$data = @((Join-Path $catalog "vocab.txt"), (Join-Path $catalog "aliases.txt"), (Join-Path $catalog "no_downside_relics.txt"))
foreach ($p in $data) {
    if (-not (Test-Path $p)) { throw "missing $p (vocabulary: scripts\setup_windows.ps1)" }
    Copy-Item $p $target -Force
}
$total = (Get-ChildItem $target -File -Recurse | Measure-Object Length -Sum).Sum
"Installed to $target (networks: $($shipped -join ', '), $([math]::Round($bytes / 1MB)) MB; whole mod folder $([math]::Round($total / 1MB)) MB)"
"Log: $env:APPDATA\SlayTheSpire2\StretcherSpire\spike.log"
