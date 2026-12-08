using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Runs;

namespace StretcherSpire;

/// <summary>
/// 台词库 v3 (docs/danjia-voice.md, approved 2026-12-08) and 老大's notes on it: tiers by size, a very high top tier where
/// the teammates go speechless (sooner on later turns of the same combat), thresholds rolled ±20% per combat, big_intent
/// (老大 untouched, a teammate took the hit), route_boss_*, mate_hp_low, multi_kill. Banter must never change the run:
/// only <see cref="Rng"/> (not the game's RNG). Every caller is inside a try/catch that only logs.
/// </summary>
internal static partial class Banter
{
    /// <summary>The thresholds in play this combat: base value × one factor in [0.8, 1.2] per measure, so tiers never cross.</summary>
    private static class Th
    {
        internal static double Block1 = 20, Block2 = 40, Block3 = 80, BlockTop = 150, BlockWasted = 15;
        internal static int Combo = 6, Combo2 = 10, Infinite = 12, CardsTop = 25, BigDraw = 5;
        internal static double Overkill = 15, Hit1 = 30, Hit2 = 60, Hit3 = 100, HitTop = 250, Bump = 15;
        internal static int LongFight = 10, LongFight2 = 20, RoundsTop = 30, RoundsAgain = 5;
        internal static double StackTop = 99;
        internal static double Idle = 25, IdleLong = 60;
        internal static double HpHalf = 0.5, HpLow = 0.25, HpCrit = 5, MateHpLow = 0.25;
    }

    private static double Factor() => 0.8 + 0.4 * Rng.NextDouble();
    private static double Jit(double v) => v * Factor();
    private static int JitInt(double v, double f, int min) => Math.Max(min, (int)Math.Round(v * f));

    /// <summary>Rolled once per run and key (off-combat thresholds checked many times: shop_hoard, heavy_deck).</summary>
    private static readonly Dictionary<string, (string Scope, double V)> RunRolls = new();
    private static double RunJit(string key, double v)
    {
        string scope = Scope(Per.Run) ?? "";
        if (RunRolls.TryGetValue(key, out var r) && r.Scope == scope) return r.V;
        double x = Jit(v);
        RunRolls[key] = (scope, x);
        StretcherSpireMod.Note($"banter threshold {key}: {x:F0} this run");
        return x;
    }

    private static void RollThresholds()
    {
        double f = Factor();
        Th.Block1 = (double)BlockTotal * f; Th.Block2 = 40 * f; Th.Block3 = 80 * f; Th.BlockTop = 150 * f;
        Th.BlockWasted = (double)BlockWastedTotal * Factor();
        f = Factor();
        Th.Combo = JitInt(ComboCards, f, 3);
        Th.Combo2 = Math.Max(Th.Combo + 1, JitInt(10, f, 4));
        Th.Infinite = Math.Max(Th.Combo2 + 1, JitInt(InfiniteCards, f, 5));
        Th.CardsTop = Math.Max(Th.Infinite + 1, JitInt(25, f, 6));
        Th.BigDraw = JitInt(BigDrawCards, Factor(), 3);
        f = Factor();
        Th.Hit1 = BigHitMin * f; Th.Hit2 = 60 * f; Th.Hit3 = 100 * f; Th.HitTop = 250 * f;
        Th.Overkill = OverkillMin * Factor();
        Th.Bump = BumpMin * Factor();
        f = Factor();
        Th.LongFight = JitInt(LongFightRound, f, 5);
        Th.LongFight2 = Math.Max(Th.LongFight + 1, JitInt(20, f, 6));
        Th.RoundsTop = Math.Max(Th.LongFight2 + 1, JitInt(30, f, 7));
        Th.RoundsAgain = JitInt(5, Factor(), 3);
        Th.StackTop = 99 * Factor();
        f = Factor();
        Th.Idle = IdleSeconds * f; Th.IdleLong = IdleLongSeconds * f;
        Th.HpHalf = HpHalf * Factor(); Th.HpLow = HpLow * Factor(); Th.HpCrit = JitInt(5, Factor(), 3); Th.MateHpLow = HpLow * Factor();
        StretcherSpireMod.Note($"banter thresholds: block {Th.Block1:F0}/{Th.Block2:F0}/{Th.Block3:F0} top {Th.BlockTop:F0}; cards {Th.Combo}/{Th.Combo2}/{Th.Infinite} top {Th.CardsTop}; "
            + $"hit {Th.Hit1:F0}/{Th.Hit2:F0}/{Th.Hit3:F0} top {Th.HitTop:F0}; rounds {Th.LongFight}/{Th.LongFight2} top {Th.RoundsTop} again +{Th.RoundsAgain}; "
            + $"stacks top {Th.StackTop:F0}; idle {Th.Idle:F0}/{Th.IdleLong:F0} s; hp {Th.HpHalf:P0}/{Th.HpLow:P0}/{Th.HpCrit}; mate hp {Th.MateHpLow:P0}");
    }

