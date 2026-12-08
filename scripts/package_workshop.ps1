# Builds the Steam Workshop upload workspace for megacrit/sts2-mod-uploader (docs/release.md) and checks it.
#   out\workshop\StretcherSpire\
#     content\        exactly the mod folder that gets uploaded (wiped and recopied every run)
#     image.png       preview (docs\art\workshop-preview.png, must be under 1 MB)
#     workshop.json   created once (visibility private); never overwritten, so your edits stay
#     mod_id.txt      written by the uploader after the first upload; never touched here
# Source: a freshly installed mod folder (scripts\install_mod.ps1 -GameDir ...), default <GameDir>\mods\StretcherSpire.
# Every file must be on the allow-list below; anything else (game DLLs, .pdb, .pck, .lib, deps.json, weights other
# than our six networks, ...) stops the script. Nothing is uploaded.
param(
    [string]$GameDir,
    [string]$Source
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if (-not $Source) {
    if (-not $GameDir) { throw "pass -GameDir <Slay the Spire 2 folder> or -Source <installed mod folder>" }
    $Source = Join-Path $GameDir "mods\StretcherSpire"
}
if (-not (Test-Path $Source)) { throw "not found: $Source (install first: scripts\install_mod.ps1 -GameDir ...)" }
$Source = (Resolve-Path $Source).Path

$required = @(
    "StretcherSpire.dll", "StretcherSpire.json", "banter.txt", "visuals.txt",
    "Microsoft.ML.OnnxRuntime.dll", "onnxruntime.dll", "System.Numerics.Tensors.dll",
    "THIRD_PARTY_NOTICES.txt", "onnxruntime_ThirdPartyNotices.txt", "System.Numerics.Tensors_THIRD-PARTY-NOTICES.txt",
    "vocab.txt", "aliases.txt", "no_downside_relics.txt", "ironclad.onnx",
    "assets\campfire_blanket.png", "assets\campfire_bucket.png", "assets\campfire_pillow.png", "assets\campfire_stretcher.png"
)
$optional = @("onnxruntime_providers_shared.dll", "defect.onnx", "regent.onnx", "silent.onnx", "necrobinder.onnx", "fool.onnx")
$allowed = $required + $optional

# 1. Allow-list check on the source.
$files = Get-ChildItem $Source -File -Recurse | ForEach-Object { $_.FullName.Substring($Source.Length + 1) }
$bad = @($files | Where-Object { $allowed -notcontains $_ })
$missing = @($required | Where-Object { $files -notcontains $_ })
if ($bad.Count) { throw "not allowed in the upload: $($bad -join ', ')" }
if ($missing.Count) { throw "missing from the mod folder: $($missing -join ', ')" }

# 2. Manifest: id, version matches the csproj and the DLL.
$manifest = Get-Content (Join-Path $Source "StretcherSpire.json") -Raw -Encoding UTF8 | ConvertFrom-Json
if ($manifest.id -ne "StretcherSpire") { throw "manifest id is '$($manifest.id)', expected StretcherSpire" }
$csproj = [xml](Get-Content (Join-Path $root "mod\StretcherSpire\StretcherSpire.csproj") -Raw)
$projVersion = @($csproj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
$dllVersion = (Get-Item (Join-Path $Source "StretcherSpire.dll")).VersionInfo.ProductVersion -replace '\+.*$', ''
"manifest $($manifest.version), csproj $projVersion, dll $dllVersion, min_game_version $($manifest.min_game_version)"
if ($manifest.version -ne $projVersion -or $dllVersion -ne $projVersion) {
    throw "versions differ: the installed mod is not a fresh build of this checkout (rerun scripts\install_mod.ps1)"
}
if ($manifest.name -match "spike" -or $manifest.description -match "(?i)spike build") {
    Write-Warning "the manifest still says 'spike' in name/description (shown in the game's mod list)"
}

# 3. Workspace.
$ws = Join-Path $root "out\workshop\StretcherSpire"
$content = Join-Path $ws "content"
if (Test-Path $content) { Remove-Item -Recurse -Force -Confirm:$false $content }
New-Item -ItemType Directory -Force (Join-Path $content "assets") | Out-Null
foreach ($f in $files) { Copy-Item (Join-Path $Source $f) (Join-Path $content $f) -Force }

$preview = Join-Path $root "docs\art\workshop-preview.png"
if (-not (Test-Path $preview)) { throw "missing $preview (.venv\Scripts\python.exe docs\art\workshop-preview.py)" }
Copy-Item $preview (Join-Path $ws "image.png") -Force
if ((Get-Item (Join-Path $ws "image.png")).Length -ge 1MB) { throw "image.png must be under 1 MB" }

$wj = Join-Path $ws "workshop.json"
if (-not (Test-Path $wj)) {
    $json = [ordered]@{
        title       = "担架尖塔 Stretcher Spire"
        description = "PASTE THE APPROVED TEXT FROM docs/workshop-text.md"
        visibility  = "private"
        changeNote  = "v$projVersion"
        tags        = @()
        dependencies = @()
        contentDescriptors = @()
    } | ConvertTo-Json -Depth 3
    [IO.File]::WriteAllText($wj, $json, (New-Object Text.UTF8Encoding $false))
    "created $wj (visibility private; fill in the description before uploading)"
} else {
    $cfg = Get-Content $wj -Raw -Encoding UTF8 | ConvertFrom-Json
    "kept $wj (visibility $($cfg.visibility), changeNote '$($cfg.changeNote)')"
}
$id = Join-Path $ws "mod_id.txt"
if (Test-Path $id) { "mod_id.txt: $((Get-Content $id -Raw).Trim()) (the uploader updates this item)" } else { "no mod_id.txt: the next upload creates a NEW Workshop item" }

# 4. Second pass on what actually landed in content\, then the listing.
$out = Get-ChildItem $content -File -Recurse
$stray = @($out | Where-Object { $allowed -notcontains $_.FullName.Substring($content.Length + 1) })
if ($stray.Count) { throw "unexpected files in content\: $($stray.FullName -join ', ')" }
""
"content\ ($($out.Count) files):"
$out | Sort-Object Length -Descending | ForEach-Object {
    "{0,10:N0} KB  {1}" -f [math]::Ceiling($_.Length / 1KB), $_.FullName.Substring($content.Length + 1)
}
$total = ($out | Measure-Object Length -Sum).Sum
"total {0:N1} MB ({1:N0} bytes)" -f ($total / 1MB), $total
"image.png {0:N0} KB" -f ((Get-Item (Join-Path $ws "image.png")).Length / 1KB)
""
"Upload (by hand): ModUploader.exe upload -w `"$ws`""
