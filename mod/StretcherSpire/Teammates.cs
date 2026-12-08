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
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;
using StretcherSpire.Ai;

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

    /// <summary>
    /// Waits for <paramref name="t"/> at most <paramref name="seconds"/> (game time, on the game thread); false on timeout.
    /// For awaits on game flows driven for a teammate that the UI would normally finish: never hang on them.
    /// </summary>
    internal static async Task<bool> Within(Task t, double seconds)
    {
        if (t.IsCompleted) return true;
        await Task.WhenAny(t, Delay(seconds));
        return t.IsCompleted;
    }

    /// <summary>A real-time wait on a Godot timer (unlike Cmd.Wait, it is not skipped in Instant fast mode or at combat end).</summary>
    internal static Task Delay(double seconds)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        var timer = tree.CreateTimer(seconds);
        var tick = new TaskCompletionSource();
        timer.Timeout += () => tick.TrySetResult();
        return tick.Task;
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
        try
        {
            if (RunManager.Instance.DebugOnlyGetState()?.Map?.GetPoint(destination.Value.coord) is { } point)
                Banter.OnMapVote(point);   // elite_pick, route_* (台词库 v2), route_boss_* (v3)
        }
        catch (Exception e) { StretcherSpireMod.Note("banter elite_pick failed: " + e.Message); }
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
            StretcherSpireMod.Note($"event option clicked: {index}, team={Team.Active}, shared={__instance.IsShared}");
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

