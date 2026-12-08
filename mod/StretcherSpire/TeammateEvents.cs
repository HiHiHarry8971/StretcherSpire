using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using StretcherSpire.Ai;
using Sts2Headless;

namespace StretcherSpire;

/// <summary>
/// What the next card selection is for (prompt, CardSelectCmd method, enchantment, source), taken from the command's
/// arguments like AlphaDefect's headless engine does (HeadlessFixes.SetCancelable): the selector interface itself only
/// gets min/max. Set by a prefix, cleared by a finalizer; the selector is called before the command's first await.
/// </summary>
[HarmonyPatch]
internal static class TeammateSelectInfo
{
    internal static bool NextCancelable;
    internal static SelectInfo? NextInfo;

    private static IEnumerable<MethodBase> TargetMethods() => typeof(CardSelectCmd).GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Where(m => !m.ContainsGenericParameters && m.GetParameters().Any(p => p.ParameterType == typeof(CardSelectorPrefs)));

    private static void Prefix(object[] __args, MethodBase __originalMethod)
    {
        try
        {
            var p = __args.FirstOrDefault(a => a is CardSelectorPrefs) is CardSelectorPrefs pr ? pr : default;
            NextCancelable = p.Cancelable;
            var ps = __originalMethod.GetParameters();
            int si = Array.FindIndex(ps, q => q.Name == "source");
            NextInfo = new SelectInfo(p.Prompt?.LocTable, p.Prompt?.LocEntryKey, __originalMethod.Name,
                __args.OfType<EnchantmentModel>().FirstOrDefault(), si >= 0 && si < __args.Length ? __args[si] as AbstractModel : null);
        }
        catch { NextInfo = null; }
    }

    private static Exception? Finalizer(Exception? __exception) { NextCancelable = false; NextInfo = null; return __exception; }
}

/// <summary>
/// A teammate's card selection by the network, as AlphaDefect's headless engine asks it (RunSession.CardSelectDecision:
/// one card at a time, "确认" once enough, "取消" when the screen can be closed; an upgrade selection takes at least one
/// card and cannot be cancelled; nothing to choose: taken without asking). No network answer: what was selected so far
/// (often nothing, the old "skip"). Pushed on the teammate's own selector stack only (CardSelectorStack is per player).
/// </summary>
internal sealed class TeammateCardSelector(Player mate, string what) : ICardSelector
{
    public Task<IEnumerable<CardModel>> GetSelectedCards(IEnumerable<CardModel> options, int minSelect, int maxSelect)
    {
        var info = TeammateSelectInfo.NextInfo;
        bool cancelable = TeammateSelectInfo.NextCancelable;
        TeammateSelectInfo.NextInfo = null; TeammateSelectInfo.NextCancelable = false;
        var list = options.ToList();
        int max = Math.Min(maxSelect, list.Count);
        int min = Math.Min(minSelect, max);
        bool upgrade = info?.Method == "FromDeckForUpgrade" && max > 0;
        if (upgrade) min = Math.Max(min, 1);
        var selected = new List<int>();
        if (max == 0 || (min == max && max == list.Count && !(cancelable && !upgrade)))
            return Done(list.Take(max), "all, nothing to choose");
        var pc = new PendingCardChoice(list, minSelect, maxSelect, cancelable, info);
        for (int step = 0; step <= max; step++)
        {
            bool confirm = false, cancel = false;
            var d = OocChoices.CardSelect(pc, min, max, selected, cancelable && !upgrade && selected.Count == 0,
                k => () => selected.Add(k), () => confirm = true, () => cancel = true);
            TeammatePolicy.Session.Selecting = pc;
            TeammatePolicy.Session.SelectedIndices = selected.ToList();
            int? pick;
            try { pick = TeammatePolicy.Pick(mate, d, _ => true, $"{what} ({info?.Method ?? "card select"})"); }
            finally { TeammatePolicy.Session.Selecting = null; TeammatePolicy.Session.SelectedIndices = Array.Empty<int>(); }
            if (pick == null) break;
            _ = d.Choices[pick.Value].Run();
            if (cancel) { selected.Clear(); break; }
            if (confirm || selected.Count >= max) break;
        }
        return Done(selected.Select(i => list[i]), "");
    }

    private Task<IEnumerable<CardModel>> Done(IEnumerable<CardModel> cards, string note)
    {
        var res = cards.ToList();
        StretcherSpireMod.Note($"#{mate.NetId} {what}: selected {(res.Count == 0 ? "nothing" : string.Join(", ", res.Select(c => c.Id.Entry)))}{(note == "" ? "" : " (" + note + ")")}");
        return Task.FromResult<IEnumerable<CardModel>>(res);
    }

    public CardRewardSelection GetSelectedCardReward(IReadOnlyList<CardCreationResult> options, IReadOnlyList<CardRewardAlternative> alternatives) => default;
}

/// <summary>
/// Events. Shared events: teammates already vote with 老大 (<see cref="FollowSharedEventVote"/>). Here, while an event
/// room is open, each teammate has a <see cref="TeammateCardSelector"/> on its selector stack, so card selections the
/// event asks of it (remove, upgrade, transform...) are chosen by the network instead of skipped; the selectors are
/// popped when the next room or combat begins. Non-shared events: a moment after the event begins, each teammate goes
/// through its own copy of the event with the network (one option at a time, at most 8, each awaited at most 15 s),
/// the way a remote player's choice arrives (EventSynchronizer.ChooseOptionForEvent); it stops at a "proceed" option
/// (that would move the room) or when its event is finished. Switch events=off: none of this (0.0.8 behaviour).
/// </summary>
[HarmonyPatch(typeof(EventSynchronizer), nameof(EventSynchronizer.BeginEvent))]
internal static class TeammateEvents
{
    private static readonly MethodInfo ChooseFor = AccessTools.Method(typeof(EventSynchronizer), "ChooseOptionForEvent", new[] { typeof(Player), typeof(int) });
    private static readonly FieldInfo PendingField = AccessTools.Field(typeof(EventSynchronizer), "_pendingOptionTasks");
    private static readonly List<IDisposable> Selectors = new();
    /// <summary>The room the selectors were pushed in (RoomEntered fires after the room's Enter, which begins the event).</summary>
    private static object? _room;
    private const int MaxSteps = 8;
    private const double OptionTimeout = 15;

