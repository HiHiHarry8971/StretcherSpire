using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace StretcherSpire;

/// <summary>
/// 台词库 v2 (docs/danjia-voice.md, approved 2026-12-08): the timings added in 0.0.18. Caps per combat, act, run or
/// room are kept here; every line still goes through <see cref="Say"/> (talk probability, 8 s cooldown, one roll per
/// moment). Hooks were read from the v0.114.0 code. Every hook only logs on failure.
/// </summary>
internal static partial class Banter
{
    // base values; the ones used in play are rolled ±20% (Th in BanterV3.cs)
    private const int ComboCards = 6, BigDrawCards = 5, CrowdEnemies = 3, LongFightRound = 10, HoardGold = 300, HeavyDeckCards = 30;
    private const decimal BlockWastedTotal = 15;
    private const int OverkillMin = 15, BigHitMin = 30, BumpMin = 15;
    private const double IdleLongSeconds = 60, MapIdleSeconds = 60, HpLow = 0.25, HpHalf = 0.5;

    internal enum Per { Combat, Act, Run, Room }

    private static int _combatId, _roomId, _drawsThisTurn;
    private static bool _comboSaid, _blockWastedSaid, _idleLongSaid, _hpLowSaid, _hpHalfSaid, _bossHalfSaid,
        _overkillSaid, _openingTaken, _openingArmed, _bossLostHp, _lastEnemyKillByLaoda;
    private static double _laodaBackAt = -99, _mapVoteAt = -99;
    private static int _mapWatchGen;
    internal static bool BoughtInShop;
    private static (int Deck, int Relics, int Gold, int Potions, int MaxHp, int Hp)? _eventStart;
    private static HashSet<CardModel>? _deckBefore;
    /// <summary>key → (scope, times said in that scope)</summary>
    private static readonly Dictionary<string, (string Scope, int N)> Caps = new();

    internal static bool Coin() => Rng.NextDouble() < 0.5;

    private static void ResetCombatV2()
    {
        _combatId++;
        _comboSaid = _blockWastedSaid = _idleLongSaid = _hpLowSaid = _hpHalfSaid = _bossHalfSaid = false;
        _overkillSaid = _openingTaken = _openingArmed = _bossLostHp = _lastEnemyKillByLaoda = false;
        _drawsThisTurn = 0;
        ResetCombatV3();
    }

    private static RunState? Run => RunManager.Instance.DebugOnlyGetState();
    private static RoomType? CurrentRoomType => Run?.CurrentRoom?.RoomType;

    private static string? Scope(Per per)
    {
        RunState? rs = Run;
        return per switch
        {
            Per.Combat => "c" + _combatId,
            Per.Room => "m" + _roomId,
            Per.Act => rs == null ? null : $"r{RunKey(rs)}a{rs.CurrentActIndex}",
            _ => rs == null ? null : $"r{RunKey(rs)}",
        };
    }

    /// <summary>The run's seed (0.1.0): the same after Save & Quit and Continue, so per-act and per-run caps survive a reload.</summary>
    private static string RunKey(RunState rs)
    {
        try { if (rs.Rng?.StringSeed is { Length: > 0 } seed) return seed; } catch { }
        return RuntimeHelpers.GetHashCode(rs).ToString();
    }

    private static int Count(string key, Per per)
    {
        string? scope = Scope(per);
        return scope != null && Caps.TryGetValue(key, out var c) && c.Scope == scope ? c.N : 0;
    }

    private static void Bump(string key, Per per)
    {
        string? scope = Scope(per);
        if (scope != null) Caps[key] = (scope, Count(key, per) + 1);
    }

    private static bool Capped(string key, Per per, int max = 1) => Count(key, per) >= max;

    /// <summary><see cref="Say"/> at most <paramref name="max"/> times per <paramref name="per"/> (only shown lines count).</summary>
    internal static bool SayCapped(string trigger, Per per, int max = 1, string? capKey = null, bool overlay = false, Player? actor = null, double chanceScale = 1.0)
    {
        string key = capKey ?? trigger;
        if (Scope(per) == null || Capped(key, per, max)) return false;
        if (!Say(trigger, overlay: overlay, actor: actor, chanceScale: chanceScale)) return false;
        Bump(key, per);
        return true;
    }

