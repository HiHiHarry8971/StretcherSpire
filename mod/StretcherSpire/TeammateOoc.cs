using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using StretcherSpire.Ai;
using Sts2Headless;

namespace StretcherSpire;

/// <summary>
/// Answers for a teammate's next remote choice (PlayerChoiceSynchronizer.WaitForRemoteChoice, see
/// <see cref="TeammateChoiceSkip"/>): set by the code that starts a teammate's choice, evaluated when the game asks.
/// A provider that returns null (or no provider) means "skip".
/// </summary>
internal static class TeammateAnswers
{
    private static readonly Dictionary<ulong, Func<PlayerChoiceResult?>> Providers = new();

    internal static void Set(Player p, Func<PlayerChoiceResult?> provider) => Providers[p.NetId] = provider;
    internal static void Clear(Player p) => Providers.Remove(p.NetId);

    internal static PlayerChoiceResult? Ask(Player p)
    {
        if (!Providers.TryGetValue(p.NetId, out var f)) return null;
        try { return f(); }
        catch (Exception e) { StretcherSpireMod.Note($"#{p.NetId} answer failed, skip: " + e); return null; }
    }
}

/// <summary>
/// Teammates' reward sets, in every room (combat, events, rest-site extras...). The game makes a reward set for every
/// player but only the local player's is ever selected; a teammate's set would stay open forever, and a flow that awaits
/// it (an event option, a rest-site heal with extra rewards) would never end. For each teammate set:
/// gold is taken (AlphaDefect took gold automatically), then
/// - switch other_rewards on: like AlphaDefect's rewards screen: relics without downside are taken, then the network
///   picks among "领 X" (any reward) and "离开", repeatedly;
/// - other_rewards off: every card reward in turn (0.0.7).
/// A card reward is opened the way a remote player's selection arrives (RewardsSetSynchronizer.SelectRewardForPlayer),
/// and its remote choice is answered by the network over the cards and "Skip". Every selection has a timeout. At the
/// end whatever is left is skipped and the set closes (skipped rewards get the game's own OnSkipped). Failures: skip, logged.
/// </summary>
[HarmonyPatch(typeof(RewardsSetSynchronizer), nameof(RewardsSetSynchronizer.BeginRewardsSet))]
internal static class TeammateCardRewards
{
    private static readonly MethodInfo SelectFor = AccessTools.Method(typeof(RewardsSetSynchronizer), "SelectRewardForPlayer", new[] { typeof(Player), typeof(int) });
    private static readonly MethodInfo SkipTop = AccessTools.Method(typeof(RewardsSetSynchronizer), "SkipRewardsSetOnStackTopForPlayer", new[] { typeof(Player) });
    private static readonly MethodInfo StateFor = AccessTools.Method(typeof(RewardsSetSynchronizer), "GetRewardStateForPlayer", new[] { typeof(Player) });
    private const int MaxSteps = 12;
    private static HashSet<string>? _noDownside;

    private static void Postfix(RewardsSetSynchronizer __instance, RewardsSet set)
    {
        try
        {
            if (!Switches.Rewards || !Team.Active || LocalContext.IsMe(set.Player))
                return;
            Callable.From(() => TaskHelper.RunSafely(Take(__instance, set))).CallDeferred();
        }
        catch (Exception e) { StretcherSpireMod.Note("teammate rewards failed: " + e); }
    }

    private static async Task Take(RewardsSetSynchronizer sync, RewardsSet set)
    {
        Player mate = set.Player;
        var attempted = new HashSet<Reward>();
        string room = set.Room?.GetType().Name ?? "?";
        StretcherSpireMod.Note($"#{mate.NetId} rewards ({room}): {string.Join(", ", set.Rewards.Select(OocChoices.RewardLabel))}");
        try
        {
            foreach (var gold in set.Rewards.OfType<GoldReward>().ToList())
            {
                attempted.Add(gold);
                if (!await Select(sync, set, gold, "gold")) return;
            }
            if (Switches.OtherRewards)
                await Screen(sync, set, attempted);
            else
                foreach (var cr in set.Rewards.OfType<CardReward>().ToList())
                {
                    if (cr.SuccessfullySelected) continue;
                    attempted.Add(cr);
                    if (!await OpenCardReward(sync, set, cr, attempted)) return;
                }
        }
        catch (Exception e) { StretcherSpireMod.Note($"#{mate.NetId} rewards failed: " + e); }
        finally { Close(sync, set); }
        StretcherSpireMod.Note($"#{mate.NetId} rewards done: deck {PileType.Deck.GetPile(mate).Cards.Count} cards, gold {mate.Gold}, potions {mate.Potions.Count()}, relics {mate.Relics.Count}");
    }

