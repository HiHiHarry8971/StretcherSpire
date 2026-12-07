using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;

namespace StretcherSpire;

/// <summary>
/// In fake multiplayer the game records every player's vote and waits for all of them, but only the local player
/// ever votes. These patches let the teammates follow 老大 so nothing waits forever. (Spike: no AI decisions yet.)
/// </summary>
internal static class Team
{
    /// <summary>True during a fake-multiplayer run that has teammates (never in real online multiplayer).</summary>
    internal static bool Active
    {
        get
        {
            RunManager rm = RunManager.Instance;
            if (!rm.IsInProgress || !rm.IsSingleplayerOrFakeMultiplayer)
                return false;
            RunState? rs = rm.DebugOnlyGetState();
            return rs != null && rs.Players.Count > 1;
        }
    }

    internal static IEnumerable<Player> Teammates()
    {
        RunState? rs = RunManager.Instance.DebugOnlyGetState();
        return rs == null ? Enumerable.Empty<Player>() : rs.Players.Where(p => !LocalContext.IsMe(p));
    }

    internal static int LocalSlot()
    {
        RunState? rs = RunManager.Instance.DebugOnlyGetState();
        if (rs == null) return -1;
        for (int i = 0; i < rs.Players.Count; i++)
            if (LocalContext.IsMe(rs.Players[i])) return i;
        return -1;
    }
}

/// <summary>Map: teammates vote for the same node as 老大, so the party moves at once.</summary>
[HarmonyPatch(typeof(MapSelectionSynchronizer), nameof(MapSelectionSynchronizer.PlayerVotedForMapCoord))]
internal static class FollowMapVote
{
    private static bool _inside;

    private static void Postfix(MapSelectionSynchronizer __instance, Player player, MapLocation source, MapVote? destination)
    {
        if (_inside || !destination.HasValue || !LocalContext.IsMe(player) || !Team.Active)
            return;
        _inside = true;
        try
        {
            foreach (Player mate in Team.Teammates().ToList())
            {
                if (__instance.GetVote(mate) == destination)
                    continue;
                __instance.PlayerVotedForMapCoord(mate, source, destination);
            }
            StretcherSpireMod.Note($"map: teammates follow 老大 to {destination.Value.coord}");
        }
        catch (Exception e) { StretcherSpireMod.Note("map follow failed: " + e); }
        finally { _inside = false; }
    }
}

/// <summary>Shared events: teammates vote for the option 老大 picks (their votes go in first, 老大's completes the round).</summary>
[HarmonyPatch(typeof(EventSynchronizer), nameof(EventSynchronizer.ChooseLocalOption))]
internal static class FollowSharedEventVote
{
    private static readonly MethodInfo VoteMethod = AccessTools.Method(typeof(EventSynchronizer), "PlayerVotedForSharedOptionIndex");
    private static readonly FieldInfo PageField = AccessTools.Field(typeof(EventSynchronizer), "_pageIndex");

    private static void Prefix(EventSynchronizer __instance, int index)
    {
        try
        {
            if (!Team.Active || !__instance.IsShared)
                return;
            uint page = (uint)PageField.GetValue(__instance)!;
            foreach (Player mate in Team.Teammates().ToList())
                VoteMethod.Invoke(__instance, new object[] { mate, (uint)index, page });
            StretcherSpireMod.Note($"shared event: teammates follow 老大's option {index} (page {page})");
        }
        catch (Exception e) { StretcherSpireMod.Note("shared event follow failed: " + e); }
    }
}

/// <summary>Next act: when 老大 is ready, so are the teammates.</summary>
[HarmonyPatch(typeof(ActChangeSynchronizer), nameof(ActChangeSynchronizer.OnPlayerReady))]
internal static class FollowActChange
{
    private static bool _inside;