    // ---- combat ----

    /// <summary>long_fight at round ~10, long_fight_2 at ~20, speechless from ~30 (again every ~5 rounds after that).</summary>
    private static void LongFight(CombatState cs)
    {
        if (cs.CurrentSide != CombatSide.Player) return;
        int r = cs.RoundNumber;
        if (AbsurdRound(r)) return;
        if (r == Th.LongFight2) _ = Later(1.5, () => SayCapped("long_fight_2", Per.Combat));
        else if (r == Th.LongFight) _ = Later(1.5, () => SayCapped("long_fight", Per.Combat));
    }

    /// <summary>
    /// Opening line (台词库 v2), once per combat after the tactic question: only when party_start, tactic_*, boss_start
    /// or a character line did not speak. Order: elite_start > crowd > formation (once per act) > monster_start (≤2 per act).
    /// </summary>
    internal static void Opening(CombatState cs)
    {
        try
        {
            if (_openingArmed || cs.RoundNumber != 1) return;
            _openingArmed = true;
            int combat = _combatId;
            _ = Later(2.5, () =>
            {
                if (combat != _combatId || _openingTaken || !CombatManager.Instance.IsInProgress) return;
                RoomType? type = CurrentRoomType;
                if (type == RoomType.Boss) return;
                if (type == RoomType.Elite) { Say("elite_start"); return; }
                if (cs.Enemies.Count(e => e.IsAlive) >= CrowdEnemies) { Say("crowd"); return; }
                if (!Capped("formation", Per.Act)) { SayCapped("formation", Per.Act); return; }
                if (type == RoomType.Monster) SayCapped("monster_start", Per.Act, 2);
            });
        }
        catch (Exception e) { StretcherSpireMod.Note($"banter opening failed: {e.GetType().Name}: {e.Message}"); }
    }

    /// <summary>hp_low (≤25%) before hp_half (&lt;50%), each once per combat; true when this hit was used for one of them.</summary>
    private static bool BossHpLine(Creature boss)
    {
        if (boss.MaxHp <= 0) return false;
        double ratio = (double)boss.CurrentHp / boss.MaxHp;
        if (!_hpCritSaid && boss.CurrentHp <= Th.HpCrit)
        {
            // hp_crit (台词库 v3): a few HP left, before hp_low and hp_half
            _hpCritSaid = Say("hp_crit");
            if (_hpCritSaid) _hpLowSaid = _hpHalfSaid = true;
            return true;
        }
        if (!_hpLowSaid && ratio <= Th.HpLow)
        {
            _hpLowSaid = Say("hp_low");
            if (_hpLowSaid) _hpHalfSaid = true;
            return true;
        }
        if (!_hpHalfSaid && ratio < Th.HpHalf)
        {
            _hpHalfSaid = Say("hp_half");
            return true;
        }
        return false;
    }

    /// <summary>Damage to a teammate (bump) or to an enemy (overkill, big_hit by 老大; boss_half).</summary>
    private static void OnOtherHurt(Creature target, DamageResult result, Creature? dealer, CardModel? cardSource)
    {
        if (target.Player is { } mate && IsMate(mate))
        {
            if (target.IsDead || result.UnblockedDamage <= 0) return;
            // mate_hp_low (台词库 v3) first: the more specific line takes the moment
            if (target.MaxHp > 0 && target.CurrentHp <= target.MaxHp * Th.MateHpLow && !Capped("mate_hp_low", Per.Combat)
                && SayCapped("mate_hp_low", Per.Combat, actor: mate)) return;
            if (result.UnblockedDamage < Th.Bump) return;
            // in the enemy turn bump waits for the turn's end, where big_intent goes first (BanterV3.cs)
            if (_enemySide) { _pendingBump ??= mate; return; }
            SayCapped("bump", Per.Combat, actor: mate);
            return;
        }
        if (target.Side != CombatSide.Enemy) return;
        bool byLaoda = IsBoss(dealer) || IsBoss(cardSource?.Owner);
        if (byLaoda && Absurd("hit", (double)result.TotalDamage, Th.HitTop)) return;
        if (byLaoda && !_overkillSaid && result.OverkillDamage >= Th.Overkill) { _overkillSaid = Say("overkill"); return; }
        if (byLaoda && BigHit((double)result.TotalDamage)) return;
        if (!_bossHalfSaid && !target.IsDead && CurrentRoomType == RoomType.Boss && target.CurrentHp * 2 <= target.MaxHp
            && target.CombatState is { } cs && cs.Enemies.Where(e => e.IsAlive).All(e => e.MaxHp <= target.MaxHp))
            _bossHalfSaid = Say("boss_half");
    }