    /// <summary>AlphaDefect's rewards screen for a teammate (upstream RewardsFlow.Select, without potion use or discards).</summary>
    private static async Task Screen(RewardsSetSynchronizer sync, RewardsSet set, HashSet<Reward> attempted)
    {
        Player mate = set.Player;
        for (int step = 0; step < MaxSteps && !sync.IsRewardsSetCompleted(set); step++)
        {
            if (set.Rewards.FirstOrDefault(r => r is RelicReward rr && rr.ParentRewardSet == null && NoDownside.Contains(rr.Relic?.Id.Entry ?? "")
                    && !r.SuccessfullySelected && !attempted.Contains(r)) is { } free)
            {
                attempted.Add(free);
                if (!await Select(sync, set, free, "relic (no downside)")) return;
                continue;
            }
            var available = set.Rewards.Where(r => !r.SuccessfullySelected && !attempted.Contains(r))
                .Where(r => r is not PotionReward || mate.HasOpenPotionSlots).ToList();
            if (available.Count == 0) return;
            Reward? choice = null;
            bool leave = false;
            var d = OocChoices.Rewards(mate, set, available, set.Room is CombatRoom, r => () => choice = r, () => leave = true, _ => () => { }, (_, _) => () => { });
            int? pick;
            RewardsFlow.ActiveSet = set;
            try { pick = TeammatePolicy.Pick(mate, d, ch => ch.Kind is ActionKind.TakeReward or ActionKind.Leave, "rewards"); }
            finally { RewardsFlow.ActiveSet = null; }
            if (pick == null) return;
            _ = d.Choices[pick.Value].Run();
            if (leave || choice == null) return;
            attempted.Add(choice);
            bool ok = choice is CardReward cr ? await OpenCardReward(sync, set, cr, attempted) : await Select(sync, set, choice, OocChoices.RewardLabel(choice));
            if (!ok) return;
        }
    }

    private static async Task<bool> OpenCardReward(RewardsSetSynchronizer sync, RewardsSet set, CardReward cr, HashSet<Reward> attempted)
    {
        Player mate = set.Player;
        bool asked = false;
        // CardReward.OnSelect asks again (synchronously) after an answer that keeps the screen open: the second answer is "skip"
        TeammateAnswers.Set(mate, () => asked ? null : Decide(mate, set, cr, attempted, ref asked));
        try { return await Select(sync, set, cr, "card reward"); }
        finally { TeammateAnswers.Clear(mate); }
    }

    private static PlayerChoiceResult? Decide(Player mate, RewardsSet set, CardReward cr, HashSet<Reward> attempted, ref bool asked)
    {
        asked = true;
        var cards = cr.Cards.ToList();
        var alts = CardRewardAlternative.Generate(cr).Select(a => a.OptionId).ToList();
        int chosen = -1;
        RewardsFlow.ActiveSet = set; RewardsFlow.ActiveChoice = cr; RewardsFlow.ActiveAttempted = attempted;
        try
        {
            var d = OocChoices.CardReward(cards, alts, k => () => chosen = k);
            int? pick = TeammatePolicy.Pick(mate, d, ch => ch.Kind == ActionKind.PickCardReward || (ch.Kind == ActionKind.CardRewardAlt && ch.Label == "Skip"), "card reward");
            if (pick == null) return null;
            _ = d.Choices[pick.Value].Run();
            return chosen < 0 ? null : PlayerChoiceResult.FromIndex(chosen);
        }
        finally { RewardsFlow.ActiveSet = null; RewardsFlow.ActiveChoice = null; RewardsFlow.ActiveAttempted = null; }
    }

    /// <summary>How long one reward selection for a teammate may take before it is given up (it then dangles, harmlessly).</summary>
    internal const double SelectTimeout = 10;

