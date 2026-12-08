using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Nodes.Vfx.Utilities;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace StretcherSpire;

/// <summary>
/// Teammate banter: lines from banter.txt (shipped next to the DLL, editable without rebuilding) shown as the game's own
/// speech bubbles over 前担 (first teammate) or 后担 (second). Frequency rules (docs/danjia-voice.md): one roll per 老大
/// action at the <see cref="Switches.Talk"/> probability, 8 s cooldown per teammate, at most one reply between them.
/// Milestones (party start, Boss, victory, defeat) skip the roll and the cooldown; the opening ones (party start, tactic,
/// Boss) are kept 3 s apart by queueing. Per-turn and per-combat caps (0.0.17, docs/banter-ideas.md §3) are kept here.
/// Every failure is logged and swallowed.
/// </summary>
internal static partial class Banter
{
    private sealed record Row(string Trigger, (int Mate, string Text)[] Parts);

    // speaker codes: 0 = 前担, 1 = 后担, Self = the teammate the trigger is about, Other = the other teammate
    private const int Self = -2, Other = -3;
    private const double Cooldown = 8.0, ActionWindow = 1.0, ReplyDelay = 2.2, Seconds = 3.0, MilestoneGap = 3.0;
    private static readonly HashSet<string> Milestones = new() { "party_start", "boss_start", "victory", "defeat", "mate_down", "mate_back", "tactic_first", "tactic_kill", "tactic_drool", "treasure_slip", "treasure_boss_win", "treasure_mate_win",
        "laoda_down", "laoda_back", "mate_down_last", "defeat_early", "mate_down_safe" };
    /// <summary>Kill-moment triggers: they share their own 1 s window so block/hurt of the same card cannot crowd them out.</summary>
    private static readonly HashSet<string> KillLike = new() { "kill", "kill_elite", "overkill", "big_hit", "big_hit_2", "big_hit_3", "speechless", "speechless_again" };
    /// <summary>Opening milestones, kept <see cref="MilestoneGap"/> apart (a later one waits; character lines "char_*" too).</summary>
    private static readonly HashSet<string> Spaced = new() { "party_start", "boss_start", "tactic_first", "tactic_kill", "tactic_drool" };
    // route_boss_* (0.1.0): once per act and the only line about this act's Boss, so no roll and no cooldown
    private static bool IsMilestone(string t) => Milestones.Contains(t) || t.StartsWith("char_", StringComparison.Ordinal)
        || t.StartsWith("route_boss_", StringComparison.Ordinal);
    private static bool IsSpaced(string t) => Spaced.Contains(t) || t.StartsWith("char_", StringComparison.Ordinal);
    private static readonly Random Rng = new(); // never the game's RNG: banter must not change the run
    private static Dictionary<string, List<Row>> _rows = new();
    private static readonly double[] LastSpoke = { -99, -99 };
    private static double _lastAction = -99, _lastKill = -99, _nextMilestoneAt = -99;
    private static CanvasLayer? _overlay;
    internal static bool PendingPartyStart;

    private static double Now => Time.GetTicksMsec() / 1000.0;

    internal static double Chance => Switches.Talk switch { "quiet" => 0.30, "chatty" => 0.60, "off" => 0.0, _ => 0.45 };

