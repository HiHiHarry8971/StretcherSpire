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
/// Card rewards after combat. The game makes a reward set for every player, but only the local player's is ever
/// selected. For each teammate's set: take its gold (AlphaDefect's training runs took gold automatically), then open
/// each card reward the way a remote player's selection arrives (RewardsSetSynchronizer.SelectRewardForPlayer), so
/// the game's own CardReward.OnSelect adds the card to the deck. Its remote choice is answered by the Ironclad network
/// over the cards and "Skip" (a reroll is in the frame but never taken). Any failure: skip, logged.
/// </summary>
[HarmonyPatch(typeof(RewardsSetSynchronizer), nameof(RewardsSetSynchronizer.BeginRewardsSet))]
internal static class TeammateCardRewards
{
    private static readonly MethodInfo SelectFor = AccessTools.Method(typeof(RewardsSetSynchronizer), "SelectRewardForPlayer", new[] { typeof(Player), typeof(int) });

    private static void Postfix(RewardsSetSynchronizer __instance, RewardsSet set)
    {
        try
        {
            if (!Team.Active || LocalContext.IsMe(set.Player) || set.Room is not CombatRoom)
                return;
            Callable.From(() => TaskHelper.RunSafely(Take(__instance, set))).CallDeferred();
        }
        catch (Exception e) { StretcherSpireMod.Note("teammate rewards failed: " + e); }
    }

    private static async Task Take(RewardsSetSynchronizer sync, RewardsSet set)
    {
        Player mate = set.Player;
        var attempted = new HashSet<Reward>();
        foreach (var gold in set.Rewards.OfType<GoldReward>().ToList())
        {
            attempted.Add(gold);
            await Select(sync, set, gold, "gold");
        }
        foreach (var cr in set.Rewards.OfType<CardReward>().ToList())
        {
            if (cr.SuccessfullySelected) continue;
            attempted.Add(cr);
            bool asked = false;
            // CardReward.OnSelect asks again after an alternative that keeps the screen open: the second answer is "skip"
            TeammateAnswers.Set(mate, () => asked ? null : Decide(mate, set, cr, attempted, ref asked));
            try { await Select(sync, set, cr, "card reward"); }
            finally { TeammateAnswers.Clear(mate); }
        }
        StretcherSpireMod.Note($"#{mate.NetId} rewards done: deck {PileType.Deck.GetPile(mate).Cards.Count} cards, gold {mate.Gold}");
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

    private static async Task Select(RewardsSetSynchronizer sync, RewardsSet set, Reward r, string what)
    {
        int index = -1;
        for (int i = 0; i < set.Rewards.Count; i++) if (set.Rewards[i] == r) index = i;
        try
        {
            await (Task)SelectFor.Invoke(sync, new object[] { set.Player, index })!;
            StretcherSpireMod.Note($"#{set.Player.NetId} {what}: {(r.SuccessfullySelected ? "taken" : "skipped")}");
        }
        catch (Exception e) { StretcherSpireMod.Note($"#{set.Player.NetId} {what} failed, skipped: " + (e.InnerException ?? e)); }
    }
}

/// <summary>
/// Rest site: a moment after the rest site begins, each teammate chooses one of its own options with the network
/// (heal, smith...), the way a remote player's choice arrives (RestSiteSynchronizer.ChooseOption). Smith's card pick goes
/// through <see cref="TeammateUpgradeSelector"/>. The teammate then leaves its rest site. If anything fails, or 老大
/// leaves first, <see cref="SkipTeammateRestSites"/> closes the teammate's site as before, so everyone can leave.
/// </summary>
[HarmonyPatch(typeof(RestSiteSynchronizer), nameof(RestSiteSynchronizer.BeginRestSite))]
internal static class TeammateRestChoice
{
    private static readonly MethodInfo ChooseOption = AccessTools.Method(typeof(RestSiteSynchronizer), "ChooseOption", new[] { typeof(Player), typeof(int) });
    private static readonly FieldInfo SitesField = AccessTools.Field(typeof(RestSiteSynchronizer), "_restSites");

