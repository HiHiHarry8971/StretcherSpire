using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Models;

namespace StretcherSpire.Ai;

/// <summary>One combat action a player can take now: play a card or use a potion, with its target (null for none).</summary>
public sealed record CombatChoice(string Label, CardModel? Card, PotionModel? Potion, Creature? Target);

/// <summary>
/// The combat candidates of one player, in the order AlphaDefect's headless engine lists them (RunSession.CombatDecision):
/// every playable hand card against every valid target (none first, then living creatures in combat order), then every
/// usable potion likewise. "End turn" is not included: the caller adds it last.
/// The headless engine's own CombatDecision is rebuilt on this method for the solo check (scripts/link_encoder.ps1).
/// </summary>
public static class CombatChoices
{
    public static List<CombatChoice> For(Player me)
    {
        var res = new List<CombatChoice>();
        var cs = me.Creature.CombatState;
        if (cs == null) return res;
        var targets = new List<Creature?> { null };
        targets.AddRange(cs.Creatures.Where(c => c.IsAlive));
        foreach (CardModel c in PileType.Hand.GetPile(me).Cards)
        {
            if (!c.CanPlay(out _, out _)) continue;
            foreach (var t in targets)
                if (c.CanPlayTargeting(t))
                    res.Add(new CombatChoice($"出 {c.Id.Entry}{TargetLabel(t)}", c, null, t));
        }
        foreach (var p in UsablePotions(me))
            foreach (var t in targets)
                if (p.IsValidTarget(t))
                    res.Add(new CombatChoice($"用 {p.Id.Entry}{TargetLabel(t)}", null, p, t));
        return res;
    }

    static string TargetLabel(Creature? t) => t == null ? "" : t.IsPlayer ? " → 自己" : $" → {t.Monster?.Id.Entry}";

    /// <summary>Same condition as the game's potion popup (upstream RunSession.UsablePotions, in combat).</summary>
    static IEnumerable<PotionModel> UsablePotions(Player me) =>
        me.CanUseOrRemovePotions && !me.Creature.IsDead
            ? me.Potions.Where(p => !p.IsQueued && p.PassesCustomUsabilityCheck && (p.Usage == PotionUsage.AnyTime || p.Usage == PotionUsage.CombatOnly))
            : Enumerable.Empty<PotionModel>();
}