    /// <summary>Selects one reward of a teammate's set; false when it timed out (then nothing more is selected from this set).</summary>
    private static async Task<bool> Select(RewardsSetSynchronizer sync, RewardsSet set, Reward r, string what)
    {
        int index = set.Rewards.ToList().IndexOf(r);
        if (index < 0 || !OnTop(sync, set)) { StretcherSpireMod.Note($"#{set.Player.NetId} {what}: set not on top any more, skipped"); return false; }
        try
        {
            var t = (Task)SelectFor.Invoke(sync, new object[] { set.Player, index })!;
            if (!await Team.Within(t, SelectTimeout))
            {
                StretcherSpireMod.Note($"#{set.Player.NetId} {what}: no answer after {SelectTimeout} s, given up");
                return false;
            }
            await t;    // rethrows its exception, if any
            StretcherSpireMod.Note($"#{set.Player.NetId} {what}: {(r.SuccessfullySelected ? "taken" : "skipped")}");
        }
        catch (Exception e) { StretcherSpireMod.Note($"#{set.Player.NetId} {what} failed, skipped: " + (e.InnerException ?? e)); }
        return true;
    }

    /// <summary>The game selects and skips on the top of a player's reward stack only: is this set on top?</summary>
    private static bool OnTop(RewardsSetSynchronizer sync, RewardsSet set)
    {
        var stack = Traverse.Create(StateFor.Invoke(sync, new object[] { set.Player })).Field("rewardsStack").GetValue<IList>();
        return stack.Count > 0 && ReferenceEquals(Traverse.Create(stack[stack.Count - 1]).Field("set").GetValue<RewardsSet>(), set);
    }

    /// <summary>Skips what is left, so the set completes and nothing waits on it; only when it is on top of the stack.</summary>
    private static void Close(RewardsSetSynchronizer sync, RewardsSet set)
    {
        try
        {
            if (sync.IsRewardsSetCompleted(set)) return;
            if (!OnTop(sync, set)) { StretcherSpireMod.Note($"#{set.Player.NetId} rewards: set not on top, left open"); return; }
            SkipTop.Invoke(sync, new object[] { set.Player });
            StretcherSpireMod.Note($"#{set.Player.NetId} rewards: rest skipped, set closed");
        }
        catch (Exception e) { StretcherSpireMod.Note($"#{set.Player.NetId} rewards: closing failed: " + (e.InnerException ?? e)); }
    }

    /// <summary>AlphaDefect's list of relics without downside (no_downside_relics.txt in the mod folder); empty if missing.</summary>
    private static HashSet<string> NoDownside
    {
        get
        {
            if (_noDownside != null) return _noDownside;
            try
            {
                string path = System.IO.Path.Combine(ModDependencies.ModDir, "no_downside_relics.txt");
                _noDownside = System.IO.File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToHashSet();
            }
            catch (Exception e)
            {
                StretcherSpireMod.Note("no_downside_relics.txt not read, every relic goes to the network: " + e.Message);
                _noDownside = new HashSet<string>();
            }
            return _noDownside;
        }
    }
}

/// <summary>
/// Rest site: a moment after the rest site begins, each teammate chooses one of its own options with the network
/// (heal, smith...), the way a remote player's choice arrives (RestSiteSynchronizer.ChooseOption). Smith's card pick goes
/// through <see cref="TeammateCardSelector"/>. The teammate then leaves its rest site. If anything fails, or 老大
/// leaves first, <see cref="SkipTeammateRestSites"/> closes the teammate's site as before, so everyone can leave.
/// </summary>
[HarmonyPatch(typeof(RestSiteSynchronizer), nameof(RestSiteSynchronizer.BeginRestSite))]
internal static class TeammateRestChoice
{
    private static readonly MethodInfo ChooseOption = AccessTools.Method(typeof(RestSiteSynchronizer), "ChooseOption", new[] { typeof(Player), typeof(int) });
    private static readonly FieldInfo SitesField = AccessTools.Field(typeof(RestSiteSynchronizer), "_restSites");

    private static void Postfix(RestSiteSynchronizer __instance)
    {
        if (Switches.RestSite && Team.Active)
            Callable.From(() => TaskHelper.RunSafely(Run(__instance))).CallDeferred();
    }

