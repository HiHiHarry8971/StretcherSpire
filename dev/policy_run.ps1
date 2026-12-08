# Headless end-to-end check of the C# decision chain (dev/PolicyRun/PolicyDriver.cs): links a patched engine, builds it
# and plays A10 runs (Ironclad unless -Character/-Format say otherwise) on seeds of upstream seeds/R1.json, choosing every action with out/onnx/ironclad.onnx.
#
#   powershell -File dev\policy_run.ps1 -First 0 -Count 3 -Out out\policy\golden.jsonl     # the golden seeds
#   powershell -File dev\policy_run.ps1 -First 0 -Count 30 -Out out\policy\r1_30.jsonl -NoBuild
#   .venv\Scripts\python.exe -I dev\policy_run_check.py out\policy\golden.jsonl            # compare with the golden actions
param(
    [int]$First = 0,
    [int]$Count = 3,
    [string]$Out = "out\policy\run.jsonl",
    [switch]$NoBuild,
    [switch]$EncodeAll,
    [string]$Model = "out\onnx\ironclad.onnx",
    [string]$Character = "IRONCLAD",
    [int]$Format = 28
)
$ErrorActionPreference = "Stop"
$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$up = Join-Path $root "upstream\AlphaDefect-Public\game-v0.114.0"
$engine = Join-Path $up "engine\Sts2HeadlessP"
$dotnet = Join-Path $root ".tools\dotnet\dotnet.exe"
if (-not $NoBuild) {
    & (Join-Path $root "scripts\link_encoder.ps1") -WholeEngine -Dest $engine
    & $dotnet build $engine -c Release -v q -nologo "-p:Sts2GameVersion=v0.114.0" "-p:Sts2GameDir=$root\.local\game\v0.114.0"
    if ($LASTEXITCODE -ne 0) { throw "engine build failed" }
}
New-Item -ItemType Directory -Force (Split-Path (Join-Path $root $Out)) | Out-Null
$extra = @("--character", $Character, "--format", $Format)
if ($EncodeAll) { $extra += "--encode-all" }
& $dotnet (Join-Path $engine "bin\Release\net9.0\Sts2Headless.dll") policy (Join-Path $root $Model) `
    (Join-Path $up "..\seeds\R1.json") $First $Count (Join-Path $root $Out) @extra
