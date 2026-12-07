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
Patch "Engine\Obs\*.cs" "RunManager.Instance.EventSynchronizer.GetLocalEvent()" "Observation.ActorEvent()" 5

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

    # 2b. out-of-combat candidates from the mod's shared builder (Ai/Encoder/OocChoices.cs): card reward, rest site, potions
    $oldReward = @'
        var d = new Decision(DecisionKind.CardReward);
        // 版本 18（决策记录 210）：同一组里其余没领的奖励照样在观测里：别的卡牌奖励（选项记录与它的牌，分组区域）、药水、遗物、金币
        if (RewardsFlow.ActiveSet is { } set)
            foreach (var r in RewardsFlow.Unclaimed(set, RewardsFlow.ActiveAttempted, RewardsFlow.ActiveChoice))
            {
                d.Shown.Add((r, Zone.Offer, 0));
                if (r is CardReward other) ShowRewardCards(d, set, other);
            }
        for (int i = 0; i < cr.Cards.Count; i++) { int k = i; d.Add(ActionKind.PickCardReward, "拿 " + cr.Cards[i].Card.Id.Entry, () => cr.Resolve(k), a: cr.Cards[i].Card); }
        for (int i = 0; i < cr.Alternatives.Count; i++)
        {
            int k = cr.Cards.Count + i;
            d.Add(ActionKind.CardRewardAlt, cr.Alternatives[i].OptionId, () => cr.Resolve(k), key: Vocab.Alt(cr.Alternatives[i].OptionId));
        }
'@
    $newReward = @'
        var d = StretcherSpire.Ai.OocChoices.CardReward(cr.Cards.Select(c => c.Card).ToList(), cr.Alternatives.Select(a => a.OptionId).ToList(), k => () => cr.Resolve(k));