    private static async Task Run(RestSiteSynchronizer sync)
    {
        try
        {
            // let the room and its nodes come up first: the option events drive the teammates' animations
            var tree = (SceneTree)Engine.GetMainLoop();
            await tree.ToSignal(tree.CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
            foreach (Player mate in Team.Teammates().ToList())
                await One(sync, mate);
        }
        catch (Exception e) { StretcherSpireMod.Note("teammate rest sites failed: " + e); }
    }

    private const double ChoiceTimeout = 10;

    private static async Task One(RestSiteSynchronizer sync, Player mate)
    {
        int slot = RunManager.Instance.DebugOnlyGetState()!.GetPlayerSlotIndex(mate);
        object site = ((IList)SitesField.GetValue(sync)!)[slot]!;
        var tcs = Traverse.Create(site).Field("completionTaskSource").GetValue<TaskCompletionSource>();
        if (tcs.Task.IsCompleted || mate.Creature.IsDead)
            return;
        var opts = sync.GetOptionsForPlayer(mate);
        var d = new Decision(DecisionKind.RestSite);
        int chosen = -1;
        foreach (int i in OocChoices.RestOptions(mate, opts, _ => false))
        {
            int k = i;
            d.Add(ActionKind.RestOption, opts[i].OptionId, () => chosen = k, a: opts[i]);
        }
        if (d.Choices.Count == 0) { StretcherSpireMod.Note($"#{mate.NetId} rest site: no option"); return; }
        OocChoices.AddPotions(d, mate, _ => () => { });
        int? pick = TeammatePolicy.Pick(mate, d, ch => ch.Kind == ActionKind.RestOption && (Switches.Smith || ch.A is not SmithRestSiteOption), "rest site");
        if (pick == null) return;
        _ = d.Choices[pick.Value].Run();
        string label = opts[chosen].OptionId;
        try
        {
            string result;
            // the selector answers Smith's card pick only; any other option's card choice stays a skip. It is popped
            // when the choice ends or times out, so it never outlives this teammate's choice.
            using (opts[chosen] is SmithRestSiteOption ? RunManager.Instance.CardSelectorStack.PushSelector(mate, new TeammateCardSelector(mate, "smith")) : null)
            {
                var t = (Task<bool>)ChooseOption.Invoke(sync, new object[] { mate, chosen })!;
                result = !await Team.Within(t, ChoiceTimeout) ? $"no result after {ChoiceTimeout} s, given up" : await t ? "done" : "not done";
            }
            StretcherSpireMod.Note($"#{mate.NetId} rest site: {label} → {result}, HP {mate.Creature.CurrentHp}/{mate.Creature.MaxHp}");
        }
        catch (Exception e) { StretcherSpireMod.Note($"#{mate.NetId} rest site choice failed: " + (e.InnerException ?? e)); }
        finally
        {
            // one choice per rest site (as the headless engine does by default); the teammate leaves
            Traverse.Create(site).Field("options").Method("Clear").GetValue();
            tcs.TrySetResult();
        }
    }
}

/// <summary>
/// Treasure: the game casts a random vote for every teammate when relic picking begins (VoteForDummyPlayers), so the
/// room never waits on them. Just before 老大's vote counts (老大's PickRelicAction calls OnPicked), each teammate
/// replaces that random vote with the network's choice over the relics and "skip"; 老大's relic is in the frame but not
/// available to it, except for 后担's rare 手滑 (<see cref="Slips"/>). On any failure the random vote stands.
/// </summary>
[HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.OnPicked))]
internal static class TeammateRelicVotes
{
    private static bool _inside;

    private static void Prefix(TreasureRoomRelicSynchronizer __instance, Player player, int? index, int roundIndex)
    {
        if (_inside || !Switches.Treasure || !Team.Active || !LocalContext.IsMe(player))
            return;
        _inside = true;
        TreasureVotesHidden.MatesCast = true;   // from here on the teammates' votes are theirs and may show
        try
        {
            var relics = __instance.CurrentRelics;
            if (relics == null || relics.Count == 0) return;
            foreach (Player mate in Team.Teammates().ToList())
            {
                try
                {
                    int? vote = Decide(mate, relics, index);
                    if (vote == NoVote) { StretcherSpireMod.Note($"#{mate.NetId} treasure: no decision, the game's random vote stands"); continue; }
                    __instance.OnPicked(mate, vote, roundIndex);
                    StretcherSpireMod.Note($"#{mate.NetId} treasure: votes {(vote == null ? "skip" : relics[vote.Value].Id.Entry)} (老大: {(index == null ? "skip" : relics[index.Value].Id.Entry)})");
                }
                catch (Exception e) { StretcherSpireMod.Note($"#{mate.NetId} treasure vote failed, the game's random vote stands: " + e); }
            }
            // 宝箱 不抢: 老大 took a relic and nobody slipped onto it; once per chest
            if (index != null && !ReferenceEquals(_slipChest, relics) && !ReferenceEquals(_noGrabFor, relics))
            {
                _noGrabFor = relics;
                Banter.Say("treasure_nograb", overlay: true);
            }
        }
        catch (Exception e) { StretcherSpireMod.Note("treasure votes failed: " + e); }
        finally { _inside = false; }
    }