    private static bool NoEnemyAttacks(Player boss)
    {
        var enemies = boss.Creature.CombatState?.Enemies.Where(e => e.IsAlive).ToList();
        return enemies is { Count: > 0 } && enemies.All(e => e.Monster is { } m && !m.IntendsToAttack);
    }

    internal static void OnCardDrawn(CardModel card, bool fromHandDraw)
    {
        if (fromHandDraw || !IsBoss(card.Owner)) return;
        _drawsThisTurn++;
        if (_drawsThisTurn == Th.BigDraw) SayCapped("big_draw", Per.Combat);
    }

    internal static void OnEnemyDeath(Creature creature, CardModel? source)
    {
        _lastEnemyKillByLaoda = source != null && IsBoss(source.Owner);
        if (!_lastEnemyKillByLaoda) return;
        MultiKill(creature, source!);
        RoomType? type = CurrentRoomType;
        // the last enemy of a Boss fight: boss_kill comes at CombatWon instead
        if (type == RoomType.Boss && creature.CombatState is { } cs && cs.Enemies.All(e => e == creature || !e.IsAlive)) return;
        Say(type == RoomType.Elite && Coin() ? "kill_elite" : "kill");
    }

    internal static void OnLaodaDown()
    {
        if (!Team.Active || !Team.Teammates().Any(m => !m.Creature.IsDead)) return;
        Say("laoda_down");
    }

    /// <summary>False only when 老大 is alive and no other teammate is: then mate_down_last instead of mate_down.</summary>
    internal static bool OtherMateAlive(Player mate) => Team.Teammates().Any(m => m != mate && !m.Creature.IsDead)
        || !mate.RunState.Players.Any(p => IsBoss(p) && !p.Creature.IsDead);

    internal static void OnLaodaBack()
    {
        if (!Team.Active) return;
        _laodaBackAt = Now;
        _ = Later(1.5, () => Say("laoda_back", overlay: true));
    }

    internal static bool LaodaIsDown(Player mate) => mate.RunState.Players.Any(p => IsBoss(p) && p.Creature.IsDead);
    internal static bool LaodaBackRecently => Now - _laodaBackAt < 5.0;

    internal static void OnCombatWon(CombatRoom room)
    {
        if (!Team.Active) return;
        if (room.RoomType == RoomType.Boss)
        {
            if (_lastEnemyKillByLaoda) _ = Later(1.0, () => Say("boss_kill", overlay: true));
            return;
        }
        Player? boss = Run?.Players.FirstOrDefault(IsBoss);
        if (boss == null || boss.Creature.IsDead || _bossLostHp) return;
        // 老大 untouched but a teammate lost HP: combat_clean_mate instead (台词库 v3), same cap
        string t = _mateLostHp && _rows.ContainsKey("combat_clean_mate") ? "combat_clean_mate" : "combat_clean";
        _ = Later(1.0, () => SayCapped(t, Per.Act, capKey: "combat_clean", overlay: true));
    }

    internal static void OnHpChanged(Creature creature, decimal delta)
    {
        if (delta >= 0) return;
        if (!IsBoss(creature))
        {
            if (creature.Player is { } mate && IsMate(mate) && CombatManager.Instance.IsInProgress) MateLostHp(mate, delta);
            return;
        }
        if (CombatManager.Instance.IsInProgress) { _bossLostHp = true; _laodaLostTurn = _turn; return; }
        if (CurrentRoomType == RoomType.Event && !creature.IsDead) Say("event_hp_cost", overlay: true);
    }