'@
    Patch "Engine\RunSession.cs" ($oldReward -replace "`r`n", "`n") ($newReward -replace "`r`n", "`n") 1
    Patch "Engine\RunSession.cs" "        var z = Observation.RewardZone(set, cr);`n        foreach (var c in cr.Cards) d.Shown.Add((c, z, 0));" "        StretcherSpire.Ai.OocChoices.ShowRewardCards(d, set, cr);" 1
    $oldRest = @'
        bool canSmith = opts.Any(o => o is SmithRestSiteOption && o.IsEnabled && !_failed.Contains(o));
        for (int i = 0; i < opts.Count; i++)
        {
            if (!opts[i].IsEnabled || _failed.Contains(opts[i])) continue;
            if (opts[i] is HealRestSiteOption && canSmith && RestHealInfo(Me) is { actual: 0, extra: 0 }) continue;
            int k = i;
'@
    $newRest = @'
        foreach (int i in StretcherSpire.Ai.OocChoices.RestOptions(Me, opts, o => _failed.Contains(o)))
        {
            int k = i;
'@
    Patch "Engine\RunSession.cs" ($oldRest -replace "`r`n", "`n") ($newRest -replace "`r`n", "`n") 1
    $oldPotions = @'
        foreach (var p in UsablePotions(inCombat: false))
            if (p.IsValidTarget(Me.Creature) || p.IsValidTarget(null))
                d.Add(ActionKind.UsePotion, "用 " + p.Id.Entry, () => p.EnqueueManualUse(null), a: p);
'@
    Patch "Engine\RunSession.cs" ($oldPotions -replace "`r`n", "`n") "        StretcherSpire.Ai.OocChoices.AddPotions(d, Me, p => () => p.EnqueueManualUse(null));`n" 1

    $oldRewards = @'
        var d = new Decision(DecisionKind.Rewards) { Context = pr.IsTerminal ? "战斗奖励" : "额外奖励" };
        var available = pr.Available;
        foreach (var r in available) d.Add(ActionKind.TakeReward, "领 " + RewardLabel(r), () => pr.Take(r), a: r);
        // 版本 18（决策记录 210）：每个没领的卡牌奖励的牌都亮出来，区域按它在这组奖励里的先后分到“第 1/2/3 组奖励”（同组的选项记录也在这个区域）
        foreach (var r in available) if (r is CardReward cr) ShowRewardCards(d, pr.Set, cr);
        // NeowsBones 等不许跳过（NRewardsScreen 禁用跳过按钮）：还有能领的就不能走
        if (!pr.Set.DisallowSkipping || available.Count == 0) d.Add(ActionKind.Leave, "离开", pr.Proceed);
        AddPotionActions(d);
        // 药水栏满、界面上还有没领的药水时，可以先丢一瓶腾位置（战斗结束和事件给的药水都走这个界面）
        if (!Me.HasOpenPotionSlots && pr.Set.Rewards.Any(r => r is PotionReward && !r.SuccessfullySelected))
        {
            AddPotionDiscards(d);
            // 栏满时这瓶药水领不了、不是候选，但界面上照样显示
            foreach (var r in pr.Set.Rewards) if (r is PotionReward { Potion: not null } p && !p.SuccessfullySelected) d.Shown.Add((p, Zone.Offer, 0));
        }
'@
    $newRewards = @'
        var d = StretcherSpire.Ai.OocChoices.Rewards(Me, pr.Set, pr.Available, pr.IsTerminal, r => () => pr.Take(r), pr.Proceed,
            p => () => p.EnqueueManualUse(null), (slot, p) => () => RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(
                new DiscardPotionGameAction(Me, slot, CombatManager.Instance.IsInProgress)));
'@
    Patch "Engine\RunSession.cs" ($oldRewards -replace "`r`n", "`n") ($newRewards -replace "`r`n", "`n") 1

    $oldSelect = @'
        var d = new Decision(DecisionKind.CardSelect) { Context = $"选 {min}..{max} 张，已选 {_selected.Count}", Selected = _selected.Count };
        // 升级类选牌（牌组里选牌升级、战斗中从手牌选牌升级等）：候选的对象 B 是这张牌升级后的样子（观测格式版本 9，同游戏界面的升级预览）
        bool upgradeAny = pc.Info?.Method is { } meth && meth.Contains("ForUpgrade");
        for (int i = 0; i < pc.Options.Count; i++)
        {
            if (_selected.Contains(i)) continue;
            int k = i;
            d.Add(ActionKind.SelectCard, "选 " + pc.Options[i].Id.Entry, () =>
            {
                _selected.Add(k);
                if (_selected.Count >= max) pc.Resolve(_selected.ToList());
            }, a: pc.Options[i], b: upgradeAny ? Observation.UpgradedCopy(pc.Options[i]) : null);
        }
        if (_selected.Count >= min) d.Add(ActionKind.ConfirmSelection, "确认", () => pc.Resolve(_selected.ToList()));
        // 关闭按钮（如锻造、删牌界面）：返回空集，调用方按“没选”处理
        if (cancel) d.Add(ActionKind.Leave, "取消", () => { _cancelRoom = State.CurrentRoom; pc.Resolve(Array.Empty<int>()); });
'@
    $newSelect = @'
        var d = StretcherSpire.Ai.OocChoices.CardSelect(pc, min, max, _selected, cancel, k => () =>
        {
            _selected.Add(k);
            if (_selected.Count >= max) pc.Resolve(_selected.ToList());
        }, () => pc.Resolve(_selected.ToList()), () => { _cancelRoom = State.CurrentRoom; pc.Resolve(Array.Empty<int>()); });
'@
    Patch "Engine\RunSession.cs" ($oldSelect -replace "`r`n", "`n") ($newSelect -replace "`r`n", "`n") 1

    $oldEvent = @'
        var d = new Decision(DecisionKind.Event) { Context = ev.Id.Entry };
        var opts = ev.CurrentOptions;
        for (int i = 0; i < opts.Count; i++)
        {
            if (opts[i].IsLocked || ExcludedEventOptions.Contains(opts[i].TextKey)) continue;
            int k = i;
            var opt = opts[i];
            // NEventRoom.OptionButtonClicked：“继续”类选项直接调用 Chosen，不经过同步器
            var tip = HoverObject(opt);
            if (opt.IsProceed) d.Add(ActionKind.EventOption, opt.TextKey, () => opt.Chosen(), a: opt, b: tip);
            else d.Add(ActionKind.EventOption, opt.TextKey, () => RunManager.Instance.EventSynchronizer.ChooseLocalOption(k), a: opt, b: tip);
        }
'@
    $newEvent = @'
        var d = StretcherSpire.Ai.OocChoices.Event(ev, (k, opt) => opt.IsProceed ? () => opt.Chosen()
            : () => { RunManager.Instance.EventSynchronizer.ChooseLocalOption(k); return Task.CompletedTask; });
'@
    Patch "Engine\RunSession.cs" ($oldEvent -replace "`r`n", "`n") ($newEvent -replace "`r`n", "`n") 1

    $oldShop = @'
        var d = new Decision(DecisionKind.Shop) { Context = $"金币 {Me.Gold}" };
        AddShopEntries(d, inv);
        d.Add(ActionKind.Leave, "离开", () => _roomLeft = true);
        AddPotionActions(d);   // 含 Foul Potion 扔向商人（+100 金币）
        // 药水栏满、店里有买得起的药水时，可以先丢一瓶腾位置再买
        if (!Me.HasOpenPotionSlots && inv.AllEntries.Any(e => e is MerchantPotionEntry && e.IsStocked && e.EnoughGold && !_failed.Contains(e)))
            AddPotionDiscards(d);
        // 栏满时药水不能买、不是候选，但货架上照样摆着、标着价
        if (!Me.HasOpenPotionSlots)
            foreach (var e in inv.AllEntries) if (e is MerchantPotionEntry { Model: { } p } && e.IsStocked) d.Shown.Add((p, Zone.Offer, e.Cost));
'@
    $newShop = @'
        var d = StretcherSpire.Ai.OocChoices.Shop(Me, inv, e => _failed.Contains(e), e => e is MerchantCardRemovalEntry removal
            ? async () => { if (await removal.OnTryPurchaseUnsynchronized(inv)) _failed.Clear(); else _failed.Add(removal); }
            : async () => { if (await e.OnTryPurchaseUnsynchronized(inv)) _failed.Clear(); else _failed.Add(e); },
            () => _roomLeft = true, p => () => p.EnqueueManualUse(null), (slot, p) => () => RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(
                new DiscardPotionGameAction(Me, slot, CombatManager.Instance.IsInProgress)));
'@
    Patch "Engine\RunSession.cs" ($oldShop -replace "`r`n", "`n") ($newShop -replace "`r`n", "`n") 1

    $oldEntries = @'
        foreach (MerchantEntry e in inv.AllEntries)
        {
            // 版本 19（决策记录 227）：买不起的商品不是候选，但记进观测（货架上看得到、标着价）
            if (e.IsStocked && !e.EnoughGold && !_failed.Contains(e) && e is not MerchantCardRemovalEntry { Used: true }) d.Locked.Add((EntryObject(e), e.Cost));
            if (!e.IsStocked || !e.EnoughGold || _failed.Contains(e)) continue;
            if (e is MerchantPotionEntry && !Me.HasOpenPotionSlots) continue;
            if (e is MerchantCardRemovalEntry removal)
            {
                // 删牌成功后游戏自己 SetUsed（v0.113.0 起；之前由 HeadlessFixes 补）；取消删牌也算失败，本次进店不再提供
                if (removal.Used) continue;
                d.Add(ActionKind.Buy, $"买 删牌 ({e.Cost})", async () => { if (await removal.OnTryPurchaseUnsynchronized(inv)) _failed.Clear(); else _failed.Add(removal); }, a: removal, f0: e.Cost);
                continue;
            }
            // 购买会失败但不扣钱（如有禁用药水的遗物、牌加不进牌组）；买成功后局面变了，之前失败的可以再试
            d.Add(ActionKind.Buy, $"买 {EntryLabel(e)} ({e.Cost})", async () => { if (await e.OnTryPurchaseUnsynchronized(inv)) _failed.Clear(); else _failed.Add(e); },
                  a: EntryObject(e), f0: e.Cost);
        }
'@
    $newEntries = @'
        StretcherSpire.Ai.OocChoices.ShopEntries(d, Me, inv, e => _failed.Contains(e), e => e is MerchantCardRemovalEntry removal
            ? async () => { if (await removal.OnTryPurchaseUnsynchronized(inv)) _failed.Clear(); else _failed.Add(removal); }
            : async () => { if (await e.OnTryPurchaseUnsynchronized(inv)) _failed.Clear(); else _failed.Add(e); });
'@
    Patch "Engine\RunSession.cs" ($oldEntries -replace "`r`n", "`n") ($newEntries -replace "`r`n", "`n") 1

    foreach ($f in "ObservationActor.cs", "CombatChoices.cs", "OocChoices.cs") {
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
