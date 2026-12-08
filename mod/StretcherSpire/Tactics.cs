using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Runs;
using StretcherSpire.Ai;

namespace StretcherSpire;

/// <summary>担架玩法 (docs/danjia-voice.md, 战斗开始：问老大).</summary>
internal enum Tactic
{
    /// <summary>No answer (switch tactics=off, popup not shown or left): teammates act first, no kill rule (0.0.10).</summary>
    Plain,
    /// <summary>小弟开路，老大补刀: teammates act at turn start (0.0.10) and leave kills 老大 can make (<see cref="KillLeave"/>).</summary>
    Kill,
    /// <summary>老大先请: teammates wait; 老大's End Turn lets them play first, then ends the turn.</summary>
    First,
    /// <summary>本老大要流口水: teammates act, then the network plays 老大's turn too (only when 老大's character has a network, else <see cref="First"/>).</summary>
    Drool,
}

/// <summary>
/// Asks 老大 once per combat, before the teammates' first move, how to fight: the game's generic popup (NGenericPopup /
/// NVerticalPopup) with its two buttons relabelled, a third made by duplicating one, and a checkbox "以后都这么打" that
/// remembers the answer for the rest of this act of this run only (0.1.0: in memory, keyed by the RunState and act index,
/// so a new run, the run's end and each new act ask again; switch <c>tactic = ask</c> never remembers, <c>first|kill|drool</c>
/// force a tactic and never ask). If the popup cannot be
/// shown, is closed without an answer, or gets no answer in <see cref="AnswerSeconds"/>, the tactic is <see cref="Tactic.Plain"/>
/// (teammates first, as in 0.0.10) and nothing is remembered.
/// </summary>
internal static class Tactics
{
    private const double AnswerSeconds = 600;
    /// <summary>Before 0.1.0 the ticked answer was kept here for good; now only deleted when found.</summary>
    private static readonly string LegacyFilePath = Path.Combine(
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "SlayTheSpire2", "StretcherSpire", "tactic.txt");

    /// <summary>
    /// The question's title per act (index 0, 1, 2+). Proposed texts for acts 2 and 3, pending 老大's approval: change here.
    /// </summary>
    internal static readonly string[] Titles =
    {
        "老大，这仗怎么打？",
        "老大，第二幕了，这仗怎么打？",
        "老大，最后一幕，这仗怎么打？",
    };

    /// <summary>The "以后都这么打" answer: valid only in the run (RunState reference) and act it was given in.</summary>
    private static (Tactic Pick, object? Run, int Act)? _remembered;
    private static bool _legacyChecked;

    /// <summary>The answer for this combat (what 老大 picked); null until asked.</summary>
    private static Tactic? _picked;

    internal static void OnCombatSetUp() => _picked = null;

    /// <summary>This combat's tactic as played: 本老大要流口水 becomes 老大先请 when the network cannot play 老大's character.</summary>
    internal static Tactic Effective(CombatState cs)
    {
        if (!Switches.Tactics) return Tactic.Plain;
        Tactic t = _picked ?? Tactic.Plain;
        if (t == Tactic.Drool && !BossNetwork(cs)) return Tactic.First;
        return t;
    }

    internal static bool BossNetwork(CombatState cs) =>
        Switches.CombatNet && cs.Players.FirstOrDefault(LocalContext.IsMe) is { } me && TeammatePolicy.Handles(me);