    private static void Postfix(EventSynchronizer __instance)
    {
        try
        {
            PopSelectors();
            if (!Switches.Events || !Team.Active)
                return;
            _room = RunManager.Instance.DebugOnlyGetState()?.CurrentRoom;
            foreach (Player mate in Team.Teammates().ToList())
                Selectors.Add(RunManager.Instance.CardSelectorStack.PushSelector(mate, new TeammateCardSelector(mate, "event card select")));
            if (!__instance.IsShared)
                Callable.From(() => TaskHelper.RunSafely(Run(__instance))).CallDeferred();
        }
        catch (Exception e) { StretcherSpireMod.Note("teammate events failed: " + e); }
    }

    /// <summary>On entering a room: pops the event selectors unless this is still the event's room.</summary>
    internal static void OnRoomEntered()
    {
        if (Selectors.Count > 0 && !ReferenceEquals(RunManager.Instance.DebugOnlyGetState()?.CurrentRoom, _room))
            PopSelectors();
    }

    /// <summary>Pops the event selectors (Dispose pops only if still on top; nothing else is pushed in an event room).</summary>
    internal static void PopSelectors()
    {
        foreach (var s in Selectors)
            try { s.Dispose(); } catch { }
        Selectors.Clear();
    }

    private static async Task Run(EventSynchronizer sync)
    {
        try
        {
            await Team.Delay(1.0);
            foreach (Player mate in Team.Teammates().ToList())
                await One(sync, mate);
        }
        catch (Exception e) { StretcherSpireMod.Note("teammate event choices failed: " + e); }
    }

    private static async Task One(EventSynchronizer sync, Player mate)
    {
        EventModel ev = sync.GetEventForPlayer(mate);
        bool rolled = false;   // mate_event: one roll per event per teammate
        for (int step = 0; step < MaxSteps; step++)
        {
            if (ev.IsFinished || mate.Creature.IsDead || !ReferenceEquals(sync.GetEventForPlayer(mate), ev)) return;
            int chosen = -1;
            bool proceed = false;
            var d = OocChoices.Event(ev, (k, opt) => () => { chosen = k; proceed = opt.IsProceed; return Task.CompletedTask; });
            if (d.Choices.Count == 0) { StretcherSpireMod.Note($"#{mate.NetId} event {ev.Id.Entry}: no option"); return; }
            OocChoices.AddPotions(d, mate, _ => () => { });
            int? pick = TeammatePolicy.Pick(mate, d, ch => ch.Kind == ActionKind.EventOption, "event " + ev.Id.Entry);
            if (pick == null) return;
            _ = d.Choices[pick.Value].Run();
            if (proceed) { StretcherSpireMod.Note($"#{mate.NetId} event {ev.Id.Entry}: proceeds, done"); return; }
            var pending = (IList)PendingField.GetValue(sync)!;
            int before = pending.Count;
            ChooseFor.Invoke(sync, new object[] { mate, chosen });
            if (pending.Count > before && pending[pending.Count - 1] is Task t)
            {
                if (!await Team.Within(t, OptionTimeout)) { StretcherSpireMod.Note($"#{mate.NetId} event {ev.Id.Entry}: option still running after {OptionTimeout} s, teammate stops"); return; }
                if (t.IsFaulted) { StretcherSpireMod.Note($"#{mate.NetId} event {ev.Id.Entry}: option failed: " + t.Exception?.GetBaseException().Message); return; }
            }
            StretcherSpireMod.Note($"#{mate.NetId} event {ev.Id.Entry}: option done{(ev.IsFinished ? ", event finished" : "")}");
            if (!rolled) { rolled = true; Banter.Say("mate_event", actor: mate); }
        }
        StretcherSpireMod.Note($"#{mate.NetId} event {ev.Id.Entry}: {MaxSteps} options, teammate stops");
    }
}

/// <summary>
/// Leaving an event room awaits every option task that was started, teammates' included. One that never ends would keep
/// 老大 in the room forever: wait at most 20 s, then leave anyway (logged).
/// </summary>
[HarmonyPatch(typeof(EventSynchronizer), nameof(EventSynchronizer.AwaitPendingOptionTasks))]
internal static class EventExitTimeout
{
    private static readonly FieldInfo PendingField = AccessTools.Field(typeof(EventSynchronizer), "_pendingOptionTasks");

    private static bool Prefix(EventSynchronizer __instance, ref Task __result)
    {
        if (!Team.Active) return true;
        __result = Await(__instance);
        return false;
    }

    private static async Task Await(EventSynchronizer sync)
    {
        var list = (List<Task>)PendingField.GetValue(sync)!;
        var all = Task.WhenAll(list.ToList());
        if (!await Team.Within(all, 20))
            StretcherSpireMod.Note($"event exit: {list.Count(t => !t.IsCompleted)} option task(s) still running after 20 s, leaving anyway");
        list.Clear();
    }
}
