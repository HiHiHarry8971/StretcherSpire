# Copies AlphaDefect's observation encoder (upstream, MIT) out of the headless engine and patches it so that it can
# encode the game for any player, not only Players[0]. The copy goes to a build folder and is never committed.
#
#   -Dest <dir>        where to write the patched files
#   -WholeEngine       copy the whole headless engine (for dev\encoder_check.py and dev\policy_run.ps1), make
#                      RunSession.CombatDecision use the mod's shared candidate builder and add a "policy" mode that plays
#                      with the mod's network code (dev\PolicyRun); without it, only the encoder files
#
# Every patch states how many times its text must occur; if upstream changes and a count is off, the script fails
# instead of building something subtly different.
param(
    [Parameter(Mandatory = $true)][string]$Dest,
    [switch]$WholeEngine,
    [string]$Upstream = ""
)
$ErrorActionPreference = "Stop"
# (Windows PowerShell 5.1 has no $PSScriptRoot inside param defaults)
if (-not $Upstream) { $Upstream = Join-Path $PSScriptRoot "..\upstream\AlphaDefect-Public\game-v0.114.0\engine\Sts2Headless" }
$Upstream = (Resolve-Path $Upstream).Path
if (-not (Test-Path (Join-Path $Upstream "Engine\Observation.cs"))) { throw "upstream engine not found at $Upstream (run scripts\setup_windows.ps1)" }

if (Test-Path $Dest) { Remove-Item $Dest -Recurse -Force }
New-Item -ItemType Directory -Force $Dest | Out-Null
$Dest = (Resolve-Path $Dest).Path

if ($WholeEngine) {
    # the project, minus its build output
    robocopy $Upstream $Dest /E /XD bin obj /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "copy failed" }
    $global:LASTEXITCODE = 0
} else {
    $files = @("Engine\Observation.cs", "Engine\ObservationOracle.cs", "Engine\Decision.cs", "Engine\Vocab.cs", "AgentCardSelector.cs")
    $files += Get-ChildItem (Join-Path $Upstream "Engine\Obs") -Recurse -Filter *.cs | ForEach-Object { $_.FullName.Substring($Upstream.Length + 1) }
    $files += Get-ChildItem (Join-Path $Upstream "Engine\Compat") -Recurse -Filter *.cs | ForEach-Object { $_.FullName.Substring($Upstream.Length + 1) }
    foreach ($f in $files) {
        $to = Join-Path $Dest $f
        New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
        Copy-Item (Join-Path $Upstream $f) $to
    }
}

function Patch([string]$glob, [string]$old, [string]$new, [int]$count) {
    $found = 0
    foreach ($file in Get-ChildItem (Join-Path $Dest $glob) -Recurse -File) {
        $text = [IO.File]::ReadAllText($file.FullName)
        $n = ([regex]::Matches($text, [regex]::Escape($old))).Count
        if ($n -gt 0) {
            [IO.File]::WriteAllText($file.FullName, $text.Replace($old, $new), (New-Object Text.UTF8Encoding $false))
            $found += $n
        }
    }
    if ($found -ne $count) { throw "patch expected $count occurrence(s) of '$old' in $glob, found $found" }
}

# 1. the acting player: Observation.Actor (StretcherSpire's ObservationActor.cs), Players[0] when unset
Patch "Engine\Observation.cs" "var me = s.Players[0];" "var me = Observation.ActorOf(s);" 1
Patch "Engine\Obs\*.cs" "RunSession.State.Players[0]" "Observation.ActorOf(RunSession.State)" 7

if ($WholeEngine) {
    # 2. the headless engine builds its combat candidates with the mod's shared builder (same order, same objects)
    $oldLoop = @'
        var targets = new List<Creature?> { null };
        targets.AddRange(cs.Creatures.Where(c => c.IsAlive));
        foreach (CardModel c in PileType.Hand.GetPile(Me).Cards)
        {
            if (!c.CanPlay(out _, out _)) continue;
            foreach (var t in targets)
                if (c.CanPlayTargeting(t))
                {
                    var target = t;
                    d.Add(ActionKind.PlayCard, $"出 {c.Id.Entry}{TargetLabel(t)}", () => c.TryManualPlay(target), a: c, b: t);
                }
        }
        foreach (var p in UsablePotions(inCombat: true))
            foreach (var t in targets)
                if (p.IsValidTarget(t))
                {
                    var target = t;
                    d.Add(ActionKind.UsePotion, $"用 {p.Id.Entry}{TargetLabel(t)}", () => p.EnqueueManualUse(target), a: p, b: t);
                }
'@
    $newLoop = @'
        foreach (var ch in StretcherSpire.Ai.CombatChoices.For(Me))
        {
            var target = ch.Target;
            if (ch.Card is { } c) d.Add(ActionKind.PlayCard, ch.Label, () => c.TryManualPlay(target), a: c, b: target);
            else { var p = ch.Potion!; d.Add(ActionKind.UsePotion, ch.Label, () => p.EnqueueManualUse(target), a: p, b: target); }
        }
'@
    Patch "Engine\RunSession.cs" ($oldLoop -replace "`r`n", "`n") ($newLoop -replace "`r`n", "`n") 1
    foreach ($f in "ObservationActor.cs", "CombatChoices.cs") {
        Copy-Item (Join-Path $PSScriptRoot "..\mod\StretcherSpire\Ai\Encoder\$f") (Join-Path $Dest "Engine\$f")
    }

    # 3. the engine can pick its own actions with the mod's network code ("policy" mode, dev/PolicyRun/PolicyDriver.cs)
    New-Item -ItemType Directory -Force (Join-Path $Dest "Policy") | Out-Null
    foreach ($f in "PolicyInput.cs", "PolicyNet.cs", "EncodedObs.cs") {
        Copy-Item (Join-Path $PSScriptRoot "..\mod\StretcherSpire\Ai\$f") (Join-Path $Dest "Policy\$f")
    }
    Copy-Item (Join-Path $PSScriptRoot "..\dev\PolicyRun\PolicyDriver.cs") (Join-Path $Dest "Policy\PolicyDriver.cs")
    Patch "Sts2Headless.csproj" "</Project>" "  <ItemGroup><PackageReference Include=`"Microsoft.ML.OnnxRuntime`" Version=`"1.22.0`" /></ItemGroup>`n</Project>" 1
    Patch "Program.cs" "        switch (mode)`n        {" "        switch (mode)`n        {`n            case `"policy`": PolicyDriver.Run(pos, args); return;" 1
}
Write-Host "encoder linked into $Dest"