    private const int NoVote = -1;

    /// <summary>The network's vote: a relic index, null for skip, or <see cref="NoVote"/> when there is no decision.</summary>
    private static int? Decide(Player mate, IReadOnlyList<RelicModel> relics, int? bossPick)
    {
        var d = new Decision(DecisionKind.Treasure);
        for (int i = 0; i < relics.Count; i++)
            d.Add(ActionKind.PickRelic, "拿 " + relics[i].Id.Entry, () => { }, a: relics[i]);   // choice i is relic i
        d.Add(ActionKind.SkipRelic, "跳过", () => { });
        OocChoices.AddPotions(d, mate, _ => () => { });
        int? pick = TeammatePolicy.Pick(mate, d, ch => ch.Kind == ActionKind.SkipRelic || (ch.Kind == ActionKind.PickRelic && !ReferenceEquals(ch.A, bossPick is { } b ? relics[b] : null)), "treasure");
        if (pick == null) return NoVote;
        if (bossPick is { } bp && !ReferenceEquals(_rolledFor, relics) && Slips(mate, bp, TeammatePolicy.LastLogits)) return bp;
        return d.Choices[pick.Value].Kind == ActionKind.PickRelic ? pick : null;
    }

    /// <summary>Logit lead 老大's relic needs over 后担's best other choice before 后担 may 手滑 (e^1.0: about 2.7 times as likely).</summary>
    private const float SlipMargin = 1.0f;
    private const double SlipChance = 0.35;
    private static readonly Random SlipRng = new(); // never the game's RNG, and never the rock-paper-scissors outcome
    private static (RunState? Run, int Act) _slipped;
    private static object? _rolledFor;
    /// <summary>The chest (its relic list) in which 后担 slipped, and the one 不抢 was rolled for.</summary>
    private static object? _slipChest, _noGrabFor;

    /// <summary>
    /// 手滑 (docs/danjia-voice.md, 宝箱): 后担 also votes for 老大's relic when the network rates it first for 后担 by
    /// <see cref="SlipMargin"/> over every other choice (relics, skip, potions), then with <see cref="SlipChance"/>, at most once
    /// per act (per loaded run: reloading resets it). The contest outcome is never looked at.
    /// </summary>
    private static bool Slips(Player mate, int bossPick, float[]? lg)
    {
        if (!Switches.Slip || lg == null || bossPick < 0 || bossPick >= lg.Length) return false;
        List<Player> mates = Team.Teammates().ToList();
        if (mates.Count < 2 || mates[1] != mate) return false;     // only 后担 slips
        RunState? rs = RunManager.Instance.DebugOnlyGetState();
        if (rs == null || (ReferenceEquals(_slipped.Run, rs) && _slipped.Act == rs.CurrentActIndex)) return false;
        float other = float.NegativeInfinity;
        for (int i = 0; i < lg.Length; i++) if (i != bossPick) other = Math.Max(other, lg[i]);
        float lead = lg[bossPick] - other;
        _rolledFor = RunManager.Instance.TreasureRoomRelicSynchronizer.CurrentRelics;   // one roll per chest, even if 老大 votes again
        if (lead < SlipMargin) { StretcherSpireMod.Note($"#{mate.NetId} treasure: no 手滑 (lead of 老大's relic {lead:F2} < {SlipMargin})"); return false; }
        double roll = SlipRng.NextDouble();
        if (roll >= SlipChance) { StretcherSpireMod.Note($"#{mate.NetId} treasure: no 手滑 (lead {lead:F2}, roll {roll:F2} ≥ {SlipChance})"); return false; }
        _slipped = (rs, rs.CurrentActIndex);
        StretcherSpireMod.Note($"#{mate.NetId} treasure: 手滑! votes 老大's relic too (lead {lead:F2}, roll {roll:F2}, act {rs.CurrentActIndex})");
        _slipChest = RunManager.Instance.TreasureRoomRelicSynchronizer.CurrentRelics;
        Banter.Say("treasure_slip", overlay: true, actor: mate);
        TreasureOutcome.Watch(mate);
        return true;
    }
}

