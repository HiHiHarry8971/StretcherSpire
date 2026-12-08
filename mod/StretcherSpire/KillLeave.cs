using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace StretcherSpire;

/// <summary>
/// 小弟开路，老大补刀: a rough "leave the kill to 老大" check, deliberately simple. Damage of a card on a target is the
/// game's own card preview (CardModel.UpdateDynamicVarPreview, as the encoder reads it: Damage/CalculatedDamage times
/// HitCount/CalculatedHits). With a target, the game's preview (DamageVar.UpdateCardPreview, v0.114.0) is one hit's
/// TotalDamage + OverkillDamage after the HP-loss hooks, and TotalDamage counts blocked damage too; so a teammate's card
/// "would kill" an enemy when hit damage times hits reaches the enemy's HP plus block.
/// 老大 "could still kill" it when 老大 is alive and 老大's attack cards in hand, best damage per energy first, within
/// 老大's current energy, add up to that much. Ignores powers that change later, AoE riders, draw, potions and relics.
/// </summary>
internal static class KillLeave
{
    /// <summary>Set when a teammate held back a card this turn because it would take 老大's kill (reset at turn start, banter leave_lethal).</summary>
    internal static bool LeftKill;

    /// <summary>True when <paramref name="card"/> played by a teammate on <paramref name="target"/> would take a kill 老大 could make.</summary>
    internal static bool StealsKill(CombatState cs, CardModel card, Creature? target)
    {
        try
        {
            if (card.Type != CardType.Attack) return false;
            Player? boss = cs.Players.FirstOrDefault(LocalContext.IsMe);
            if (boss == null || boss.Creature.IsDead) return false;
            IEnumerable<Creature> hit = card.TargetType == TargetType.AnyEnemy ? (target == null ? Array.Empty<Creature>() : new[] { target })
                : card.TargetType == TargetType.AllEnemies ? cs.Enemies.Where(e => e.IsAlive) : Array.Empty<Creature>();
            foreach (Creature foe in hit.ToList())
            {
                float need = foe.CurrentHp + foe.Block;
                if (Damage(card, foe, reset: false) < need) continue;
                float bossCan = BossDamage(boss, foe);
                if (bossCan >= need)
                {
                    StretcherSpireMod.Note($"补刀: {card.Id.Entry} would kill {foe.Name} ({need} HP+block), 老大 can deal {bossCan}: leave it");
                    LeftKill = true;
                    return true;
                }
            }
        }
        catch (Exception e) { StretcherSpireMod.Note("补刀 check failed, card allowed: " + e.GetType().Name + ": " + e.Message); }
        return false;
    }

    /// <summary>Most damage 老大 can deal to <paramref name="foe"/> this turn with the attack cards in hand (greedy by damage per energy).</summary>
    internal static float BossDamage(Player boss, Creature foe)
    {
        var pcs = boss.PlayerCombatState;
        if (pcs == null) return 0;
        int energy = pcs.Energy;
        var options = new List<(float dmg, int cost)>();
        foreach (CardModel c in pcs.Hand.Cards.ToList())
        {
            if (c.Type != CardType.Attack || !c.CanPlay()) continue;
            if (c.TargetType != TargetType.AnyEnemy && c.TargetType != TargetType.AllEnemies) continue;
            int cost = c.EnergyCost.CostsX ? energy : Math.Max(0, c.EnergyCost.GetWithModifiers(CostModifiers.All));
            float dmg = Damage(c, foe, reset: true);
            if (dmg > 0) options.Add((dmg, cost));
        }
        float total = 0;
        foreach (var (dmg, cost) in options.OrderByDescending(o => o.dmg / Math.Max(1, o.cost)))
        {
            if (cost > energy) continue;
            energy -= cost;
            total += dmg;
        }
        return total;
    }

    /// <summary>The card's previewed total damage on <paramref name="target"/>; 0 when it shows none.</summary>
    private static float Damage(CardModel c, Creature target, bool reset)
    {
        float dmg = -1, hits = 1;
        try
        {
            c.UpdateDynamicVarPreview(CardPreviewMode.Normal, target, c.DynamicVars);
            foreach (var (name, v) in c.DynamicVars)
            {
                if (name is "Damage" or "CalculatedDamage") dmg = (float)v.PreviewValue;
                else if (name is "HitCount" or "CalculatedHits") hits = Math.Max(0, (float)v.PreviewValue);
            }
        }
        finally
        {
            // 老大's own cards: put the hand's preview back to "no target", as the hand shows it
            if (reset) try { c.UpdateDynamicVarPreview(CardPreviewMode.Normal, null, c.DynamicVars); } catch { }
        }
        return dmg <= 0 ? 0 : dmg * hits;
    }
}