    /// <summary>Makes sure this combat has a tactic: forced by the switch, remembered, or asked now. Never throws.</summary>
    internal static async Task Decide(CombatState cs)
    {
        if (_picked != null || !Switches.Tactics) return;
        try
        {
            Tactic? t = Forced() ?? Remembered();
            if (t != null)
            {
                _picked = t;
                StretcherSpireMod.Note($"tactic: {t} ({(Forced() != null ? "switch" : "remembered for this act")})");
            }
            else
            {
                (Tactic pick, bool remember)? a = await Ask(Title());
                _picked = a?.pick ?? Tactic.Plain;
                if (a == null) StretcherSpireMod.Note("tactic: no answer, 小弟开路 (as in 0.0.10)");
                else
                {
                    StretcherSpireMod.Note($"tactic: 老大 picks {a.Value.pick}" + (a.Value.remember ? ", remembered" : ""));
                    if (a.Value.remember) Remember(a.Value.pick);
                    Speak(cs, a.Value.pick);
                }
            }
            if (_picked == Tactic.Drool && !BossNetwork(cs))
                StretcherSpireMod.Note($"tactic: 流口水 needs a network for 老大's character ({cs.Players.FirstOrDefault(LocalContext.IsMe)?.Character.Id.Entry}): 老大先请 instead");
        }
        catch (Exception e)
        {
            _picked ??= Tactic.Plain;
            StretcherSpireMod.Note("tactic: deciding failed, " + _picked + ": " + e);
        }
    }

    private static void Speak(CombatState cs, Tactic picked)
    {
        Tactic t = picked == Tactic.Drool && !BossNetwork(cs) ? Tactic.First : picked;
        Banter.Say(t switch { Tactic.First => "tactic_first", Tactic.Drool => "tactic_drool", _ => "tactic_kill" });
    }

    private static Tactic? Forced() => Switches.Tactic switch
    {
        "first" => Tactic.First,
        "kill" => Tactic.Kill,
        "drool" => Tactic.Drool,
        _ => null,
    };

    private static (RunState? Run, int Act) Where()
    {
        RunState? rs = RunManager.Instance.DebugOnlyGetState();
        return (rs, rs?.CurrentActIndex ?? -1);
    }

    private static string Title()
    {
        try { int act = Where().Act; return Titles[Math.Clamp(act, 0, Titles.Length - 1)]; }
        catch (Exception e) { StretcherSpireMod.Note("tactic: title failed: " + e.Message); return Titles[0]; }
    }

    private static Tactic? Remembered()
    {
        try
        {
            if (!_legacyChecked)
            {
                _legacyChecked = true;
                if (File.Exists(LegacyFilePath)) { File.Delete(LegacyFilePath); StretcherSpireMod.Note("tactic: old tactic.txt deleted (the tick now lasts one act of one run)"); }
            }
            if (_remembered is not { } r) return null;
            var (run, act) = Where();
            if (Switches.Tactic == "ask" || run == null || !ReferenceEquals(r.Run, run) || r.Act != act)
            {
                _remembered = null;
                StretcherSpireMod.Note(Switches.Tactic == "ask" ? "tactic: remembered answer dropped (switch tactic=ask)" : "tactic: remembered answer dropped (new run or new act), asking");
                return null;
            }
            return r.Pick;
        }
        catch (Exception e) { StretcherSpireMod.Note("tactic: remembered answer not read: " + e.Message); _remembered = null; return null; }
    }

    private static void Remember(Tactic t)
    {
        if (Switches.Tactic == "ask") return;
        try
        {
            var (run, act) = Where();
            _remembered = run == null ? null : (t, run, act);
        }
        catch (Exception e) { StretcherSpireMod.Note("tactic: answer not remembered: " + e.Message); }
    }

