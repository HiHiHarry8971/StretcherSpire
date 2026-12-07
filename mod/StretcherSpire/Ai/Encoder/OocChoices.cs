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

    /// <summary>
    /// The rewards screen (upstream RunSession.RewardsDecision): "领 X" per available reward, their card rewards' cards
    /// shown, "离开" unless the set forbids skipping, potions, and potion discards when the belt is full and a potion is on offer.
    /// </summary>
    public static Decision Rewards(Player me, RewardsSet set, IReadOnlyList<Reward> available, bool terminal, Func<Reward, Action> take,
        Action leave, Func<PotionModel, Action> use, Func<uint, PotionModel, Action> discard)
    {
        var d = new Decision(DecisionKind.Rewards) { Context = terminal ? "战斗奖励" : "额外奖励" };
        foreach (var r in available) d.Add(ActionKind.TakeReward, "领 " + RewardLabel(r), take(r), a: r);
        foreach (var r in available) if (r is MegaCrit.Sts2.Core.Rewards.CardReward cr) ShowRewardCards(d, set, cr);
        if (!set.DisallowSkipping || available.Count == 0) d.Add(ActionKind.Leave, "离开", leave);
        AddPotions(d, me, use);
        if (!me.HasOpenPotionSlots && set.Rewards.Any(r => r is PotionReward && !r.SuccessfullySelected))
        {
            if (me.CanUseOrRemovePotions)
            {
                var slots = me.PotionSlots;
                for (int i = 0; i < slots.Count; i++)
                    if (slots[i] is { IsQueued: false } p)
                        d.Add(ActionKind.DiscardPotion, "丢弃 " + p.Id.Entry, discard((uint)i, p), a: p);
            }
            foreach (var r in set.Rewards) if (r is PotionReward { Potion: not null } p && !p.SuccessfullySelected) d.Shown.Add((p, Zone.Offer, 0));
        }
        return d;
    }

    public static string RewardLabel(Reward r) => r switch
    {
        GoldReward => "金币",
        PotionReward p => "药水 " + p.Potion?.Id.Entry,
        RelicReward rr => "遗物 " + rr.Relic?.Id.Entry,
        MegaCrit.Sts2.Core.Rewards.CardReward => "卡牌奖励",
        _ => r.GetType().Name,
    };

    /// <summary>Potions usable outside combat, as candidates "用 X" (upstream AddPotionActions).</summary>
    public static void AddPotions(Decision d, Player me, Func<PotionModel, Action> use)
    {
        if (!me.CanUseOrRemovePotions || me.Creature.IsDead) return;
        foreach (var p in me.Potions.Where(p => !p.IsQueued && p.PassesCustomUsabilityCheck && p.Usage == PotionUsage.AnyTime))
            if (p.IsValidTarget(me.Creature) || p.IsValidTarget(null))
                d.Add(ActionKind.UsePotion, "用 " + p.Id.Entry, use(p), a: p);
    }
}