    internal static void OnDebuff(PowerModel power, decimal amount, Creature? applier)
    {
        if (amount > 0) Stacks(power, applier);
        if (amount <= 0 || !IsBoss(power.Owner)) return;
        string? t = power is VulnerablePower ? "debuff_vuln" : power is WeakPower ? "debuff_weak" : null;
        if (t != null) SayCapped(t, Per.Combat, capKey: "debuff");
    }

    internal static void OnStatusCard(CardModel card, Player? creator)
    {
        if (card.Type != CardType.Status || !IsBoss(card.Owner) || IsBoss(creator)) return;
        SayCapped("status_card", Per.Combat);
    }

    internal static void OnCurseToDeck(CardModel card)
    {
        if (card.Type != CardType.Curse || !IsBoss(card.Owner) || !Team.Active) return;
        if (CurrentRoomType == RoomType.Event && !CombatManager.Instance.IsInProgress) Say("event_curse", overlay: true);
        else SayCapped("curse", Per.Act, overlay: true);
    }

    // ---- rooms, map, acts ----

    internal static void OnRoomEntered(AbstractRoom room)
    {
        _roomId++;
        if (!Team.Active) return;
        Player? boss = Run?.Players.FirstOrDefault(IsBoss);
        switch (room.RoomType)
        {
            case RoomType.Elite:
                Bump("elite_room", Per.Act);
                break;
            case RoomType.Event:
                if (boss != null)
                    _eventStart = (boss.Deck.Cards.Count, boss.Relics.Count, boss.Gold, boss.Potions.Count(), boss.Creature.MaxHp, boss.Creature.CurrentHp);
                _ = Later(1.0, () => SayCapped("event_enter", Per.Act, overlay: true));
                break;
            case RoomType.Shop:
                BoughtInShop = false;
                bool broke = false;
                if (boss != null && room is MerchantRoom)
                {
                    var stocked = RunManager.Instance.MerchantSynchronizer.GetLocalInventory().AllEntries.Where(e => e.IsStocked).ToList();
                    broke = stocked.Count > 0 && stocked.All(e => !e.EnoughGold);
                    StretcherSpireMod.Note($"banter shop: 老大 has {boss.Gold} gold, cheapest {(stocked.Count == 0 ? "-" : stocked.Min(e => e.Cost).ToString())}, broke={broke}");
                }
                _ = Later(1.0, () => Say(broke ? "shop_broke" : "shop_enter", overlay: true));
                break;
            case RoomType.RestSite:
                _ = Later(1.5, () => Say("rest_enter"));
                break;
        }
    }

    internal static void OnBossBought()
    {
        BoughtInShop = true;
        SayCapped("shop_buy", Per.Room, overlay: true);
    }

    /// <summary>The proceed button (RunManager.Proceed): leaving a shop or an event.</summary>
    internal static void OnProceed()
    {
        if (!Team.Active) return;
        Player? boss = Run?.Players.FirstOrDefault(IsBoss);
        if (boss == null) return;
        switch (CurrentRoomType)
        {
            case RoomType.Shop:
                if (boss.Gold >= RunJit("shop_hoard", HoardGold) && !Capped("shop_hoard", Per.Act)) SayCapped("shop_hoard", Per.Act, overlay: true);
                else if (!BoughtInShop) SayCapped("shop_leave_none", Per.Act, overlay: true);
                break;
            case RoomType.Event:
                if (_eventStart is { } s && boss.Deck.Cards.Count == s.Deck && boss.Relics.Count == s.Relics && boss.Gold <= s.Gold
                    && boss.Potions.Count() <= s.Potions && boss.Creature.MaxHp <= s.MaxHp && boss.Creature.CurrentHp <= s.Hp)
                    SayCapped("event_nothing", Per.Act, overlay: true);
                break;
        }
    }