/// <summary>
/// 宝箱 小弟等老大 (0.1.0): the game's random dummy votes for the teammates (VoteForDummyPlayers, cast when the chest
/// opens) showed as their hands on the relics before 老大 voted. Display only: until <see cref="TeammateRelicVotes"/> casts
/// the teammates' real votes (on 老大's vote), the treasure screens read an empty vote for them. The synchronizer's own
/// vote list is untouched (it still holds the random votes as the fallback), so the chest can never wait on them.
/// GetPlayerVote is read only by the treasure room UI.
/// </summary>
[HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.GetPlayerVote))]
internal static class TreasureVotesHidden
{
    internal static bool MatesCast = true;
    private static readonly TreasureRoomRelicSynchronizer.PlayerVote NotYet = new() { index = null, voteReceived = false };

    private static void Postfix(Player player, ref TreasureRoomRelicSynchronizer.PlayerVote __result)
    {
        try
        {
            if (MatesCast || !Switches.Treasure || !Team.Active || player == null || LocalContext.IsMe(player)) return;
            NotYet.index = null;
            NotYet.voteReceived = false;
            __result = NotYet;
        }
        catch (Exception e) { MatesCast = true; StretcherSpireMod.Note("treasure: hiding the teammates' votes failed, shown: " + e.Message); }
    }
}

[HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.BeginRelicPicking))]
internal static class TreasureVotesHide
{
    private static void Prefix()
    {
        try { TreasureVotesHidden.MatesCast = false; }
        catch (Exception e) { StretcherSpireMod.Note("treasure: hide reset failed: " + e.Message); }
    }
}

/// <summary>
/// 宝箱 后担赢 / 老大赢 (docs/danjia-voice.md): after 后担's 手滑, watches the chest's award (RelicsAwarded, once) for the
/// contest between 老大 and 后担 and says who won, after <see cref="Delay"/> s so the line does not spoil the
/// rock-paper-scissors animation. The outcome is only read after the game decided it, never before.
/// </summary>
internal static class TreasureOutcome
{
    private const double Delay = 5.0;
    private static TreasureRoomRelicSynchronizer? _sync;
    private static Action<List<MegaCrit.Sts2.Core.Entities.TreasureRelicPicking.RelicPickingResult>, bool>? _handler;

    internal static void Watch(Player mate)
    {
        try
        {
            Unwatch();
            var sync = RunManager.Instance.TreasureRoomRelicSynchronizer;
            Action<List<MegaCrit.Sts2.Core.Entities.TreasureRelicPicking.RelicPickingResult>, bool>? h = null;
            h = (results, _) =>
            {
                try { Unwatch(); Award(results, mate); }
                catch (Exception e) { StretcherSpireMod.Note("banter treasure outcome failed: " + e.Message); }
            };
            sync.RelicsAwarded += h;
            _sync = sync;
            _handler = h;
        }
        catch (Exception e) { StretcherSpireMod.Note("banter treasure outcome watch failed: " + e.Message); }
    }

    private static void Unwatch()
    {
        if (_sync != null && _handler != null) _sync.RelicsAwarded -= _handler;
        _sync = null;
        _handler = null;
    }

    private static void Award(List<MegaCrit.Sts2.Core.Entities.TreasureRelicPicking.RelicPickingResult> results, Player mate)
    {
        foreach (var r in results)
        {
            var involved = r.fight?.playersInvolved;
            if (involved == null || !involved.Contains(mate) || !involved.Any(LocalContext.IsMe)) continue;
            string? trigger = r.player == mate ? "treasure_mate_win" : r.player != null && LocalContext.IsMe(r.player) ? "treasure_boss_win" : null;
            StretcherSpireMod.Note($"treasure contest: {r.relic?.Id.Entry} won by #{r.player?.NetId}" + (trigger == null ? "" : $", banter {trigger} in {Delay} s"));
            if (trigger != null) _ = Banter.Later(Delay, () => Banter.Say(trigger, overlay: true));
            return;
        }
    }
}
