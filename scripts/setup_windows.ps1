# Sets up the AlphaDefect baseline on Windows for game v0.114.0 (public beta).
# Needs: your own Slay the Spire 2 install on the public-beta branch, Python 3.12, git.
# Everything is installed inside this repository (.tools, .venv, .local, upstream); nothing goes to Program Files.
#
#   powershell -ExecutionPolicy Bypass -File scripts\setup_windows.ps1 -GameDir "D:\Games\Steam\steamapps\common\Slay the Spire 2"
param(
    [Parameter(Mandatory = $true)][string]$GameDir,
    [string]$Python = "py -3.12",
    [string]$UpstreamCommit = "51b6ccba61d181740a040be0d76874a8f72ad544",
    [switch]$SkipWeights
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$V = "v0.114.0"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"

# 1. .NET 9 SDK (Microsoft's signed install script), into .tools\dotnet
$dotnet = "$root\.tools\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) {
    New-Item -ItemType Directory -Force "$root\.tools" | Out-Null
    Invoke-WebRequest -UseBasicParsing https://dot.net/v1/dotnet-install.ps1 -OutFile "$root\.tools\dotnet-install.ps1"
    if ((Get-AuthenticodeSignature "$root\.tools\dotnet-install.ps1").Status -ne "Valid") { throw "dotnet-install.ps1 signature is not valid" }
    & powershell -NoProfile -ExecutionPolicy Bypass -File "$root\.tools\dotnet-install.ps1" -Channel 9.0 -InstallDir "$root\.tools\dotnet" -NoPath
}

# 2. Python venv with NumPy and CPU PyTorch
$py = "$root\.venv\Scripts\python.exe"
if (-not (Test-Path $py)) {
    Invoke-Expression "$Python -m venv `"$root\.venv`""
    & $py -m pip install --disable-pip-version-check -q numpy torch --index-url https://download.pytorch.org/whl/cpu
}

# 3. Upstream AlphaDefect at a pinned commit (tarball: git checkout fails on Windows, see untar_github.py)
$up = "$root\upstream\AlphaDefect-Public"
if (-not (Test-Path $up)) {
    New-Item -ItemType Directory -Force "$root\upstream" | Out-Null
    $tgz = "$root\upstream\AlphaDefect-$($UpstreamCommit.Substring(0,7)).tar.gz"
    Invoke-WebRequest -UseBasicParsing "https://codeload.github.com/hmty-CHEN/AlphaDefect-Public/tar.gz/$UpstreamCommit" -OutFile $tgz
    & $py -I "$root\scripts\untar_github.py" $tgz $up
    git -c core.autocrlf=false -C $up apply --whitespace=nowarn "$root\patches\upstream-windows-env.patch"
    if ($LASTEXITCODE -ne 0) { throw "could not apply patches\upstream-windows-env.patch" }
}

# 4. Game assemblies and localization from your own install (kept in .local, never committed)
$g = "$root\.local\game\$V"
if (-not (Test-Path "$g\sts2.dll")) {
    New-Item -ItemType Directory -Force $g | Out-Null
    Copy-Item -Recurse -Force "$GameDir\data_sts2_windows_x86_64\*" $g
    & $py -I "$up\tools\extract_pck.py" "$GameDir\SlayTheSpire2.pck" "$g\res" localization/eng/ localization/zhs/ localization/completion.json
}

# 5. Build the headless engine for v0.114.0 and run its self-check
Push-Location "$up\game-v0.114.0\engine\Sts2Headless"
& $dotnet build -c Release -p:Sts2GameVersion=$V "-p:Sts2GameDir=$g"
if ($LASTEXITCODE -ne 0) { Pop-Location; throw "engine build failed" }
& $dotnet "bin\Release\net9.0\Sts2Headless.dll" selfcheck
Pop-Location

# 6. The Ironclad network of the AlphaDefect paper (weights-v6), checksum verified
if (-not $SkipWeights) {
    $w = "$up\weights\files_v6"
    New-Item -ItemType Directory -Force $w | Out-Null
    $b = "https://github.com/hmty-CHEN/AlphaDefect-Public/releases/download/weights-v6"
    foreach ($f in "ironclad_ema_v24782.pt", "SHA256SUMS_v6.txt") { Invoke-WebRequest -UseBasicParsing "$b/$f" -OutFile "$w\$f" }
    $exp = ((Get-Content "$w\SHA256SUMS_v6.txt" | Where-Object { $_ -match "ironclad_ema_v24782" }) -split "\s+")[0].ToLower()
    $got = (Get-FileHash "$w\ironclad_ema_v24782.pt" -Algorithm SHA256).Hash.ToLower()
    if ($exp -ne $got) { throw "checksum mismatch for ironclad_ema_v24782.pt" }
}
Write-Host "Done. Run scripts\eval_ironclad.ps1 for a greedy baseline."