    /// <summary>老大 voted for a map node (FollowMapVote): route_* lines, elite_pick, route_boss_* (台词库 v3).</summary>
    internal static void OnMapVote(MapPoint point)
    {
        _mapVoteAt = Now;
        switch (point.PointType)
        {
            case MapPointType.Boss: RouteBoss(point); break;
            case MapPointType.Elite:
                if (Count("elite_room", Per.Act) >= 1 && !Capped("route_elite_again", Per.Act)) SayCapped("route_elite_again", Per.Act, overlay: true);
                else Say("elite_pick", overlay: true);
                break;
            // 0.1.0: about RouteUnknownChance overall (at talk=normal), at most once per act
            case MapPointType.Unknown: SayCapped("route_unknown", Per.Act, overlay: true, chanceScale: RouteUnknownChance / 0.45); break;
            case MapPointType.Shop: SayCapped("route_shop", Per.Act, overlay: true); break;
            case MapPointType.RestSite: SayCapped("route_rest", Per.Act, overlay: true); break;
            case MapPointType.Treasure: SayCapped("route_treasure", Per.Act, overlay: true); break;
        }
    }

    /// <summary>map_idle: the map opened to travel and 老大 votes for nothing for <see cref="MapIdleSeconds"/> (once per act).</summary>
    internal static void OnMapOpened(NMapScreen screen)
    {
        if (!Team.Active || Switches.Talk == "off" || Capped("map_idle", Per.Act)) return;
        int gen = ++_mapWatchGen;
        _ = MapWatch(screen, gen, Jit(MapIdleSeconds));
    }

    private static async System.Threading.Tasks.Task MapWatch(NMapScreen screen, int gen, double idleSeconds)
    {
        try
        {
            double start = Now, idle = 0;
            while (true)
            {
                await Team.Delay(1.0);
                if (gen != _mapWatchGen || !Team.Active || !GodotObject.IsInstanceValid(screen) || !screen.IsOpen || _mapVoteAt >= start) return;
                if (((SceneTree)Engine.GetMainLoop()).Paused) continue;
                idle += 1.0;
                if (idle < idleSeconds) continue;
                SayCapped("map_idle", Per.Act, overlay: true);
                return;
            }
        }
        catch (Exception e) { StretcherSpireMod.Note($"banter map_idle failed: {e.GetType().Name}: {e.Message}"); }
    }

    /// <summary>act_start (acts 2+, once per act); in the last act act_final (once per run) instead.</summary>
    internal static void OnActEntered(IRunState rs)
    {
        int act = rs.CurrentActIndex;
        if (act <= 0 || !Team.Active) return;
        bool last = act == rs.Acts.Count - 1;
        // per-act line (台词库 v3) half the time, else the general one; same caps
        string id = "act_start_" + rs.Act.Id.Entry;
        StretcherSpireMod.Note($"banter act entered: {rs.Act.Id.Entry} (index {act})");
        string t = _rows.ContainsKey(id) && Coin() ? id : last ? "act_final" : "act_start";
        _ = Later(2.0, () => { if (last) SayCapped(t, Per.Run, capKey: "act_final", overlay: true); else SayCapped(t, Per.Act, capKey: "act_start", overlay: true); });
    }

    // ---- rewards ----

    internal static void SnapDeck(Player player)
    {
        if (IsBoss(player)) _deckBefore = player.Deck.Cards.ToHashSet();   // a teammate's reward must not wipe 老大's snapshot
    }

    internal static void OnRewardTaken(Player player, Reward reward)
    {
        if (!Team.Active) return;
        bool boss = IsBoss(player);
        switch (reward)
        {
            case CardReward when boss:
                CardModel? got = _deckBefore == null ? null : player.Deck.Cards.FirstOrDefault(c => !_deckBefore.Contains(c));
                _deckBefore = null;
                if (got == null) return;   // an alternative to a card (or nothing new in the deck)
                if (player.Deck.Cards.Count >= RunJit("heavy_deck", HeavyDeckCards) && !Capped("heavy_deck", Per.Run)) SayCapped("heavy_deck", Per.Run, overlay: true);
                else if (got.Rarity == CardRarity.Rare) Say("card_rare", overlay: true);
                else Say("card", overlay: true, chanceScale: 0.5);
                break;
            case RelicReward rr:
                RelicModel? relic = rr.ClaimedRelic ?? rr.Relic;
                if (boss) Say(relic?.Rarity == RelicRarity.Rare ? "relic_rare" : "relic", overlay: true);
                else if (IsMate(player)) Say("mate_relic", overlay: true, actor: player);
                break;
            case GoldReward when boss:
                SayCapped("gold", Per.Act, overlay: true);
                break;
        }
    }

