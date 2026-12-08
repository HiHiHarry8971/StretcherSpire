using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using StretcherSpire.Ai;
using Sts2Headless;

namespace StretcherSpire;

/// <summary>
/// Shop: every player has an own inventory (MerchantSynchronizer.OnMerchantEntered). A moment after the shop opens,
/// each teammate shops with the network, as AlphaDefect's headless engine does (RunSession.ShopDecision): "买 X" for
/// what it can afford, or "离开"; at most 10 purchases, each awaited at most 10 s, and only while 老大 is still in the
/// shop. A purchase goes the way a remote player's arrives (MerchantSynchronizer.PurchaseEntry). Card removal picks
/// its card with <see cref="TeammateCardSelector"/> on the teammate's own selector stack. Potion use and discards are in
/// the frame but not executable. Nothing in the game waits for teammates in a shop. Switch shop=off: teammates buy nothing.
/// </summary>
[HarmonyPatch(typeof(MerchantSynchronizer), nameof(MerchantSynchronizer.OnMerchantEntered))]
internal static class TeammateShop
{
    private static readonly MethodInfo PurchaseFor = AccessTools.Method(typeof(MerchantSynchronizer), "PurchaseEntry", new[] { typeof(Player), typeof(uint) });
    private const int MaxSteps = 10;
    private const double BuyTimeout = 10;

    private static void Postfix(MerchantSynchronizer __instance, List<MerchantInventory>? inventories)
    {
        try
        {
            // FakeMerchant (a shared event) sets its inventories itself; only the real merchant room
            if (!Switches.Shop || !Team.Active || inventories != null || RunManager.Instance.DebugOnlyGetState()?.CurrentRoom is not MerchantRoom room)
                return;
            Callable.From(() => TaskHelper.RunSafely(Run(__instance, room))).CallDeferred();
        }
        catch (Exception e) { StretcherSpireMod.Note("teammate shop failed: " + e); }
    }

    /// <summary>mate_shop: one roll per shop visit, for both teammates together.</summary>
    private static bool _shopRolled;

    private static bool StillIn(MerchantRoom room) => ReferenceEquals(RunManager.Instance.DebugOnlyGetState()?.CurrentRoom, room);

    private static async Task Run(MerchantSynchronizer sync, MerchantRoom room)
    {
        try
        {
            _shopRolled = false;
            await Team.Delay(1.5);
            foreach (Player mate in Team.Teammates().ToList())
            {
                if (!StillIn(room)) { StretcherSpireMod.Note("shop: 老大 left, teammates stop shopping"); return; }
                await One(sync, room, mate);
            }
        }
        catch (Exception e) { StretcherSpireMod.Note("teammate shopping failed: " + e); }
    }

    private static async Task One(MerchantSynchronizer sync, MerchantRoom room, Player mate)
    {
        if (mate.Creature.IsDead) return;
        MerchantInventory inv = sync.GetInventoryFor(mate);
        // NMerchantCardRemoval: when a relic forbids shop card removal, the removal counts as used on entering
        if (inv.CardRemovalEntry is { } cre && !MegaCrit.Sts2.Core.Hooks.Hook.ShouldAllowMerchantCardRemoval(mate.RunState, mate)) cre.SetUsed();
        var failed = new HashSet<object>(ReferenceEqualityComparer.Instance);
        int bought = 0;
        using (RunManager.Instance.CardSelectorStack.PushSelector(mate, new TeammateCardSelector(mate, "shop card removal")))
        {
            for (int step = 0; step < MaxSteps; step++)
            {
                if (!StillIn(room) || !ReferenceEquals(sync.GetInventoryFor(mate), inv)) { StretcherSpireMod.Note($"#{mate.NetId} shop: 老大 left, stops"); break; }
                MerchantEntry? chosen = null;
                bool leave = false;
                var d = OocChoices.Shop(mate, inv, e => failed.Contains(e), e => () => { chosen = e; return Task.CompletedTask; }, () => leave = true,
                    _ => () => { }, (_, _) => () => { });
                int? pick = TeammatePolicy.Pick(mate, d, ch => ch.Kind is ActionKind.Buy or ActionKind.Leave, "shop");
                if (pick == null) break;
                _ = d.Choices[pick.Value].Run();
                if (leave || chosen?.Id is not { } id) break;
                string label = OocChoices.EntryLabel(chosen);
                int gold = mate.Gold;
                var t = (Task<bool>)PurchaseFor.Invoke(sync, new object[] { mate, id })!;
                if (!await Team.Within(t, BuyTimeout)) { StretcherSpireMod.Note($"#{mate.NetId} shop: {label} still pending after {BuyTimeout} s, stops"); break; }
                bool ok = !t.IsFaulted && t.Result;
                StretcherSpireMod.Note($"#{mate.NetId} shop: {label} → {(ok ? $"bought, gold {gold} → {mate.Gold}" : "failed" + (t.IsFaulted ? ": " + t.Exception?.GetBaseException().Message : ""))}");
                // as upstream: after a purchase the situation changed and failed entries may be tried again
                if (ok) { failed.Clear(); bought++; if (!_shopRolled) { _shopRolled = true; Banter.Say("mate_shop", actor: mate); } } else failed.Add(chosen);
            }
        }
        StretcherSpireMod.Note($"#{mate.NetId} shop done: {bought} bought, gold {mate.Gold}, deck {mate.Deck.Cards.Count} cards");
    }
}