    private static void Postfix(ActChangeSynchronizer __instance, Player player, int actIndex)
    {
        if (_inside || !LocalContext.IsMe(player) || !Team.Active)
            return;
        _inside = true;
        try
        {
            foreach (Player mate in Team.Teammates().ToList())
                __instance.OnPlayerReady(mate, actIndex);
            StretcherSpireMod.Note($"act change: teammates ready (from act {actIndex})");
        }
        catch (Exception e) { StretcherSpireMod.Note("act change follow failed: " + e); }
        finally { _inside = false; }
    }
}

/// <summary>Rest site: leaving waits for every player's rest site; teammates skip theirs (spike: no AI choice yet).</summary>
[HarmonyPatch(typeof(RestSiteSynchronizer), nameof(RestSiteSynchronizer.AfterAllRestSitesCompleted))]
internal static class SkipTeammateRestSites
{
    private static readonly FieldInfo SitesField = AccessTools.Field(typeof(RestSiteSynchronizer), "_restSites");

    private static void Prefix(RestSiteSynchronizer __instance)
    {
        try
        {
            if (!Team.Active)
                return;
            int local = Team.LocalSlot();
            var sites = (IList)SitesField.GetValue(__instance)!;
            for (int i = 0; i < sites.Count; i++)
            {
                if (i == local) continue;
                Traverse site = Traverse.Create(sites[i]);
                site.Field("options").Method("Clear").GetValue();
                site.Field("completionTaskSource").GetValue<TaskCompletionSource>().TrySetResult();
            }
            StretcherSpireMod.Note("rest site: teammates' rest sites closed");
        }
        catch (Exception e) { StretcherSpireMod.Note("rest site skip failed: " + e); }
    }
}

/// <summary>
/// Safety net: any choice a teammate would have to make (an event card pick, a card reward...) would wait for a
/// network message that never comes, and in single-player mode the game throws instead. Answer it with "skip":
/// an empty or null selection, or the first option where an index is required. Every use is logged.
/// </summary>
[HarmonyPatch(typeof(PlayerChoiceSynchronizer), nameof(PlayerChoiceSynchronizer.WaitForRemoteChoice))]
internal static class TeammateChoiceSkip
{
    internal static readonly ConditionalWeakTable<PlayerChoiceResult, object> Sentinels = new();

    private static bool Prefix(Player player, uint choiceId, ref Task<PlayerChoiceResult> __result)
    {
        if (!Team.Active || LocalContext.IsMe(player))
            return true;
        PlayerChoiceResult skip = PlayerChoiceResult.FromIndex(0);
        Sentinels.Add(skip, new object());
        __result = Task.FromResult(skip);
        StretcherSpireMod.Note($"choice {choiceId} for teammate #{player.NetId} ({player.Character.Id.Entry}) answered with skip");
        return false;
    }

    internal static bool IsSkip(PlayerChoiceResult r) => Sentinels.TryGetValue(r, out _);
}

// Readers of a "skip" answer: an empty or null selection; AsIndex (which cannot be null) gives the first option.
[HarmonyPatch(typeof(PlayerChoiceResult), nameof(PlayerChoiceResult.AsIndex))]
internal static class SkipAsIndex
{ private static bool Prefix(PlayerChoiceResult __instance, ref int __result) { if (!TeammateChoiceSkip.IsSkip(__instance)) return true; __result = 0; return false; } }

[HarmonyPatch(typeof(PlayerChoiceResult), nameof(PlayerChoiceResult.AsIndexOrNull))]
internal static class SkipAsIndexOrNull
{ private static bool Prefix(PlayerChoiceResult __instance, ref int? __result) { if (!TeammateChoiceSkip.IsSkip(__instance)) return true; __result = null; return false; } }

[HarmonyPatch(typeof(PlayerChoiceResult), nameof(PlayerChoiceResult.AsIndexes))]
internal static class SkipAsIndexes
{ private static bool Prefix(PlayerChoiceResult __instance, ref List<int> __result) { if (!TeammateChoiceSkip.IsSkip(__instance)) return true; __result = new List<int>(); return false; } }