    internal static void OnPotionFull(Player player)
    {
        if (IsBoss(player) && Team.Active) SayCapped("potion_full", Per.Act, overlay: true);
    }

    internal static void OnMaxHpUp(Creature creature, decimal amount)
    {
        if (amount > 0 && IsBoss(creature) && Team.Active) SayCapped("max_hp_up", Per.Act, overlay: !CombatManager.Instance.IsInProgress);
    }

    internal static void OnHeal(Creature creature, decimal amount)
    {
        if (amount <= 0 || !IsBoss(creature) || !Team.Active || creature.IsDead || creature.CurrentHp >= creature.MaxHp) return;
        if (!CombatManager.Instance.IsInProgress && CurrentRoomType == RoomType.Event) Say("event_heal", overlay: true);
    }

    // ---- campfire (campfire-storyboard §9), called from CampfireScene ----

    /// <summary>route_unknown: chance of the line at talk=normal (scaled like every other line by the talk setting).</summary>
    private const double RouteUnknownChance = 0.35;
    /// <summary>campfire_drool only from this rest site of the act on; {N} in its text is the rest site's number in the act.</summary>
    private const int BucketFromRestSite = 4;

    /// <summary>Rest sites visited in the current act, this one included (from the run's map history, so reloads count right).</summary>
    private static int RestSitesThisAct()
    {
        RunState? rs = Run;
        if (rs == null || rs.CurrentActIndex >= rs.MapPointHistory.Count) return 0;
        return rs.MapPointHistory[rs.CurrentActIndex].Count(e => e.MapPointType == MapPointType.RestSite);
    }

    internal static void CampfireBuilt(NRestSiteRoom room, bool zzz, bool bucket)
    {
        try
        {
            int roomId = _roomId;
            if (bucket)
            {
                int n = RestSitesThisAct();
                StretcherSpireMod.Note($"banter campfire_drool: rest site {n} of this act" + (n < BucketFromRestSite ? $", silent before the {BucketFromRestSite}th" : ""));
                if (n < BucketFromRestSite) bucket = false;
                else _bucketN = n;
            }
            if (zzz) room.GetTree().CreateTimer(5.0).Timeout += () => { try { if (roomId == _roomId && GodotObject.IsInstanceValid(room)) Say("campfire_snore"); } catch (Exception e) { StretcherSpireMod.Note("banter campfire_snore failed: " + e.Message); } };
            if (bucket) room.GetTree().CreateTimer(14.0).Timeout += () => { try { if (roomId == _roomId && GodotObject.IsInstanceValid(room)) { _fillN = CnNumber(_bucketN); try { Say("campfire_drool"); } finally { _fillN = null; } } } catch (Exception e) { StretcherSpireMod.Note("banter campfire_drool failed: " + e.Message); } };
        }
        catch (Exception e) { StretcherSpireMod.Note("banter campfire timers failed: " + e.Message); }
    }

    private static int _bucketN;
    /// <summary>Replaces {N} in the next shown line (campfire_drool); null otherwise.</summary>
    private static string? _fillN;

    private static string CnNumber(int n)
    {
        string[] d = { "零", "一", "二", "三", "四", "五", "六", "七", "八", "九" };
        if (n < 0 || n >= 100) return n.ToString();
        if (n < 10) return d[n];
        return (n / 10 == 1 ? "" : d[n / 10]) + "十" + (n % 10 == 0 ? "" : d[n % 10]);
    }

