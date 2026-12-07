using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Entities.Merchant;
using System.Threading.Tasks;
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
            AddPotionDiscards(d, me, discard);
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

    /// <summary>
    /// A card selection (upstream RunSession.CardSelectDecision after its min/max/cancel rules): "选 X" per card not yet
    /// selected (an upgrade selection shows each card upgraded), "确认" once enough are selected, "取消" when allowed.
    /// </summary>
    public static Decision CardSelect(PendingCardChoice pc, int min, int max, IReadOnlyCollection<int> selected, bool cancel,
        Func<int, Action> select, Action confirm, Action cancelAct)
    {
        var d = new Decision(DecisionKind.CardSelect) { Context = $"选 {min}..{max} 张，已选 {selected.Count}", Selected = selected.Count };
        bool upgradeAny = pc.Info?.Method is { } meth && meth.Contains("ForUpgrade");
        for (int i = 0; i < pc.Options.Count; i++)
        {
            if (selected.Contains(i)) continue;
            d.Add(ActionKind.SelectCard, "选 " + pc.Options[i].Id.Entry, select(i), a: pc.Options[i], b: upgradeAny ? Sts2Headless.Observation.UpgradedCopy(pc.Options[i]) : null);
        }
        if (selected.Count >= min) d.Add(ActionKind.ConfirmSelection, "确认", confirm);
        if (cancel) d.Add(ActionKind.Leave, "取消", cancelAct);
        return d;
    }

    /// <summary>Event options never offered (upstream RunSession.ExcludedEventOptions): TRIAL's DOUBLE_DOWN only abandons the run.</summary>
    public static readonly HashSet<string> ExcludedEventOptions = new() { "TRIAL.pages.REJECT.options.DOUBLE_DOWN" };

    /// <summary>An event page (upstream RunSession.EventDecision): one candidate per unlocked option, B = its hover-tip object.</summary>
    public static Decision Event(EventModel ev, Func<int, EventOption, Func<Task>> choose)
    {
        var d = new Decision(DecisionKind.Event) { Context = ev.Id.Entry };
        var opts = ev.CurrentOptions;
        for (int i = 0; i < opts.Count; i++)
        {
            if (opts[i].IsLocked || ExcludedEventOptions.Contains(opts[i].TextKey)) continue;
            d.Add(ActionKind.EventOption, opts[i].TextKey, choose(i, opts[i]), a: opts[i], b: HoverObject(opts[i]));
        }
        return d;
    }

    /// <summary>Upstream RunSession.HoverObject, unchanged: the first card, relic or potion in an option's hover tips (not its own relic).</summary>
    public static object? HoverObject(EventOption opt)
    {
        if (opt.HoverTips == null) return null;
        foreach (var t in opt.HoverTips)
        {
            object? m = t is MegaCrit.Sts2.Core.HoverTips.CardHoverTip ct ? ct.Card
                : t is MegaCrit.Sts2.Core.HoverTips.HoverTip ht ? ht.CanonicalModel : null;
            if (m is CardModel or PotionModel || (m is RelicModel r && r.Id != opt.Relic?.Id)) return m;
        }
        return null;
    }

    /// <summary>
    /// A shop (upstream RunSession.ShopDecision): the entries, "离开", potions, potion discards when the belt is full and an
    /// affordable potion is stocked, and stocked potions shown (with price) when the belt is full.
    /// </summary>
    public static Decision Shop(Player me, MerchantInventory inv, Func<MerchantEntry, bool> failed, Func<MerchantEntry, Func<Task>> buy,
        Action leave, Func<PotionModel, Action> use, Func<uint, PotionModel, Action> discard)
    {
        var d = new Decision(DecisionKind.Shop) { Context = $"金币 {me.Gold}" };
        ShopEntries(d, me, inv, failed, buy);
        d.Add(ActionKind.Leave, "离开", leave);
        AddPotions(d, me, use);
        if (!me.HasOpenPotionSlots && inv.AllEntries.Any(e => e is MerchantPotionEntry && e.IsStocked && e.EnoughGold && !failed(e)))
            AddPotionDiscards(d, me, discard);
        if (!me.HasOpenPotionSlots)
            foreach (var e in inv.AllEntries) if (e is MerchantPotionEntry { Model: { } p } && e.IsStocked) d.Shown.Add((p, Zone.Offer, e.Cost));
        return d;
    }

    /// <summary>Upstream RunSession.AddShopEntries: affordable stocked entries are "买 X (price)"; unaffordable ones are seen with their price.</summary>
    public static void ShopEntries(Decision d, Player me, MerchantInventory inv, Func<MerchantEntry, bool> failed, Func<MerchantEntry, Func<Task>> buy)
    {
        foreach (MerchantEntry e in inv.AllEntries)
        {
            if (e.IsStocked && !e.EnoughGold && !failed(e) && e is not MerchantCardRemovalEntry { Used: true }) d.Locked.Add((EntryObject(e), e.Cost));
            if (!e.IsStocked || !e.EnoughGold || failed(e)) continue;
            if (e is MerchantPotionEntry && !me.HasOpenPotionSlots) continue;
            if (e is MerchantCardRemovalEntry removal)
            {
                if (removal.Used) continue;
                d.Add(ActionKind.Buy, $"买 删牌 ({e.Cost})", buy(removal), a: removal, f0: e.Cost);
                continue;
            }
            d.Add(ActionKind.Buy, $"买 {EntryLabel(e)} ({e.Cost})", buy(e), a: EntryObject(e), f0: e.Cost);
        }
    }

    /// <summary>Upstream RunSession.EntryObject: the card, relic or potion of an entry; the entry itself for card removal.</summary>
    public static object EntryObject(MerchantEntry e) => e switch
    {
        MerchantCardEntry c => c.CreationResult.Card,
        MerchantRelicEntry { Model: { } r } => r,
        MerchantPotionEntry { Model: { } p } => p,
        _ => e,
    };

    public static string EntryLabel(MerchantEntry e) => e switch
    {
        MerchantCardEntry c => c.CreationResult.Card.Id.Entry,
        MerchantRelicEntry r => r.Model?.Id.Entry ?? "遗物",
        MerchantPotionEntry p => p.Model?.Id.Entry ?? "药水",
        MerchantCardRemovalEntry => "删牌",
        _ => e.GetType().Name,
    };

    /// <summary>Upstream RunSession.AddPotionDiscards: "丢弃 X" per potion slot.</summary>
    public static void AddPotionDiscards(Decision d, Player me, Func<uint, PotionModel, Action> discard)
    {
        if (!me.CanUseOrRemovePotions) return;
        var slots = me.PotionSlots;
        for (int i = 0; i < slots.Count; i++)
            if (slots[i] is { IsQueued: false } p)
                d.Add(ActionKind.DiscardPotion, "丢弃 " + p.Id.Entry, discard((uint)i, p), a: p);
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
