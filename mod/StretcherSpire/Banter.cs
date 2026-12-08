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
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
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
/// Milestones (party start, Boss, victory, defeat) skip the roll and the cooldown. Every failure is logged and swallowed.
/// </summary>
internal static class Banter
{
    private sealed record Row(string Trigger, (int Mate, string Text)[] Parts);

    // speaker codes: 0 = 前担, 1 = 后担, Self = the teammate the trigger is about, Other = the other teammate
    private const int Self = -2, Other = -3;
    private const double Cooldown = 8.0, ActionWindow = 1.0, ReplyDelay = 2.2, Seconds = 3.0;
    private static readonly HashSet<string> Milestones = new() { "party_start", "boss_start", "victory", "defeat", "mate_down", "mate_back", "tactic_first", "tactic_kill", "tactic_drool", "treasure_slip" };
    private static readonly Random Rng = new(); // never the game's RNG: banter must not change the run
    private static Dictionary<string, List<Row>> _rows = new();
    private static readonly double[] LastSpoke = { -99, -99 };
    private static double _lastAction = -99;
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
    /// </summary>
    internal static void Say(string trigger, bool allowDead = false, bool overlay = false, Player? actor = null)
    {
        try
        {
            if (Switches.Talk == "off" || !Team.Active || !_rows.TryGetValue(trigger, out var rows)) return;
            List<Player> mates = Team.Teammates().ToList();
            if (mates.Count == 0) return;
            int actorSlot = actor == null ? -1 : mates.IndexOf(actor);
            if (actor != null && actorSlot < 0) return;
            bool milestone = Milestones.Contains(trigger);
            double now = Now;
            if (!milestone)
            {
                if (now - _lastAction < ActionWindow) return; // one roll per action (one card can fire several hooks)
                _lastAction = now;
                if (Rng.NextDouble() >= Chance) return;
            }
            int Slot(int code) => code == Self ? actorSlot : code == Other ? (actorSlot < 0 || mates.Count < 2 ? -1 : 1 - actorSlot) : code;
            bool Fits(Row r) => actor == null ? r.Parts[0].Mate >= 0 : Slot(r.Parts[0].Mate) == actorSlot;
            List<Row> ok = rows.Where(r => Fits(r) && r.Parts.Select((p, i) => (p, i))
                .All(t => (milestone && t.i > 0) || Ready(mates, Slot(t.p.Mate), t.p.Mate != Other && allowDead, milestone, now))).ToList();
            if (ok.Count == 0) return;
            Row row = ok[Rng.Next(ok.Count)];
            int first = Slot(row.Parts[0].Mate);
            if (!Show(mates[first], first, row.Parts[0].Text, trigger, overlay)) return;
            if (row.Parts.Length > 1)
                _ = Reply(mates, Slot(row.Parts[1].Mate), row.Parts[1].Text, trigger, row.Parts[1].Mate != Other && allowDead, overlay);
        }
        catch (Exception e) { StretcherSpireMod.Note($"banter {trigger} failed: {e.GetType().Name}: {e.Message}"); }
    }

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
        VfxColor color = mate.Character.SpeechBubbleColor;
        NSpeechBubbleVfx? bubble = null;
        Node? parent = null;
        NRestSiteCharacter? rest = NRestSiteRoom.Instance?.Characters.FirstOrDefault(c => GodotObject.IsInstanceValid(c) && c.Player == mate);
        if (rest != null)
        {
            Control hb = rest.Hitbox;
            bubble = NSpeechBubbleVfx.Create(text, DialogueSide.Left, hb.GlobalPosition + new Vector2(hb.Size.X * 0.75f, hb.Size.Y * 0.2f), Seconds, color);
            parent = overlay ? Overlay() : rest.GetParent();
        }
        else if (NCombatRoom.Instance?.GetCreatureNodeIncludingDying(mate.Creature) is { } node && GodotObject.IsInstanceValid(node))
        {
            bubble = NSpeechBubbleVfx.Create(text, mate.Creature, Seconds, color);
            parent = overlay ? Overlay() : NCombatRoom.Instance.CombatVfxContainer;
        }
        else if (NRun.Instance?.GlobalUi?.MultiplayerPlayerContainer?.GetChildren().OfType<NMultiplayerPlayerState>()
                     .FirstOrDefault(st => GodotObject.IsInstanceValid(st) && st.Player == mate && st.IsVisibleInTree()) is { } panel)
        {
            // no body on screen (events, shop, map): speak from the teammate's row in the multiplayer player panel
            bubble = NSpeechBubbleVfx.Create(text, DialogueSide.Left, panel.GlobalPosition + new Vector2(panel.Size.X, panel.Size.Y * 0.5f), Seconds, color);
            parent = Overlay();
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
        StretcherSpireMod.Note($"banter [{trigger}] {Name(slot)}: {text}");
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

    internal static void OnTurnStarted(CombatState cs)
    {
        if (cs.RoundNumber != 1 || cs.CurrentSide != CombatSide.Player || !PendingPartyStart) return;
        PendingPartyStart = false;
        _ = Later(1.0, () => Say("party_start"));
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
            if (creature.Side == CombatSide.Enemy && source != null && Banter.IsBoss(source.Owner))
                Banter.Say("kill");
            else if (creature.Player is { } mate && Banter.IsMate(mate))
                Banter.Say("mate_down", allowDead: true, actor: mate);
        }
        catch (Exception e) { StretcherSpireMod.Note("banter kill failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterBlockGained))]
internal static class BanterBlock
{
    private static void Prefix(Creature creature, decimal amount)
    {
        try { if (amount > 0 && Banter.IsBoss(creature)) Banter.Say("block"); }
        catch (Exception e) { StretcherSpireMod.Note("banter block failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterDamageReceived))]
internal static class BanterHurt
{
    private static void Prefix(Creature target, DamageResult result)
    {
        try { if (result.UnblockedDamage > 0 && Banter.IsBoss(target) && !target.IsDead) Banter.Say("hurt"); }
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
            if (Banter.IsBoss(potion.Owner)) Banter.Say("potion");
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
            if (canBackOut && Banter.IsBoss(player) && !player.Creature.IsDead && (player.PlayerCombatState?.Energy ?? 0) > 0)
                Banter.Say("end_turn_energy");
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
            Banter.Say(isVictory ? "victory" : "defeat", allowDead: !isVictory, overlay: true);
        }
        catch (Exception e) { StretcherSpireMod.Note("banter run end failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRewardTaken))]
internal static class BanterMateCard
{
    private static void Prefix(Player player, Reward reward)
    {
        try { if (reward is CardReward && Banter.IsMate(player)) Banter.Say("mate_card", overlay: true, actor: player); }
        catch (Exception e) { StretcherSpireMod.Note("banter mate_card failed: " + e.Message); }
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
            if (__instance.Creature.IsDead && Banter.IsMate(__instance))
                _ = Banter.Later(1.5, () => Banter.Say("mate_back", overlay: true, actor: __instance));
        }
        catch (Exception e) { StretcherSpireMod.Note("banter mate_back failed: " + e.Message); }
    }
}