[HarmonyPatch(typeof(PlayerChoiceResult), nameof(PlayerChoiceResult.AsPlayerId))]
internal static class SkipAsPlayerId
{ private static bool Prefix(PlayerChoiceResult __instance, ref ulong? __result) { if (!TeammateChoiceSkip.IsSkip(__instance)) return true; __result = null; return false; } }

[HarmonyPatch(typeof(PlayerChoiceResult), nameof(PlayerChoiceResult.AsCanonicalCard))]
internal static class SkipAsCanonicalCard
{ private static bool Prefix(PlayerChoiceResult __instance, ref CardModel? __result) { if (!TeammateChoiceSkip.IsSkip(__instance)) return true; __result = null; return false; } }

[HarmonyPatch(typeof(PlayerChoiceResult), nameof(PlayerChoiceResult.AsMutableCard))]
internal static class SkipAsMutableCard
{ private static bool Prefix(PlayerChoiceResult __instance, ref CardModel? __result) { if (!TeammateChoiceSkip.IsSkip(__instance)) return true; __result = null; return false; } }

[HarmonyPatch(typeof(PlayerChoiceResult), nameof(PlayerChoiceResult.AsCanonicalCards))]
internal static class SkipAsCanonicalCards
{ private static bool Prefix(PlayerChoiceResult __instance, ref IEnumerable<CardModel> __result) { if (!TeammateChoiceSkip.IsSkip(__instance)) return true; __result = Array.Empty<CardModel>(); return false; } }

[HarmonyPatch(typeof(PlayerChoiceResult), nameof(PlayerChoiceResult.AsCombatCards))]
internal static class SkipAsCombatCards
{ private static bool Prefix(PlayerChoiceResult __instance, ref IEnumerable<CardModel> __result) { if (!TeammateChoiceSkip.IsSkip(__instance)) return true; __result = Array.Empty<CardModel>(); return false; } }

[HarmonyPatch(typeof(PlayerChoiceResult), nameof(PlayerChoiceResult.AsDeckCards))]
internal static class SkipAsDeckCards
{ private static bool Prefix(PlayerChoiceResult __instance, ref IEnumerable<CardModel> __result) { if (!TeammateChoiceSkip.IsSkip(__instance)) return true; __result = Array.Empty<CardModel>(); return false; } }

[HarmonyPatch(typeof(PlayerChoiceResult), nameof(PlayerChoiceResult.AsMutableCards))]
internal static class SkipAsMutableCards
{ private static bool Prefix(PlayerChoiceResult __instance, ref IEnumerable<CardModel> __result) { if (!TeammateChoiceSkip.IsSkip(__instance)) return true; __result = Array.Empty<CardModel>(); return false; } }

[HarmonyPatch(typeof(PlayerChoiceResult), nameof(PlayerChoiceResult.AsCards))]
internal static class SkipAsCards
{ private static bool Prefix(PlayerChoiceResult __instance, ref IEnumerable<CardModel> __result) { if (!TeammateChoiceSkip.IsSkip(__instance)) return true; __result = Array.Empty<CardModel>(); return false; } }

/// <summary>
/// If 老大 dies while idle teammates are still standing, nobody can end the turn and the fight locks up.
/// Until teammates can act, end the turn for them so the fight plays out.
/// </summary>
internal static class DeadBossTurnPass
{
    internal static void OnTurnStarted(CombatState cs)
    {
        if (!Team.Active || cs.CurrentSide != CombatSide.Player)
            return;
        Player? me = cs.Players.FirstOrDefault(LocalContext.IsMe);
        if (me == null || !me.Creature.IsDead)
            return;
        Player? mate = cs.Players.FirstOrDefault(p => !LocalContext.IsMe(p) && !p.Creature.IsDead);
        if (mate == null)
            return;
        StretcherSpireMod.Note($"老大 is down; teammate #{mate.NetId} ends the turn");
        Callable.From(() =>
        {
            try { PlayerCmd.EndTurn(mate, canBackOut: false); }
            catch (Exception e) { StretcherSpireMod.Note("turn pass failed: " + e); }
        }).CallDeferred();
    }
}