    private static void Postfix(RestSiteSynchronizer __instance)
    {
        if (Team.Active)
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
        int? pick = TeammatePolicy.Pick(mate, d, ch => ch.Kind == ActionKind.RestOption, "rest site");
        if (pick == null) return;
        _ = d.Choices[pick.Value].Run();
        string label = opts[chosen].OptionId;
        try
        {
            bool ok;
            // the selector answers Smith's card pick only; any other option's card choice stays a skip
            using (opts[chosen] is SmithRestSiteOption ? RunManager.Instance.CardSelectorStack.PushSelector(mate, new TeammateUpgradeSelector(mate)) : null)
                ok = await (Task<bool>)ChooseOption.Invoke(sync, new object[] { mate, chosen })!;
            StretcherSpireMod.Note($"#{mate.NetId} rest site: {label} → {(ok ? "done" : "not done")}, HP {mate.Creature.CurrentHp}/{mate.Creature.MaxHp}");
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
/// A teammate's Smith: which card to upgrade, by the network, as AlphaDefect's headless engine asks it (a card choice
/// "选 X" per upgradable card, at least one, no cancel; one card only is taken without asking). Null pick: none.
/// </summary>
internal sealed class TeammateUpgradeSelector(Player mate) : ICardSelector
{
    public Task<IEnumerable<CardModel>> GetSelectedCards(IEnumerable<CardModel> options, int minSelect, int maxSelect)
    {
        var list = options.ToList();
        int max = Math.Min(maxSelect, list.Count);
        int min = Math.Max(Math.Min(minSelect, max), max > 0 ? 1 : 0);
        if (max == 0)
            return Task.FromResult<IEnumerable<CardModel>>(Array.Empty<CardModel>());
        if (min == max && max == list.Count)
            return Task.FromResult<IEnumerable<CardModel>>(list);
        var prompt = CardSelectorPrefs.UpgradeSelectionPrompt;
        var pc = new PendingCardChoice(list, minSelect, maxSelect, true, new SelectInfo(prompt.LocTable, prompt.LocEntryKey, "FromDeckForUpgrade", null));
        var d = new Decision(DecisionKind.CardSelect) { Context = $"选 {min}..{max} 张，已选 0", Selected = 0 };
        for (int i = 0; i < list.Count; i++)
            d.Add(ActionKind.SelectCard, "选 " + list[i].Id.Entry, () => { }, a: list[i], b: Sts2Headless.Observation.UpgradedCopy(list[i]));
        TeammatePolicy.Session.Selecting = pc;
        TeammatePolicy.Session.SelectedIndices = Array.Empty<int>();
        int? pick;
        try { pick = TeammatePolicy.Pick(mate, d, _ => true, "smith"); }
        finally { TeammatePolicy.Session.Selecting = null; }
        return Task.FromResult<IEnumerable<CardModel>>(pick == null ? Array.Empty<CardModel>() : new[] { list[pick.Value] });
    }

    public CardRewardSelection GetSelectedCardReward(IReadOnlyList<CardCreationResult> options, IReadOnlyList<CardRewardAlternative> alternatives) => default;
}

/// <summary>Treasure: the game's dummy votes (random, before 老大) are off; teammates vote after 老大 (<see cref="TeammateRelicVotes"/>).</summary>
[HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), "VoteForDummyPlayers")]
internal static class NoDummyRelicVotes
{
    private static bool Prefix() => !Team.Active;
}

/// <summary>
/// Treasure: once 老大's vote is in, each teammate votes with the network over the relics and "skip". 老大's relic stays
/// in the teammate's frame but is not available to it (no contest with 老大 for now; the "手滑" rule is not done).
/// Every teammate always casts a vote (on a failure: the first relic that is not 老大's), otherwise the vote would never complete.
/// </summary>
[HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.OnPicked))]
internal static class TeammateRelicVotes
{
    private static bool _inside;

    private static void Postfix(TreasureRoomRelicSynchronizer __instance, Player player, int? index, int roundIndex)
    {
        if (_inside || !Team.Active || !LocalContext.IsMe(player))
            return;
        _inside = true;
        try
        {
            foreach (Player mate in Team.Teammates().ToList())
            {
                int? vote = null;
                try { vote = Decide(mate, __instance.CurrentRelics, index); }
                catch (Exception e) { vote = Fallback(__instance.CurrentRelics, index); StretcherSpireMod.Note($"#{mate.NetId} treasure decision failed, first relic not 老大's: " + e); }
                try
                {
                    __instance.OnPicked(mate, vote, roundIndex);
                    StretcherSpireMod.Note($"#{mate.NetId} treasure: votes {(vote == null ? "skip" : __instance.CurrentRelics?[vote.Value].Id.Entry)} (老大: {(index == null ? "skip" : __instance.CurrentRelics?[index.Value].Id.Entry)})");
                }
                catch (Exception e) { StretcherSpireMod.Note($"#{mate.NetId} treasure vote failed: " + e); }
            }
        }
        finally { _inside = false; }
    }

    private static int? Decide(Player mate, IReadOnlyList<RelicModel>? relics, int? bossPick)
    {
        if (relics == null || relics.Count == 0) return null;
        var d = new Decision(DecisionKind.Treasure);
        for (int i = 0; i < relics.Count; i++)
            d.Add(ActionKind.PickRelic, "拿 " + relics[i].Id.Entry, () => { }, a: relics[i]);   // choice i is relic i
        d.Add(ActionKind.SkipRelic, "跳过", () => { });
        OocChoices.AddPotions(d, mate, _ => () => { });
        int? pick = TeammatePolicy.Pick(mate, d, ch => ch.Kind == ActionKind.SkipRelic || (ch.Kind == ActionKind.PickRelic && !ReferenceEquals(ch.A, bossPick is { } b ? relics[b] : null)), "treasure");
        // no network answer: a skipper gets no consolation relic, so vote like the game's dummies did (but not 老大's relic)
        if (pick == null) return Fallback(relics, bossPick);
        return d.Choices[pick.Value].Kind == ActionKind.PickRelic ? pick : null;
    }

    private static int? Fallback(IReadOnlyList<RelicModel>? relics, int? bossPick)
    {
        if (relics == null) return null;
        for (int i = 0; i < relics.Count; i++) if (i != bossPick) return i;
        return null;
    }
}