    // ---- per-combat state ----

    private static bool _combo2Said, _hpCritSaid, _speechlessThisCombat, _enemySide, _mateLostHp, _mkArmed;
    private static readonly bool[] _blockTierSaid = new bool[4], _hitTierSaid = new bool[4];
    private static readonly HashSet<string> AbsurdSeen = new();
    private static int _roundSpeechAt = -1, _laodaLostTurn = -1, _mkCount;
    private static double _mkAt = -99;
    private static CardModel? _mkSource;
    /// <summary>HP each teammate lost in the current enemy turn (big_intent), and a bump held back until its end.</summary>
    private static readonly Dictionary<Player, decimal> EnemyTurnMateLoss = new();
    private static Player? _pendingBump;

    private static void ResetCombatV3()
    {
        _combo2Said = _hpCritSaid = _speechlessThisCombat = _enemySide = _mateLostHp = _mkArmed = false;
        Array.Clear(_blockTierSaid);
        Array.Clear(_hitTierSaid);
        AbsurdSeen.Clear();
        EnemyTurnMateLoss.Clear();
        _pendingBump = null;
        _roundSpeechAt = _laodaLostTurn = -1;
        _mkCount = 0;
        _mkSource = null;
        try { RollThresholds(); }
        catch (Exception e) { StretcherSpireMod.Note($"banter thresholds failed: {e.GetType().Name}: {e.Message}"); }
    }

    // ---- speechless (失语) ----

    /// <summary>
    /// True when <paramref name="value"/> is past the top tier of <paramref name="metric"/> (the caller then says nothing
    /// else for it). The first time in a combat the bar is <paramref name="top"/> and the line is “……”; after that the bar
    /// is half of it and the line is “（五体投地）” or “无语。”. At most one try per measure and turn. The “went speechless”
    /// state comes from the event, not from whether the dice let the line show.
    /// </summary>
    private static bool Absurd(string metric, double value, double top)
    {
        bool again = _speechlessThisCombat;
        double bar = again ? top / 2 : top;
        if (value < bar) return false;
        if (!AbsurdSeen.Add(metric + "@" + _turn)) return true;
        _speechlessThisCombat = true;
        StretcherSpireMod.Note($"banter absurd {metric} = {value:F0} (bar {bar:F0}{(again ? ", again" : "")})");
        Say(again ? "speechless_again" : "speechless", chanceScale: 2.0);
        return true;
    }

    /// <summary>Rounds: speechless at the top round, then every <see cref="Th.RoundsAgain"/> rounds (after any speechless, from long_fight_2's round).</summary>
    private static bool AbsurdRound(int r)
    {
        bool due = _roundSpeechAt < 0 ? r >= (_speechlessThisCombat ? Th.LongFight2 : Th.RoundsTop) : r - _roundSpeechAt >= Th.RoundsAgain;
        if (!due) return false;
        bool again = _speechlessThisCombat;
        _roundSpeechAt = r;
        _speechlessThisCombat = true;
        StretcherSpireMod.Note($"banter absurd rounds = {r}{(again ? ", again" : "")}");
        _ = Later(1.5, () => Say(again ? "speechless_again" : "speechless", chanceScale: 2.0));
        return true;
    }

    /// <summary>Status stacks: a power 老大 put on an enemy, or a debuff on 老大, reaching the top (only speechless, no tier lines).</summary>
    private static void Stacks(PowerModel power, Creature? applier)
    {
        Creature owner = power.Owner;
        if (owner == null || !CombatManager.Instance.IsInProgress) return;
        bool onEnemy = owner.Side == CombatSide.Enemy && IsBoss(applier);
        bool onLaoda = IsBoss(owner) && power.Type == PowerType.Debuff;
        if (onEnemy || onLaoda) Absurd("stacks", power.Amount, Th.StackTop);
    }

    /// <summary>big_hit tiers: the tier this hit reached, each once per combat.</summary>
    private static bool BigHit(double total)
    {
        int tier = total >= Th.Hit3 ? 3 : total >= Th.Hit2 ? 2 : total >= Th.Hit1 ? 1 : 0;
        if (tier == 0 || _hitTierSaid[tier]) return false;
        _hitTierSaid[tier] = Say(tier == 1 ? "big_hit" : "big_hit_" + tier);
        return true;
    }