/// <summary>
/// Rest site: leaving waits for every player's rest site. When 老大 leaves, every teammate site that is still open is closed,
/// even mid-choice (<see cref="TeammateRestChoice"/>; the game tolerates that), so everyone can always leave.
/// </summary>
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

    private static ulong _frame;
    private static int _inFrame;

    private static bool Prefix(Player player, uint choiceId, ref Task<PlayerChoiceResult> __result)
    {
        if (!Team.Active || LocalContext.IsMe(player))
            return true;
        // The answers are synchronous: a game loop that asks again after every answer (a card reward kept open, a
        // selection that needs more cards) would spin inside one frame forever. Break such a loop with an exception.
        ulong frame = Engine.GetProcessFrames();
        _inFrame = frame == _frame ? _inFrame + 1 : 1;
        _frame = frame;
        if (_inFrame > 40)
        {
            StretcherSpireMod.Note($"choice {choiceId} for teammate #{player.NetId}: 40 choices in one frame, loop broken with an exception");
            _inFrame = 0;
            throw new InvalidOperationException("StretcherSpire: teammate choice loop broken");
        }
        if (TeammateAnswers.Ask(player) is { } answer)
        {
            __result = Task.FromResult(answer);
            StretcherSpireMod.Note($"choice {choiceId} for teammate #{player.NetId} answered by its decision");
            return false;
        }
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
/// Fake multiplayer treats "one player ready to end the turn" as "everyone ready". At the start of a player turn the
/// game marks every dead player ready, so a dead player alone ends the turn there, before the living players' turn is
/// set up and before the action executor is unpaused; the end of the turn then waits for an unpause that never comes
/// (the freeze seen after <c>die</c>). Here a dead player's "ready" does not count; at least one living player has to
/// end the turn (or everyone has).
/// </summary>
[HarmonyPatch]
internal static class LivingPlayerEndsTurn
{
    private static MethodBase TargetMethod() => AccessTools.Method(typeof(CombatManager), "AllPlayersReadyToEndTurn",
        new[] { AccessTools.TypeByName("MegaCrit.Sts2.Core.Combat.CombatTurnState") });

    private static void Postfix(object turnState, ref bool __result)
    {
        if (!__result || !Team.Active)
            return;
        try
        {
            var t = Traverse.Create(turnState);
            CombatState cs = t.Property("State").GetValue<CombatState>();
            List<Player> ready = t.Property("PlayersReadyToEndTurn").GetValue<HashSet<Player>>().ToList();
            if (cs.CurrentSide != CombatSide.Player)
                return;
            if (ready.Count < cs.Players.Count && !ready.Any(p => !p.Creature.IsDead))
                __result = false;
        }
        catch (Exception e) { StretcherSpireMod.Note("ready check failed: " + e.GetType().Name + ": " + e.Message); }
    }
}

/// <summary>
/// Teammates' combat turn: teammates whose character has a network play by it (Ai/TeammatePolicy.cs), others by dumb rules. At the start of each player turn every living
/// teammate plays cards from its hand, one at a time, through the same action queue the UI uses (担架玩法, Tactics.cs:
/// 老大先请 moves this to 老大's End Turn, 本老大要流口水 adds 老大's own turn by the network). Teammates never
/// press End Turn while 老大 stands, because in fake multiplayer one player's End Turn ends everyone's turn. If 老大 is
/// down, a living teammate ends the turn once the teammates are done, or right away when 老大 falls after they are.
/// </summary>
internal static class DeadBossTurnPass
{
    private const int MaxPlaysPerTurn = 12;
    /// <summary>Safety cap for network-driven teammates (the game has no loop cut like the headless engine).</summary>
    private const int MaxNetActionsPerTurn = 30;
    private const float SecondsBetweenCards = 0.35f;

    /// <summary>True between the start of a player turn (after set-up) and the end of that turn.</summary>
    private static bool _playPhase;
    /// <summary>Counts turn starts and ends, so a drive that outlives its turn stops.</summary>
    private static int _turnGen;
    private static bool _driving;
    /// <summary>True while the teammates (or the network for 老大) are playing a turn.</summary>
    internal static bool Driving => _driving;
    private static CombatState? _state;

    internal static void OnTurnStarted(CombatState cs)
    {
        _state = cs;
        _turnGen++;
        _playPhase = cs.CurrentSide == CombatSide.Player;
        if (_playPhase && Team.Active)
            Callable.From(() => TaskHelper.RunSafely(Drive(cs, _turnGen))).CallDeferred();
    }

    internal static void OnTurnOver()
    {
        _playPhase = false;
        _turnGen++;
    }

    internal static void OnCombatOver()
    {
        Tactics.OnCombatSetUp();
        _playPhase = false;
        _turnGen++;
        _state = null;
    }

    internal static void OnPlayerDied(Player player)
    {
        if (!LocalContext.IsMe(player))
        {
            StretcherSpireMod.Note($"teammate #{player.NetId} ({player.Character.Id.Entry}) is down");
            return;
        }
        StretcherSpireMod.Note("老大 is down" + (_playPhase ? " during the play phase" : ""));
        CombatState? cs = _state;
        if (!_playPhase || _driving || cs == null || !cs.Players.Contains(player))
            return;
        if (_actedGen != _turnGen && Switches.Combat)
        {
            // 老大先请: the teammates had not played yet; they play, then end the turn for the fallen 老大
            int gen = _turnGen;
            _driving = true;
            _actedGen = gen;
            _driveStart = Now;
            Callable.From(() => TaskHelper.RunSafely(PlayThenEnd(cs, gen))).CallDeferred();
        }
        else
            PassIfBossDown(cs, "老大 fell", _turnGen);
    }

    private static bool StillOn(int gen) => gen == _turnGen && _playPhase && CombatManager.Instance.IsInProgress;

    /// <summary>Longest time 老大's End Turn is held while the teammates play for 老大先请 (then it goes through).</summary>
    internal const double HoldSeconds = 45;
    /// <summary>The turn generation in which the teammates played (or are playing); -1 when they have not.</summary>
    private static int _actedGen = -1;
    private static double _driveStart;
    private static double Now => Time.GetTicksMsec() / 1000.0;

    private static async Task Drive(CombatState cs, int gen)
    {
        _driving = true;
        _actedGen = gen;
        _driveStart = Now;
        Tactic tactic = Tactic.Plain;
        try
        {
            await Cmd.Wait(0.6f);
            await Tactics.Decide(cs);   // asks once per combat, before the teammates' first move
            Banter.Opening(cs);         // opening line (台词库 v2), round 1 only, after the tactic line
            tactic = Tactics.Effective(cs);
            if (!Switches.Combat)
                StretcherSpireMod.Note("teammates sit this turn out (switch combat=off)");
            else if (tactic == Tactic.First && BossAlive(cs))
            {
                _actedGen = -1;
                StretcherSpireMod.Note("老大先请: teammates wait for 老大's End Turn");
                Banter.ArmIdle(cs);
                return;
            }
            else
            {
                _driveStart = Now;
                await PlayMates(cs, gen, avoidKills: tactic == Tactic.Kill);
                if (tactic == Tactic.Kill && StillOn(gen))
                    try { Banter.AfterMatesLeftKill(cs); } catch (Exception e) { StretcherSpireMod.Note("banter leave_lethal failed: " + e.Message); }
                if (tactic == Tactic.Drool)
                    await PlayBoss(cs, gen);
            }
        }
        catch (Exception e) { StretcherSpireMod.Note("teammate turn failed: " + e); }
        finally { _driving = false; }
        if (tactic != Tactic.Drool && StillOn(gen) && BossAlive(cs)) Banter.ArmIdle(cs);
        Finish(cs, gen, "teammates done");
    }

    /// <summary>
    /// 老大先请: 老大 pressed End Turn. True when the press is taken over (the teammates play now and then end the turn, or
    /// they are still playing); false when it should go through.
    /// </summary>
    internal static bool InterceptEndTurn()
    {
        CombatState? cs = _state;
        if (cs == null || !_playPhase || !Switches.Combat || Tactics.Effective(cs) != Tactic.First || !BossAlive(cs)) return false;
        Player me = cs.Players.First(LocalContext.IsMe);
        if (CombatManager.Instance.IsPlayerReadyToEndTurn(me)) return false;
        if (_driving)
        {
            if (Now - _driveStart < HoldSeconds) { StretcherSpireMod.Note("老大先请: End Turn held, teammates still playing"); return true; }
            StretcherSpireMod.Note($"老大先请: teammates still playing after {HoldSeconds} s, End Turn goes through");
            return false;
        }
        if (_actedGen == _turnGen) return false;
        int gen = _turnGen;
        _driving = true;
        _actedGen = gen;
        _driveStart = Now;
        StretcherSpireMod.Note("老大先请: End Turn pressed, teammates play first");
        Callable.From(() => TaskHelper.RunSafely(PlayThenEnd(cs, gen))).CallDeferred();
        return true;
    }

    private static async Task PlayThenEnd(CombatState cs, int gen)
    {
        try { await PlayMates(cs, gen, avoidKills: false); }
        catch (Exception e) { StretcherSpireMod.Note("teammate turn failed: " + e); }
        finally { _driving = false; }
        if (BossAlive(cs)) EndBossTurn(cs, gen, "老大先请");
        Finish(cs, gen, "teammates done");
    }

    private static bool BossAlive(CombatState cs) => cs.Players.FirstOrDefault(LocalContext.IsMe) is { } me && !me.Creature.IsDead;

    private static void Finish(CombatState cs, int gen, string why)
    {
        if (StillOn(gen))
            PassIfBossDown(cs, why, gen);
        else
            StretcherSpireMod.Note($"{why}, turn already over (gen {gen}/{_turnGen}, playPhase={_playPhase}, inProgress={CombatManager.Instance.IsInProgress})");
    }

    /// <summary>Ends 老大's turn the way the End Turn button does (an EndPlayerTurnAction through the action queue).</summary>
    private static void EndBossTurn(CombatState cs, int gen, string why)
    {
        Callable.From(() =>
        {
            try
            {
                Player? me = cs.Players.FirstOrDefault(LocalContext.IsMe);
                if (!StillOn(gen) || me == null || me.Creature.IsDead || CombatManager.Instance.IsPlayerReadyToEndTurn(me)) return;
                StretcherSpireMod.Note($"{why}: 老大's turn ends");
                RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(new EndPlayerTurnAction(me, me.PlayerCombatState!.TurnNumber));
            }
            catch (Exception e) { StretcherSpireMod.Note($"{why}: ending the turn failed, 老大 ends it: " + e); }
        }).CallDeferred();
    }

    private static async Task PlayMates(CombatState cs, int gen, bool avoidKills)
    {
        foreach (Player mate in cs.Players.Where(p => !LocalContext.IsMe(p)).ToList())
        {
            if (!StillOn(gen) || BossEndedTurn(cs))
                break;
            if (mate.Creature.IsDead)
                continue;
            await PlayTurn(cs, gen, mate, avoidKills, boss: false);
        }
    }

    /// <summary>
    /// 本老大要流口水: the network plays 老大's turn, then ends it. If the network fails or a card waits too long (a choice
    /// 老大 has to make on screen), it stops and leaves the rest of the turn to 老大.
    /// </summary>
    private static async Task PlayBoss(CombatState cs, int gen)
    {
        Player? me = cs.Players.FirstOrDefault(LocalContext.IsMe);
        if (me == null || me.Creature.IsDead || !StillOn(gen) || BossEndedTurn(cs)) return;
        if (await PlayTurn(cs, gen, me, avoidKills: false, boss: true))
            EndBossTurn(cs, gen, "流口水");
        else
            StretcherSpireMod.Note("流口水: the network stopped early, the rest of the turn is 老大's");
    }

    /// <summary>One player's cards and potions for this turn. True when the player finished normally (ended or capped).</summary>
    private static async Task<bool> PlayTurn(CombatState cs, int gen, Player mate, bool avoidKills, bool boss)
    {
        int played = 0;
        bool finished = false;
        // AlphaDefect's network for the teammate's character (Ai/TeammatePolicy.cs); characters without one, or after a network failure: rules.
        bool net = Switches.CombatNet && TeammatePolicy.Handles(mate);
        if (boss && !net) return false;
        Func<CombatChoice, bool>? avoid = avoidKills ? c => c.Card != null && KillLeave.StealsKill(cs, c.Card, c.Target) : null;
        double cardSeconds = boss ? 60 : 8;    // 老大 may have to pick a card on screen
        while (StillOn(gen) && (boss || !BossEndedTurn(cs)) && !mate.Creature.IsDead)
        {
            if (played >= (net ? MaxNetActionsPerTurn : MaxPlaysPerTurn)) { finished = true; break; }
            if (!await QueueIdle(gen) || !cs.Enemies.Any(e => e.IsAlive))
                break;
            if (boss && CombatManager.Instance.IsPlayerReadyToEndTurn(mate))
                break;
            CardModel? card;
            Creature? target;
            if (net)
            {
                TeammatePick? np = TeammatePolicy.Choose(mate, avoid);
                if (np == null) { if (boss) break; net = false; continue; }
                if (np.Choice == null) { finished = true; break; }   // the network ends its turn (a teammate never ends it for 老大)
                if (np.Choice.Potion is { } potion)
                {
                    if (!await UsePotion(mate, potion, np.Choice.Target))
                        break;
                    played++;
                    await Cmd.Wait(SecondsBetweenCards);
                    continue;
                }
                (card, target) = (np.Choice.Card!, np.Choice.Target);
            }
            else
            {
                (CardModel card, Creature? target)? pick = PickCard(cs, mate, avoidKills);
                if (pick == null) { finished = true; break; }
                (card, target) = pick.Value;
            }
            StretcherSpireMod.Note($"#{mate.NetId}{(boss ? " (老大)" : "")} {mate.Character.Id.Entry} plays {card.Id.Entry}" + (target == null ? "" : $" → {target.Name}"));
            var action = new PlayCardAction(card, target);
            RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(action);
            if (!await Team.Within(action.CompletionTask, cardSeconds))
            {
                StretcherSpireMod.Note($"#{mate.NetId}: card {card.Id.Entry} still {action.State} after {cardSeconds} s; stops for this turn");
                break;
            }
            StretcherSpireMod.Note($"#{mate.NetId}: {card.Id.Entry} → {action.State}");
            played++;
            await Cmd.Wait(SecondsBetweenCards);
        }
        if (played >= MaxNetActionsPerTurn)
            StretcherSpireMod.Note($"#{mate.NetId}: {played} actions this turn, safety cap reached");
        StretcherSpireMod.Note($"#{mate.NetId} {mate.Character.Id.Entry} done: {played} card(s), {mate.PlayerCombatState?.Hand.Cards.Count ?? 0} left in hand, energy {mate.PlayerCombatState?.Energy}");
        return finished || !cs.Enemies.Any(e => e.IsAlive);
    }

    /// <summary>
    /// A teammate drinks a potion the way the game's potion popup does (PotionModel.EnqueueManualUse: a UsePotionAction
    /// through ActionQueueSynchronizer.RequestEnqueue, like cards). Waits until the potion has left the belt or was
    /// cancelled; false after 8 s.
    /// </summary>
    private static async Task<bool> UsePotion(Player mate, PotionModel potion, Creature? target)
    {
        StretcherSpireMod.Note($"#{mate.NetId} {mate.Character.Id.Entry} uses {potion.Id.Entry}" + (target == null ? "" : $" → {target.Name}"));
        potion.EnqueueManualUse(target);
        for (int i = 0; i < 80; i++)
        {
            await Team.Delay(0.1);
            if (!mate.Potions.Contains(potion) || !potion.IsQueued)
            {
                StretcherSpireMod.Note($"#{mate.NetId}: {potion.Id.Entry} " + (mate.Potions.Contains(potion) ? "cancelled" : "used"));
                return !mate.Potions.Contains(potion);
            }
        }
        StretcherSpireMod.Note($"#{mate.NetId}: potion {potion.Id.Entry} still queued after 8 s; teammate stops for this turn");
        return false;
    }

    /// <summary>
    /// Waits (at most 3 s) until no player's action is running, so a teammate decides on a settled state and not in the
    /// middle of 老大's card. False when the turn ended meanwhile.
    /// </summary>
    private static async Task<bool> QueueIdle(int gen)
    {
        for (int i = 0; i < 30 && StillOn(gen); i++)
        {
            bool busy;
            try { busy = RunManager.Instance.ActionQueueSet.AreAnyPlayerDrivenActionsBeingExecuted(); }
            catch { return StillOn(gen); }
            if (!busy) return StillOn(gen);
            await Team.Delay(0.1);
        }
        return StillOn(gen);
    }

    private static bool BossEndedTurn(CombatState cs)
    {
        Player? me = cs.Players.FirstOrDefault(LocalContext.IsMe);
        return me != null && !me.Creature.IsDead && CombatManager.Instance.IsPlayerReadyToEndTurn(me);
    }

    /// <summary>Dumb rule: the first card in hand that can be played; attacks go at the weakest enemy.</summary>
    private static (CardModel, Creature?)? PickCard(CombatState cs, Player mate, bool avoidKills)
    {
        var hand = mate.PlayerCombatState?.Hand.Cards;
        if (hand == null)
            return null;
        Creature? weakest = cs.HittableEnemies.Where(e => e.IsAlive).OrderBy(e => e.CurrentHp).FirstOrDefault();
        Player? boss = cs.Players.FirstOrDefault(LocalContext.IsMe);
        Creature? ally = boss != null && boss.Creature.IsAlive ? boss.Creature : mate.Creature;
        foreach (CardModel card in hand.ToList())
        {
            Creature? target = card.TargetType switch
            {
                TargetType.AnyEnemy => weakest,
                TargetType.AnyAlly => ally,
                _ => null,
            };
            if (card.CanPlayTargeting(target) && !(avoidKills && KillLeave.StealsKill(cs, card, target)))
                return (card, target);
        }
        return null;
    }

    private static void PassIfBossDown(CombatState cs, string why, int gen)
    {
        if (!Team.Active)
            return;
        Player? me = cs.Players.FirstOrDefault(LocalContext.IsMe);
        if (me == null || !me.Creature.IsDead)
            return;
        Player? mate = cs.Players.FirstOrDefault(p => !LocalContext.IsMe(p) && !p.Creature.IsDead);
        if (mate == null)
        {
            StretcherSpireMod.Note($"{why}: no living teammate to end the turn");
            return;
        }
        Callable.From(() =>
        {
            try
            {
                if (!StillOn(gen))
                {
                    StretcherSpireMod.Note($"{why}: turn pass skipped (gen {gen}/{_turnGen}, playPhase={_playPhase}, inProgress={CombatManager.Instance.IsInProgress})");
                    return;
                }
                StretcherSpireMod.Note($"{why}: teammate #{mate.NetId} ends the turn for the fallen 老大");
                PlayerCmd.EndTurn(mate, canBackOut: false);
            }
            catch (Exception e) { StretcherSpireMod.Note("turn pass failed: " + e); }
        }).CallDeferred();
    }
}

/// <summary>
/// A card that asks its owner to choose (discard a card, pick a target card...) pauses its action. After the choice,
/// only the local player's game asks to resume it; for a remote player the resume would come over the network. For a
/// teammate nothing comes, so the action, and with it the end of the turn, would wait forever. Ask for the resume
/// here on the teammate's behalf (their choice itself is answered by <see cref="TeammateChoiceSkip"/>).
/// </summary>
[HarmonyPatch(typeof(GameActionPlayerChoiceContext), nameof(GameActionPlayerChoiceContext.SignalPlayerChoiceEnded))]
internal static class ResumeTeammateAfterChoice
{
    private static void Prefix(GameActionPlayerChoiceContext __instance)
    {
        try
        {
            GameAction action = __instance.Action;
            if (!Team.Active || action.OwnerId == LocalContext.NetId || action.Id == null)
                return;
            StretcherSpireMod.Note($"resume teammate #{action.OwnerId}'s action after its choice: {action}");
            RunManager.Instance.ActionQueueSynchronizer.RequestResumeActionAfterPlayerChoice(action);
        }
        catch (Exception e) { StretcherSpireMod.Note("teammate resume failed: " + e); }
    }
}

[HarmonyPatch(typeof(CombatManager), nameof(CombatManager.HandlePlayerDeath))]
internal static class NoticePlayerDeath
{
    private static void Prefix(Player player)
    {
        try { if (Team.Active) DeadBossTurnPass.OnPlayerDied(player); }
        catch (Exception e) { StretcherSpireMod.Note("death notice failed: " + e); }
    }
}

/// <summary>Diagnostics for shared events: which event began, and every option 老大 picks.</summary>
[HarmonyPatch(typeof(EventSynchronizer), nameof(EventSynchronizer.BeginEvent))]
internal static class LogEventBegin
{
    private static void Postfix(EventSynchronizer __instance, EventModel canonicalEvent)
    {
        try
        {
            if (Team.Active)
                StretcherSpireMod.Note($"event begins: {canonicalEvent.Id.Entry}, shared={__instance.IsShared}");
        }
        catch (Exception e) { StretcherSpireMod.Note("event log failed: " + e.GetType().Name); }
    }
}