    internal static void CampfireOut()
    {
        try { Say("campfire_fire_out"); }
        catch (Exception e) { StretcherSpireMod.Note("banter campfire_fire_out failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardDrawn))]
internal static class BanterCardDrawn
{
    private static void Prefix(CardModel card, bool fromHandDraw)
    {
        try { Banter.OnCardDrawn(card, fromHandDraw); }
        catch (Exception e) { StretcherSpireMod.Note("banter big_draw failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterShuffle))]
internal static class BanterShuffle
{
    private static void Prefix(Player shuffler)
    {
        try { if (Banter.IsBoss(shuffler)) Banter.SayCapped("shuffle", Banter.Per.Combat); }
        catch (Exception e) { StretcherSpireMod.Note("banter shuffle failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPowerAmountChanged))]
internal static class BanterDebuff
{
    private static void Prefix(PowerModel power, decimal amount, Creature? applier)
    {
        try { Banter.OnDebuff(power, amount, applier); }
        catch (Exception e) { StretcherSpireMod.Note("banter debuff failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardGeneratedForCombat))]
internal static class BanterStatusCard
{
    private static void Prefix(CardModel card, Player? creator)
    {
        try { Banter.OnStatusCard(card, creator); }
        catch (Exception e) { StretcherSpireMod.Note("banter status_card failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCurrentHpChanged))]
internal static class BanterHpChanged
{
    private static void Prefix(Creature creature, decimal delta)
    {
        try { Banter.OnHpChanged(creature, delta); }
        catch (Exception e) { StretcherSpireMod.Note("banter hp changed failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterActEntered))]
internal static class BanterActEntered
{
    private static void Prefix(IRunState runState)
    {
        try { Banter.OnActEntered(runState); }
        catch (Exception e) { StretcherSpireMod.Note("banter act_start failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.Heal))]
internal static class BanterEventHeal
{
    private static void Prefix(Creature creature, decimal amount)
    {
        try { Banter.OnHeal(creature, amount); }
        catch (Exception e) { StretcherSpireMod.Note("banter event_heal failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.GainMaxHp))]
internal static class BanterMaxHp
{
    private static void Prefix(Creature creature, decimal amount)
    {
        try { Banter.OnMaxHpUp(creature, amount); }
        catch (Exception e) { StretcherSpireMod.Note("banter max_hp_up failed: " + e.Message); }
    }
}

/// <summary>A curse going into 老大's deck (every single-card and list overload of CardPileCmd.Add ends here).</summary>
[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.Add), new[] { typeof(IEnumerable<CardModel>), typeof(CardPile), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool), typeof(bool) })]
internal static class BanterCurse
{
    private static void Prefix(IEnumerable<CardModel> cards, CardPile newPile)
    {
        try
        {
            // only materialised collections: a lazy sequence must not be enumerated twice
            if (newPile?.Type != PileType.Deck || cards is not IReadOnlyCollection<CardModel> list) return;
            CardModel? curse = list.FirstOrDefault(c => c != null && c.Type == CardType.Curse);
            if (curse != null) Banter.OnCurseToDeck(curse);
        }
        catch (Exception e) { StretcherSpireMod.Note("banter curse failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Player), nameof(Player.AddPotionInternal))]
internal static class BanterPotionFull
{
    private static void Postfix(Player __instance, bool silent, PotionProcureResult __result)
    {
        try { if (!silent && __result is { success: false, failureReason: PotionProcureFailureReason.TooFull }) Banter.OnPotionFull(__instance); }
        catch (Exception e) { StretcherSpireMod.Note("banter potion_full failed: " + e.Message); }
    }
}

/// <summary>Remembers 老大's deck before a card reward is picked, so the card taken can be found (card, card_rare).</summary>
[HarmonyPatch(typeof(CardReward), "OnSelect")]
internal static class BanterDeckSnap
{
    private static void Prefix(CardReward __instance)
    {
        try { Banter.SnapDeck(__instance.Player); }
        catch (Exception e) { StretcherSpireMod.Note("banter deck snapshot failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.Proceed))]
internal static class BanterProceed
{
    private static void Prefix()
    {
        try { Banter.OnProceed(); }
        catch (Exception e) { StretcherSpireMod.Note("banter proceed failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.Open))]
internal static class BanterMapOpen
{
    private static void Postfix(NMapScreen __instance, bool isOpenedFromTopBar)
    {
        try { if (!isOpenedFromTopBar) Banter.OnMapOpened(__instance); }
        catch (Exception e) { StretcherSpireMod.Note("banter map open failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(NTreasureRoom), "OnChestButtonReleased")]
internal static class BanterChestOpen
{
    private static void Prefix()
    {
        try { if (Team.Active) Banter.Say("treasure_open", overlay: true); }
        catch (Exception e) { StretcherSpireMod.Note("banter treasure_open failed: " + e.Message); }
    }
}
