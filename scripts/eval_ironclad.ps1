# Greedy A10 Ironclad runs with the AlphaDefect paper network on the paper's R1 seeds, game v0.114.0.
#   powershell -ExecutionPolicy Bypass -File scripts\eval_ironclad.ps1 -Runs 100 -Envs 8
param([int]$Runs = 100, [int]$Envs = 8)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$env:STS2_DOTNET = "$root\.tools\dotnet\dotnet.exe"   # read by the patched sts2env/env.py
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
Push-Location "$root\upstream\AlphaDefect-Public\game-v0.114.0"
& "$root\.venv\Scripts\python.exe" -I tools/ability_test.py --character IRONCLAD `
    --ckpt ..\weights\files_v6\ironclad_ema_v24782.pt --asc 10-10 --runs $Runs `
    --seeds-file ..\seeds\R1.json --envs $Envs --device cpu --out "$root\out\ironclad_R1_$Runs" `
    --req-extra '{\"obs_format\": 28, \"loop_cut\": true, \"stall_turns\": 20}'
Pop-Location