    internal static void Load()
    {
        string path = Path.Combine(ModDependencies.ModDir, "banter.txt");
        var rows = new Dictionary<string, List<Row>>();
        try
        {
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                string[] f = line.Split('|').Select(s => s.Trim()).ToArray();
                if (f.Length < 3 || f.Length % 2 == 0) { StretcherSpireMod.Note($"banter: bad line '{line}'"); continue; }
                var parts = new List<(int, string)>();
                for (int i = 1; i + 1 < f.Length; i += 2)
                {
                    int mate = f[i] switch { "前担" => 0, "后担" => 1, "自己" => Self, "另一个" => Other, _ => -1 };
                    if (mate == -1 || f[i + 1].Length == 0) { parts.Clear(); break; }
                    parts.Add((mate, f[i + 1]));
                }
                if (parts.Count == 0) { StretcherSpireMod.Note($"banter: bad line '{line}'"); continue; }
                if (!rows.TryGetValue(f[0], out var list)) rows[f[0]] = list = new List<Row>();
                list.Add(new Row(f[0], parts.ToArray()));
            }
            StretcherSpireMod.Note($"banter: {rows.Values.Sum(l => l.Count)} lines from {path}, talk={Switches.Talk}");
        }
        catch (Exception e) { StretcherSpireMod.Note($"banter: no lines ({e.GetType().Name}: {e.Message}), no bubbles"); }
        _rows = rows;
    }

    /// <summary>
    /// Entry point for every trigger. <paramref name="actor"/>: the teammate a teammate trigger is about; rows whose first
    /// speaker is 前担 or 后担 then fit only when that is the actor. <paramref name="allowDead"/> lets dead teammates speak,
    /// except a speaker written 另一个. Never throws.
    /// <paramref name="chanceScale"/> scales the roll (mate_card: 0.5). True when a line was shown (or queued, for an
    /// opening milestone that has to wait).
    /// </summary>
    internal static bool Say(string trigger, bool allowDead = false, bool overlay = false, Player? actor = null, double chanceScale = 1.0) =>
        SayCore(trigger, allowDead, overlay, actor, chanceScale, queued: false);

    private static bool SayCore(string trigger, bool allowDead, bool overlay, Player? actor, double chanceScale, bool queued)
    {
        try
        {
            if (Switches.Talk == "off" || !Team.Active || !_rows.TryGetValue(trigger, out var rows)) return false;
            List<Player> mates = Team.Teammates().ToList();
            if (mates.Count == 0) return false;
            int actorSlot = actor == null ? -1 : mates.IndexOf(actor);
            if (actor != null && actorSlot < 0) return false;
            bool milestone = IsMilestone(trigger);
            double now = Now;
            if (milestone && !queued && IsSpaced(trigger) && now < _nextMilestoneAt)
            {
                // opening milestones 3 s apart: wait for the slot instead of talking over the previous one
                double wait = _nextMilestoneAt - now;
                _nextMilestoneAt += MilestoneGap;
                StretcherSpireMod.Note($"banter [{trigger}] waits {wait:F1} s after the previous milestone");
                _openingTaken = true;
                _ = Later(wait, () => SayCore(trigger, allowDead, overlay, actor, chanceScale, queued: true));
                return true;
            }
            if (!milestone)
            {
                // one roll per action (one card can fire several hooks); kill has its own window so the frequent
                // triggers of the same moment (block, hurt) cannot crowd it out
                if (KillLike.Contains(trigger)) { if (now - _lastKill < ActionWindow) return false; _lastKill = now; }
                else { if (now - _lastAction < ActionWindow) return false; _lastAction = now; }
                if (Rng.NextDouble() >= Chance * chanceScale) return false;
            }
            int Slot(int code) => code == Self ? actorSlot : code == Other ? (actorSlot < 0 || mates.Count < 2 ? -1 : 1 - actorSlot) : code;
            bool Fits(Row r) => actor == null ? r.Parts[0].Mate >= 0 : Slot(r.Parts[0].Mate) == actorSlot;
            List<Row> ok = rows.Where(r => Fits(r) && r.Parts.Select((p, i) => (p, i))
                .All(t => (milestone && t.i > 0) || Ready(mates, Slot(t.p.Mate), t.p.Mate != Other && allowDead, milestone, now))).ToList();
            if (ok.Count == 0) return false;
            Row row = ok[Rng.Next(ok.Count)];
            int first = Slot(row.Parts[0].Mate);
            if (milestone && IsSpaced(trigger)) _nextMilestoneAt = Math.Max(_nextMilestoneAt, now + MilestoneGap);
            if (!Show(mates[first], first, row.Parts[0].Text, trigger, overlay)) return false;
            if (IsSpaced(trigger)) _openingTaken = true;
            if (row.Parts.Length > 1)
                _ = Reply(mates, Slot(row.Parts[1].Mate), row.Parts[1].Text, trigger, row.Parts[1].Mate != Other && allowDead, overlay);
            return true;
        }
        catch (Exception e) { StretcherSpireMod.Note($"banter {trigger} failed: {e.GetType().Name}: {e.Message}"); return false; }
    }

    /// <summary>True when <paramref name="trigger"/> has a row whose first speaker is the seat <paramref name="slot"/>.</summary>
    private static bool HasRowFor(string trigger, int slot) => _rows.TryGetValue(trigger, out var rows) && rows.Any(r => r.Parts[0].Mate == slot);

    private static bool Ready(List<Player> mates, int slot, bool allowDead, bool milestone, double now) =>
        slot >= 0 && slot < mates.Count && (allowDead || !mates[slot].Creature.IsDead) && (milestone || now - LastSpoke[slot] >= Cooldown);

    private static async Task Reply(List<Player> mates, int slot, string text, string trigger, bool allowDead, bool overlay)
    {
        try
        {
            await Team.Delay(ReplyDelay);
            if (!Team.Active || slot < 0 || slot >= mates.Count || (!allowDead && mates[slot].Creature.IsDead)) return;
            Show(mates[slot], slot, text, trigger, overlay);
        }
        catch (Exception e) { StretcherSpireMod.Note($"banter reply {trigger} failed: {e.GetType().Name}: {e.Message}"); }
    }

    private static bool Show(Player mate, int slot, string text, string trigger, bool overlay)
    {
        if (_fillN != null && text.Contains("{N}")) text = text.Replace("{N}", _fillN);
        VfxColor color = mate.Character.SpeechBubbleColor;
        NSpeechBubbleVfx? bubble = null;
        Node? parent = null;
        // the map can open over a finished combat or rest site: then speak from the panel, on the layer above the map
        bool mapOpen = MapOpen;
        string where = "";
        NRestSiteCharacter? rest = mapOpen ? null : NRestSiteRoom.Instance?.Characters.FirstOrDefault(c => GodotObject.IsInstanceValid(c) && c.Player == mate);
        if (rest != null)
        {
            Control hb = rest.Hitbox;
            bubble = NSpeechBubbleVfx.Create(text, DialogueSide.Left, hb.GlobalPosition + new Vector2(hb.Size.X * 0.75f, hb.Size.Y * 0.2f), Seconds, color);
            parent = overlay ? Overlay() : rest.GetParent();
            where = "rest site";
        }
        else if (!mapOpen && NCombatRoom.Instance?.GetCreatureNodeIncludingDying(mate.Creature) is { } node && GodotObject.IsInstanceValid(node))
        {
            bubble = NSpeechBubbleVfx.Create(text, mate.Creature, Seconds, color);
            parent = overlay ? Overlay() : NCombatRoom.Instance.CombatVfxContainer;
            where = "body";
        }
        else if (NRun.Instance?.GlobalUi?.MultiplayerPlayerContainer?.GetChildren().OfType<NMultiplayerPlayerState>()
                     .FirstOrDefault(st => GodotObject.IsInstanceValid(st) && st.Player == mate && st.IsVisibleInTree()) is { } panel)
        {
            // no body on screen (events, shop, map): speak from the teammate's row in the multiplayer player panel
            bubble = NSpeechBubbleVfx.Create(text, DialogueSide.Left, panel.GlobalPosition + new Vector2(panel.Size.X, panel.Size.Y * 0.5f), Seconds, color);
            parent = Overlay();
            where = mapOpen ? "panel, map open" : "panel";
        }
        else if (mapOpen || !CombatManager.Instance.IsInProgress)
        {
            // 0.0.19: no usable panel out of combat (or over the map): a fixed spot at the left edge, per seat
            Vector2 size = NGame.Instance?.GetViewport()?.GetVisibleRect().Size ?? new Vector2(1920, 1080);
            bubble = NSpeechBubbleVfx.Create(text, DialogueSide.Left, new Vector2(size.X * 0.08f, size.Y * (0.30f + 0.12f * slot)), Seconds, color);
            parent = Overlay();
            where = "left edge";
        }
        if (bubble == null || parent == null)
        {
            bubble?.QueueFree();
            StretcherSpireMod.Note($"banter [{trigger}] {Name(slot)}: no place to show, skipped");
            return false;
        }
        IgnoreMouse(bubble);
        parent.AddChildSafely(bubble);
        LastSpoke[slot] = Now;
        StretcherSpireMod.Note($"banter [{trigger}] {Name(slot)}: {text} ({where})");
        return true;
    }

    private static string Name(int slot) => slot == 0 ? "前担" : "后担";

    /// <summary>A layer above screens like rewards and game over, in screen coordinates (combat uses the same).</summary>
    private static Node? Overlay()
    {
        if (_overlay != null && GodotObject.IsInstanceValid(_overlay)) return _overlay;
        if (NGame.Instance == null) return null;
        _overlay = new CanvasLayer { Layer = 100, Name = "StretcherSpireBanter" };
        NGame.Instance.AddChildSafely(_overlay);
        return _overlay;
    }

    private static void IgnoreMouse(Node n)
    {
        if (n is Control c) c.MouseFilter = Control.MouseFilterEnum.Ignore;
        foreach (Node child in n.GetChildren()) IgnoreMouse(child);
    }

    // ---- triggers ----

    /// <summary>Block 老大 gains in one turn before 前担 praises it (at End Turn, at most once per combat); ±20% per combat.</summary>
    private const decimal BlockTotal = 20;
    /// <summary>Cards 老大 plays in one turn before 无限循环 (counted per play, replays not; at most once per combat); ±20% per combat.</summary>
    private const int InfiniteCards = 12;
    /// <summary>Seconds 老大 does nothing on 老大's own turn before 老大发呆 (at most once per combat); ±20% per combat.</summary>
    private const double IdleSeconds = 25;

    /// <summary>Counts turn starts (both sides), for the per-turn caps.</summary>
    private static int _turn;
    private static decimal _blockThisTurn;
    private static int _cardsThisTurn, _hurtTurn = -1, _endTurnTurn = -1;
    private static bool _infiniteSaid, _idleSaid, _leaveSaid;
    private static double _bossActiveAt;

    internal static void OnCombatSetUp()
    {
        _infiniteSaid = _idleSaid = _leaveSaid = false;
        ResetCombatV2();
        _blockThisTurn = 0;
        _cardsThisTurn = 0;
        _turn++;
        _enemySide = false;
    }

    internal static void OnTurnStarted(CombatState cs)
    {
        EnemyTurnOver(cs);
        _turn++;
        _enemySide = cs.CurrentSide == CombatSide.Enemy;
        _blockThisTurn = 0;
        _cardsThisTurn = 0;
        _drawsThisTurn = 0;
        KillLeave.LeftKill = false;
        LongFight(cs);
        _bossActiveAt = Now;
        if (cs.RoundNumber != 1 || cs.CurrentSide != CombatSide.Player || !PendingPartyStart) return;
        PendingPartyStart = false;
        _ = Later(1.0, PartyStart);
    }

    /// <summary>party_start, or now and then a line about a teammate's character (台词库 v0, 队友玩…) when that seat plays it.</summary>
    private static void PartyStart()
    {
        List<Player> mates = Team.Teammates().ToList();
        var fits = new List<(Player Mate, string Trigger)>();
        for (int i = 0; i < mates.Count; i++)
        {
            string t = "char_" + mates[i].Character.Id.Entry;
            if (HasRowFor(t, i)) fits.Add((mates[i], t));
        }
        if (fits.Count > 0 && Rng.NextDouble() < 0.5)
        {
            var (mate, trigger) = fits[Rng.Next(fits.Count)];
            if (Say(trigger, actor: mate)) return;
        }
        Say("party_start");
    }

    internal static void OnBlockGained(Creature creature, decimal amount)
    {
        if (amount > 0 && IsBoss(creature)) _blockThisTurn += amount;
    }

    /// <summary>hurt: one roll per turn, not for damage 老大 deals to 老大 (own card or own creature as dealer).</summary>
    internal static void OnHurt(Creature target, DamageResult result, Creature? dealer, CardModel? cardSource)
    {
        if (!IsBoss(target)) { OnOtherHurt(target, result, dealer, cardSource); return; }
        // outside combat (events) 老大's HP loss is event_hp_cost (Hook.AfterCurrentHpChanged, called just before this)
        if (result.UnblockedDamage <= 0 || target.IsDead || !CombatManager.Instance.IsInProgress) return;
        if (BossHpLine(target)) return;   // hp_low > hp_half > hurt: one roll for this hit
        if (dealer == target || IsBoss(dealer) || IsBoss(cardSource?.Owner)) return;
        if (_hurtTurn == _turn) return;
        _hurtTurn = _turn;
        Say("hurt");
    }

    /// <summary>老大 presses End Turn: block settles first (≥ <see cref="BlockTotal"/> this turn), else unused energy with a playable card.</summary>
    internal static void OnBossEndTurn(Player boss)
    {
        if (_endTurnTurn == _turn) return;   // 老大先请 can hold the press and send it again
        _endTurnTurn = _turn;
        double block = (double)_blockThisTurn;
        if (Absurd("block", block, Th.BlockTop)) return;
        if (!_blockWastedSaid && block >= Th.BlockWasted && NoEnemyAttacks(boss))
        {
            _blockWastedSaid = Say("block_wasted");
            return;
        }
        // block tiers (台词库 v3): the highest tier reached, each once per combat
        int tier = block >= Th.Block3 ? 3 : block >= Th.Block2 ? 2 : block >= Th.Block1 ? 1 : 0;
        if (tier > 0 && !_blockTierSaid[tier])
        {
            _blockTierSaid[tier] = Say(tier == 1 ? "block" : "block_turn_" + tier);
            return;
        }
        var pcs = boss.PlayerCombatState;
        if (pcs != null && pcs.Energy > 0 && pcs.Hand.Cards.Any(c => c.CanPlay()))
            Say("end_turn_energy");
    }

    internal static void OnCardPlayed(CardPlay play)
    {
        if (!IsBoss(play.Player)) return;
        _bossActiveAt = Now;
        if (!play.IsFirstInSeries) return;
        _cardsThisTurn++;
        if (Absurd("cards", _cardsThisTurn, Th.CardsTop)) return;
        if (_cardsThisTurn == Th.Infinite && !_infiniteSaid) _infiniteSaid = Say("infinite");
        else if (_cardsThisTurn == Th.Combo2 && !_combo2Said) _combo2Said = Say("combo_2");
        else if (_cardsThisTurn == Th.Combo && !_comboSaid) _comboSaid = Say("combo");
    }

    internal static void BossActed() => _bossActiveAt = Now;

    /// <summary>
    /// 小弟开路: after the teammates played, when they held back a kill (<see cref="KillLeave.LeftKill"/>) and some enemy's
    /// HP + block is still within what 老大's attacks in hand can deal. One roll per turn, at most once per combat.
    /// </summary>
    internal static void AfterMatesLeftKill(CombatState cs)
    {
        if (_leaveSaid || !KillLeave.LeftKill) return;
        Player? boss = cs.Players.FirstOrDefault(LocalContext.IsMe);
        if (boss == null || boss.Creature.IsDead) return;
        foreach (Creature foe in cs.Enemies.Where(e => e.IsAlive).ToList())
        {
            if (foe.CurrentHp + foe.Block > KillLeave.BossDamage(boss, foe)) continue;
            _leaveSaid = Say("leave_lethal");
            return;
        }
    }

    /// <summary>
    /// 老大发呆: starts the clock for 老大's turn once the teammates are done (or wait, under 老大先请). One roll when 老大
    /// does nothing for <see cref="IdleSeconds"/>; the clock stops while the game is paused or the teammates play.
    /// </summary>
    internal static void ArmIdle(CombatState cs)
    {
        try
        {
            if ((_idleSaid && _idleLongSaid) || Switches.Talk == "off") return;
            _bossActiveAt = Now;
            _ = IdleWatch(cs, _turn);
        }
        catch (Exception e) { StretcherSpireMod.Note($"banter idle failed: {e.GetType().Name}: {e.Message}"); }
    }

    private const int IdleTries = 3;
    private const double IdleRetrySeconds = 8;

    private static async Task IdleWatch(CombatState cs, int turn)
    {
        int tries = 0;
        double retryAfter = 0;
        try
        {
            while (true)
            {
                await Team.Delay(1.0);
                if (turn != _turn || (_idleSaid && _idleLongSaid) || !Team.Active || !CombatManager.Instance.IsInProgress || cs.CurrentSide != CombatSide.Player) return;
                Player? me = cs.Players.FirstOrDefault(LocalContext.IsMe);
                if (me == null || me.Creature.IsDead || CombatManager.Instance.IsPlayerReadyToEndTurn(me)) return;
                if (((SceneTree)Engine.GetMainLoop()).Paused || DeadBossTurnPass.Driving) { _bossActiveAt = Now; continue; }
                double still = Now - _bossActiveAt;
                if (!_idleSaid)
                {
                    if (still < Th.Idle + retryAfter) continue;
                    _idleSaid = Say("idle");
                    if (_idleSaid) continue;
                    // 0.1.0: a missed roll (or a teammate still on cooldown) no longer ends the watch for the turn:
                    // try again IdleRetrySeconds later, at most IdleTries times per turn
                    if (++tries >= IdleTries) { StretcherSpireMod.Note($"banter idle: {tries} rolls this turn, no line"); return; }
                    retryAfter += IdleRetrySeconds;
                    continue;
                }
                // idle_long (台词库 v2): 老大 still does nothing after IdleLongSeconds, once per combat
                if (_idleLongSaid) return;
                if (still < Th.IdleLong) continue;
                _idleLongSaid = Say("idle_long");
                return;
            }
        }
        catch (Exception e) { StretcherSpireMod.Note($"banter idle failed: {e.GetType().Name}: {e.Message}"); }
    }

    internal static async Task Later(double seconds, Action a)
    {
        try { await Team.Delay(seconds); a(); }
        catch (Exception e) { StretcherSpireMod.Note($"banter later failed: {e.GetType().Name}: {e.Message}"); }
    }

    internal static bool IsBoss(Player? p) => p != null && LocalContext.IsMe(p);
    internal static bool IsBoss(Creature? c) => c?.Player is { } p && LocalContext.IsMe(p);
    internal static bool IsMate(Player? p) => p != null && !LocalContext.IsMe(p) && Team.Active;
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRoomEntered))]
internal static class BanterBossRoom
{
    private static void Prefix(AbstractRoom room)
    {
        try
        {
            if (room is CombatRoom cr && cr.RoomType == RoomType.Boss)
                _ = Banter.Later(2.0, () => Banter.Say("boss_start"));
        }
        catch (Exception e) { StretcherSpireMod.Note("banter boss_start failed: " + e.Message); }
        try { Banter.OnRoomEntered(room); }
        catch (Exception e) { StretcherSpireMod.Note("banter room entered failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterDeath))]
internal static class BanterKill
{
    private static void Prefix(Creature creature, CardModel? source, bool wasRemovalPrevented)
    {
        try
        {
            if (wasRemovalPrevented) return;
            if (creature.Side == CombatSide.Enemy) Banter.OnEnemyDeath(creature, source);
            else if (Banter.IsBoss(creature)) Banter.OnLaodaDown();
            else if (creature.Player is { } mate && Banter.IsMate(mate))
                Banter.Say(Banter.MateDownTrigger(mate), allowDead: true, actor: mate);
        }
        catch (Exception e) { StretcherSpireMod.Note("banter kill failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterBlockGained))]
internal static class BanterBlock
{
    // only counts; the line comes at End Turn (Banter.OnBossEndTurn)
    private static void Prefix(Creature creature, decimal amount)
    {
        try { Banter.OnBlockGained(creature, amount); }
        catch (Exception e) { StretcherSpireMod.Note("banter block failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterDamageReceived))]
internal static class BanterHurt
{
    private static void Prefix(Creature target, DamageResult result, Creature? dealer, CardModel? cardSource)
    {
        try { Banter.OnHurt(target, result, dealer, cardSource); }
        catch (Exception e) { StretcherSpireMod.Note("banter hurt failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPotionUsed))]
internal static class BanterPotion
{
    private static void Prefix(PotionModel potion)
    {
        try
        {
            if (Banter.IsBoss(potion.Owner)) { Banter.BossActed(); Banter.Say("potion"); }
            else if (Banter.IsMate(potion.Owner)) Banter.Say("mate_potion", actor: potion.Owner);
        }
        catch (Exception e) { StretcherSpireMod.Note("banter potion failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(PlayerCmd), nameof(PlayerCmd.EndTurn))]
internal static class BanterEndTurnEnergy
{
    // canBackOut is true only for the player's own End Turn (EndPlayerTurnAction); death and Void Form pass false.
    private static void Prefix(Player player, bool canBackOut)
    {
        try
        {
            if (canBackOut && Banter.IsBoss(player) && !player.Creature.IsDead)
                Banter.OnBossEndTurn(player);
        }
        catch (Exception e) { StretcherSpireMod.Note("banter end_turn_energy failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRestSiteHeal))]
internal static class BanterRest
{
    private static void Prefix(Player player, bool isMimicked)
    {
        try
        {
            if (isMimicked) return;
            if (Banter.IsBoss(player)) Banter.Say("rest");
            else if (Banter.IsMate(player)) Banter.Say("mate_rest", actor: player);
        }
        catch (Exception e) { StretcherSpireMod.Note("banter rest failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRestSiteSmith))]
internal static class BanterSmith
{
    private static void Prefix(Player player)
    {
        try
        {
            if (Banter.IsBoss(player)) Banter.Say("smith");
            else if (Banter.IsMate(player)) Banter.Say("mate_smith", actor: player);
        }
        catch (Exception e) { StretcherSpireMod.Note("banter smith failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(CardReward), nameof(CardReward.OnSkipped))]
internal static class BanterSkipCard
{
    private static void Prefix(CardReward __instance)
    {
        try
        {
            if (Banter.IsBoss(__instance.Player)) Banter.Say("skip_card", overlay: true);
            else if (Banter.IsMate(__instance.Player)) Banter.Say("mate_skip_card", overlay: true, actor: __instance.Player);
        }
        catch (Exception e) { StretcherSpireMod.Note("banter skip_card failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.OnEnded))]
internal static class BanterRunEnded
{
    // Defeat comes only when every player is dead, so the (dead) teammates may still speak over the game over screen.
    private static void Prefix(RunManager __instance, bool isVictory)
    {
        try
        {
            if (__instance.HasRunEnded || __instance.IsAbandoned) return;
            string trigger = isVictory ? "victory" : "defeat";
            // defeat_early (台词库 v2): lost in act 1, half the time instead of the usual defeat line
            if (!isVictory && __instance.DebugOnlyGetState()?.CurrentActIndex == 0 && Banter.Coin()) trigger = "defeat_early";
            Banter.Say(trigger, allowDead: !isVictory, overlay: true);
        }
        catch (Exception e) { StretcherSpireMod.Note("banter run end failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRewardTaken))]
internal static class BanterMateCard
{
    private static void Prefix(Player player, Reward reward)
    {
        try { if (reward is CardReward && Banter.IsMate(player)) Banter.Say("mate_card", overlay: true, actor: player, chanceScale: 0.5); }
        catch (Exception e) { StretcherSpireMod.Note("banter mate_card failed: " + e.Message); }
        try { Banter.OnRewardTaken(player, reward); }
        catch (Exception e) { StretcherSpireMod.Note("banter reward failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Player), nameof(Player.ReviveBeforeCombatEnd))]
internal static class BanterMateBack
{
    // The game revives a fallen player at 1 HP when a combat is won; the line comes over the rewards screen.
    private static void Prefix(Player __instance)
    {
        try
        {
            if (!__instance.Creature.IsDead) return;
            if (Banter.IsBoss(__instance)) { Banter.OnLaodaBack(); return; }
            // laoda_back and mate_back come at the same moment: only laoda_back is said (台词库 v2)
            if (Banter.IsMate(__instance) && !Banter.LaodaIsDown(__instance))
                _ = Banter.Later(1.5, () => { if (!Banter.LaodaBackRecently) Banter.Say("mate_back", overlay: true, actor: __instance); });
        }
        catch (Exception e) { StretcherSpireMod.Note("banter mate_back failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
internal static class BanterCardPlayed
{
    private static void Prefix(CardPlay cardPlay)
    {
        try { Banter.OnCardPlayed(cardPlay); }
        catch (Exception e) { StretcherSpireMod.Note("banter card played failed: " + e.Message); }
    }
}

/// <summary>商店删牌: 老大's card removal at the merchant succeeded (the game marks the removal used only on success).</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterItemPurchased))]
internal static class BanterShopRemove
{
    private static void Prefix(Player player, MerchantEntry itemPurchased)
    {
        try
        {
            if (!Banter.IsBoss(player)) return;
            if (itemPurchased is MerchantCardRemovalEntry { Used: true }) { Banter.BoughtInShop = true; Banter.Say("shop_remove", overlay: true); }
            else Banter.OnBossBought();
        }
        catch (Exception e) { StretcherSpireMod.Note("banter shop_remove failed: " + e.Message); }
    }
}

/// <summary>宝箱 等老大: relic picking begins and the teammates wait for 老大's vote (switch treasure).</summary>
[HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.BeginRelicPicking))]
internal static class BanterTreasureWait
{
    private static void Postfix(TreasureRoomRelicSynchronizer __instance)
    {
        // one roll for the moment: 等老大 (switch treasure) or treasure_enter (台词库 v2), half each
        try { if (Team.Active) Banter.Say(Switches.Treasure && __instance.CurrentRelics is { Count: > 0 } && Banter.Coin() ? "treasure_wait" : "treasure_enter", overlay: true); }
        catch (Exception e) { StretcherSpireMod.Note("banter treasure_wait failed: " + e.Message); }
    }
}
