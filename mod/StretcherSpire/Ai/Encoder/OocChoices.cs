using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rewards;
using Sts2Headless;

namespace StretcherSpire.Ai;

/// <summary>
/// Out-of-combat candidates of one player, built exactly like AlphaDefect's headless engine builds them
/// (RunSession.CardRewardDecision, RestDecision, AddPotionActions). scripts/link_encoder.ps1 -WholeEngine rebuilds those
/// headless methods on this class, so dev/encoder_check.py proves on the golden runs that it reproduces upstream's frames.
/// </summary>
public static class OocChoices
{
    /// <summary>
    /// A card reward: the other unclaimed rewards of its set are shown (RewardsFlow.ActiveSet/ActiveChoice/ActiveAttempted),
    /// then one candidate per card, then one per alternative (skip, reroll...). <paramref name="resolve"/> gets the game's
    /// choice index: cards first, then alternatives.
    /// </summary>
    public static Decision CardReward(IReadOnlyList<CardModel> cards, IReadOnlyList<string> altIds, Func<int, Action> resolve)
    {
        var d = new Decision(DecisionKind.CardReward);
        if (RewardsFlow.ActiveSet is { } set)
            foreach (var r in RewardsFlow.Unclaimed(set, RewardsFlow.ActiveAttempted, RewardsFlow.ActiveChoice))
            {
                d.Shown.Add((r, Zone.Offer, 0));
                if (r is CardReward other) ShowRewardCards(d, set, other);
            }
        for (int i = 0; i < cards.Count; i++) d.Add(ActionKind.PickCardReward, "拿 " + cards[i].Id.Entry, resolve(i), a: cards[i]);
        for (int i = 0; i < altIds.Count; i++)
            d.Add(ActionKind.CardRewardAlt, altIds[i], resolve(cards.Count + i), key: Vocab.Alt(altIds[i]));
        return d;
    }

    /// <summary>The cards of a card reward, seen but not candidates, in the zone of that reward's group.</summary>
    public static void ShowRewardCards(Decision d, RewardsSet set, CardReward cr)
    {
        var z = Sts2Headless.Observation.RewardZone(set, cr);
        foreach (var c in cr.Cards) d.Shown.Add((c, z, 0));
    }

    /// <summary>
    /// Indices of the rest site options offered as candidates: enabled, not failed before, and no "heal" when healing
    /// would restore nothing, has no side effect and smithing is possible (strictly worse than smithing).
    /// </summary>
    public static List<int> RestOptions(Player me, IReadOnlyList<RestSiteOption> opts, Func<RestSiteOption, bool> failed)
    {
        var res = new List<int>();
        bool canSmith = opts.Any(o => o is SmithRestSiteOption && o.IsEnabled && !failed(o));
        for (int i = 0; i < opts.Count; i++)
        {
            if (!opts[i].IsEnabled || failed(opts[i])) continue;
            if (opts[i] is HealRestSiteOption && canSmith && RunSession.RestHealInfo(me) is { actual: 0, extra: 0 }) continue;
            res.Add(i);
        }
        return res;
    }

    /// <summary>Potions usable outside combat, as candidates "用 X" (upstream AddPotionActions).</summary>
    public static void AddPotions(Decision d, Player me, Func<PotionModel, Action> use)
    {
        if (!me.CanUseOrRemovePotions || me.Creature.IsDead) return;
        foreach (var p in me.Potions.Where(p => !p.IsQueued && p.PassesCustomUsabilityCheck && p.Usage == PotionUsage.AnyTime))
            if (p.IsValidTarget(me.Creature) || p.IsValidTarget(null))
                d.Add(ActionKind.UsePotion, "用 " + p.Id.Entry, use(p), a: p);
    }
}