    /// <summary>Shows the question; null when it cannot be shown or is closed or left without an answer.</summary>
    private static async Task<(Tactic, bool)?> Ask(string title)
    {
        NGenericPopup? popup = null;
        try
        {
            if (NModalContainer.Instance == null || NModalContainer.Instance.OpenModal != null)
            {
                StretcherSpireMod.Note("tactic: another screen is open, not asking");
                return null;
            }
            try { popup = NGenericPopup.Create(); }
            catch (Exception e) { StretcherSpireMod.Note("tactic: popup not in the preload cache, loading it: " + e.GetType().Name); }
            popup ??= GD.Load<PackedScene>("res://scenes/ui/generic_popup.tscn")?.Instantiate<NGenericPopup>();
            if (popup == null) { StretcherSpireMod.Note("tactic: popup scene not available, not asking"); return null; }
            NModalContainer.Instance.Add(popup);
            if (!ReferenceEquals(NModalContainer.Instance.OpenModal, popup)) { popup.QueueFree(); return null; }
            var vp = popup.GetNode<NVerticalPopup>("VerticalPopup");
            vp.SetText(title, "");
            var answer = new TaskCompletionSource<Tactic>();
            NPopupYesNoButton first = vp.YesButton, kill = vp.NoButton;
            var drool = (NPopupYesNoButton)kill.Duplicate();
            kill.GetParent().AddChild(drool);
            first.SetText("老大先请");
            kill.SetText("小弟开路，老大补刀");
            drool.SetText("本老大要流口水");
            // the scene has two buttons side by side: the third goes centred under them
            float x = (first.Position.X + kill.Position.X) / 2f, y = Math.Max(first.Position.Y, kill.Position.Y) + kill.Size.Y + 14f;
            drool.Position = new Vector2(x, y);
            // the checkbox takes the place of the (empty) body text
            Control body = vp.GetNode<Control>("Description");
            var box = new CheckBox { Name = "StretcherRemember", Text = "以后都这么打", FocusMode = Control.FocusModeEnum.None };
            body.GetParent().AddChild(box);
            box.Position = body.Position + new Vector2(Math.Max(0f, body.Size.X / 2f - 80f), Math.Max(0f, body.Size.Y / 2f - 16f));
            first.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => answer.TrySetResult(Tactic.First)));
            kill.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => answer.TrySetResult(Tactic.Kill)));
            drool.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => answer.TrySetResult(Tactic.Drool)));
            double waited = 0;
            while (!answer.Task.IsCompleted && waited < AnswerSeconds)
            {
                if (!GodotObject.IsInstanceValid(popup) || !popup.IsInsideTree() || !ReferenceEquals(NModalContainer.Instance.OpenModal, popup))
                {
                    StretcherSpireMod.Note("tactic: the question was closed without an answer");
                    return null;
                }
                await Team.Delay(0.2);
                waited += 0.2;
            }
            bool remember = box.ButtonPressed;
            if (!answer.Task.IsCompleted) StretcherSpireMod.Note($"tactic: no answer in {AnswerSeconds} s");
            return answer.Task.IsCompleted ? (answer.Task.Result, remember) : null;
        }
        catch (Exception e)
        {
            StretcherSpireMod.Note("tactic: question failed: " + e);
            return null;
        }
        finally
        {
            try { if (popup != null && GodotObject.IsInstanceValid(popup)) NModalContainer.Instance?.ClearIfOpen(popup); } catch { }
        }
    }
}

/// <summary>
/// 老大先请: 老大's End Turn (button, hotkey and long press all go through CallReleaseLogic) first lets the teammates play,
/// then <see cref="DeadBossTurnPass"/> ends the turn for real. Un-ending, and anything when the teammates already played
/// this turn, passes through. While they play, End Turn is held, at most <see cref="DeadBossTurnPass.HoldSeconds"/>.
/// </summary>
[HarmonyPatch(typeof(NEndTurnButton), nameof(NEndTurnButton.CallReleaseLogic))]
internal static class BossFirstEndTurn
{
    private static bool Prefix(NEndTurnButton __instance)
    {
        try
        {
            if (!Team.Active || !Switches.Combat || !CombatManager.Instance.IsInProgress) return true;
            if (!Traverse.Create(__instance).Property("CanTurnBeEnded").GetValue<bool>()) return true;
            return !DeadBossTurnPass.InterceptEndTurn();
        }
        catch (Exception e) { StretcherSpireMod.Note("老大先请: end turn check failed, turn ends: " + e.GetType().Name + ": " + e.Message); return true; }
    }
}