    // ---- 小弟替老大挨打 ----

    private static void MateLostHp(Player mate, decimal delta)
    {
        _mateLostHp = true;
        if (!_enemySide) return;
        EnemyTurnMateLoss[mate] = (EnemyTurnMateLoss.TryGetValue(mate, out var d) ? d : 0) - delta;
    }

    /// <summary>
    /// Called at every turn start, before the turn counter moves: when the enemy turn just ended, big_intent if 老大 lost
    /// no HP and a teammate did (the one who lost most speaks first), else the bump held back from that turn.
    /// </summary>
    private static void EnemyTurnOver(CombatState cs)
    {
        try
        {
            if (!_enemySide || cs.CurrentSide != CombatSide.Player) return;
            bool laodaHit = _laodaLostTurn == _turn;
            Player? boss = cs.Players.FirstOrDefault(IsBoss);
            Player? hit = EnemyTurnMateLoss.Where(kv => !kv.Key.Creature.IsDead).OrderByDescending(kv => kv.Value).Select(kv => kv.Key).FirstOrDefault();
            Player? bump = _pendingBump;
            EnemyTurnMateLoss.Clear();
            _pendingBump = null;
            if (!laodaHit && hit != null && boss != null && !boss.Creature.IsDead)
            {
                Player speaker = hit;
                if (!Capped("big_intent", Per.Combat))
                {
                    _ = Later(0.8, () => SayCapped("big_intent", Per.Combat, actor: speaker));
                    return;
                }
            }
            if (bump != null && !bump.Creature.IsDead) _ = Later(0.8, () => SayCapped("bump", Per.Combat, actor: bump));
        }
        catch (Exception e) { StretcherSpireMod.Note($"banter big_intent failed: {e.GetType().Name}: {e.Message}"); }
    }

    /// <summary>mate_down_last when no other teammate is left; mate_down_safe when 老大 lost no HP this turn; else mate_down.</summary>
    internal static string MateDownTrigger(Player mate)
    {
        if (!OtherMateAlive(mate)) return "mate_down_last";
        bool laodaFine = _laodaLostTurn != _turn && mate.RunState.Players.Any(p => IsBoss(p) && !p.Creature.IsDead);
        return laodaFine && _rows.ContainsKey("mate_down_safe") ? "mate_down_safe" : "mate_down";
    }

    // ---- multi_kill ----

    /// <summary>老大 kills ≥2 (≥3) enemies with one card (minions not counted): one line shortly after, once per combat.</summary>
    private static void MultiKill(Creature creature, CardModel source)
    {
        if (creature.IsSecondaryEnemy) return;
        double now = Now;
        if (source == _mkSource && now - _mkAt < 1.5) _mkCount++;
        else { _mkSource = source; _mkCount = 1; _mkArmed = false; }
        _mkAt = now;
        if (_mkCount < 2 || _mkArmed || Capped("multi_kill", Per.Combat)) return;
        _mkArmed = true;
        int combat = _combatId;
        _ = Later(0.8, () =>
        {
            if (combat != _combatId) return;
            SayCapped(_mkCount >= 3 ? "multi_kill_3" : "multi_kill", Per.Combat, capKey: "multi_kill");
        });
    }

    // ---- map ----

    /// <summary>route_boss_* (once per act): the second Boss of a double-Boss act, else this act's Boss, else the general line.</summary>
    private static void RouteBoss(MapPoint point)
    {
        RunState? rs = Run;
        if (rs == null) return;
        if (rs.Map?.SecondBossMapPoint != null && ReferenceEquals(point, rs.Map.SecondBossMapPoint))
        {
            SayCapped("route_boss_second", Per.Act, overlay: true);
            return;
        }
        string id = rs.Act?.BossEncounter?.Id.Entry ?? "?";
        string t = "route_boss_" + id;
        bool known = _rows.ContainsKey(t);
        StretcherSpireMod.Note($"banter route_boss: boss {id}{(known ? "" : " (no line, general one)")}");
        SayCapped(known ? t : "route_boss_near", Per.Act, capKey: "route_boss_near", overlay: true);
    }

    /// <summary>True while the map screen is open (bubbles then come from the panel, on the layer above the map).</summary>
    private static bool MapOpen
    {
        get
        {
            try { return NRun.Instance?.GlobalUi?.MapScreen is { } ms && GodotObject.IsInstanceValid(ms) && ms.IsOpen; }
            catch { return false; }
        }
    }
}
