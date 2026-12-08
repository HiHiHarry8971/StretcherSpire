using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Entities.Players;
using Sts2Headless;

namespace StretcherSpire.Ai;

/// <summary>One combat decision of a teammate: a card or potion with its target, or end turn (Choice null).</summary>
internal sealed record TeammatePick(CombatChoice? Choice, string Label);

/// <summary>
/// Combat decisions of Ironclad teammates by AlphaDefect's Ironclad policy (out/onnx/ironclad.onnx, made by
/// dev/export_onnx.py): the same chain as the headless check dev/policy_run.ps1 — candidates from
/// <see cref="CombatChoices"/> plus end turn, AlphaDefect's encoder for the teammate (Observation.Actor), padding
/// (<see cref="EncodedObs"/>), network, argmax. Model and vocabulary load on first use from the mod folder; if any file
/// is missing or loading fails, that is logged once and every teammate keeps the simple rules.
/// Game thread only, between actions: the encoder uses static state.
/// </summary>
internal static class TeammatePolicy
{
    private const string Character = "IRONCLAD";
    private static PolicyNet? _net;
    private static bool _failed;
    private static int _failures;
    /// <summary>The encoder's run stand-in; out-of-combat callers set its Selecting while encoding a card choice.</summary>
    internal static readonly RunSession Session = new();

    internal static bool Handles(Player p) => p.Character.Id.Entry == Character && Ready();

    private static bool Ready()
    {
        if (_net != null) return true;
        if (_failed) return false;
        try
        {
            ModDependencies.Install();
            string dir = ModDependencies.ModDir;
            string model = Path.Combine(dir, "ironclad.onnx"), vocab = Path.Combine(dir, "vocab.txt"), aliases = Path.Combine(dir, "aliases.txt");
            foreach (string f in new[] { model, vocab, aliases })
                if (!File.Exists(f)) throw new FileNotFoundException("missing " + f);
            var sw = Stopwatch.StartNew();
            Vocab.Load(vocab);
            // Vocab.Load only warns when the file is missing (everything becomes <unk>): here that is fatal
            if (Vocab.Count <= 2) throw new InvalidOperationException("vocabulary did not load from " + vocab);
            _net = Create(model);
            StretcherSpireMod.Note($"policy: Ironclad network loaded in {sw.ElapsedMilliseconds} ms (vocabulary {Vocab.Count} keys, {Vocab.AliasIds.Count} aliases)");
            return true;
        }
        catch (Exception e)
        {
            _failed = true;
            StretcherSpireMod.Note("policy: loading FAILED, teammates use the simple rules: " + e.GetType().Name + ": " + e.Message
                + (e.InnerException == null ? "" : " / " + e.InnerException.Message));
            return false;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static PolicyNet Create(string path) => new(path, threads: 2);

    /// <summary>The network's choice for <paramref name="mate"/> now; null if encoding or the network failed (logged).</summary>
    /// <remarks><paramref name="avoid"/>: candidates to pass over (best effort: the best remaining one wins, end turn always stays).</remarks>
    internal static TeammatePick? Choose(Player mate, Func<CombatChoice, bool>? avoid = null)
    {
        // The network was trained solo: it has never seen another player as a target, and the encoder does not index the
        // other players' creatures. Leave those choices out (Ironclad cards and potions rarely target an ally anyway).
        var choices = CombatChoices.For(mate).Where(c => c.Target == null || !c.Target.IsPlayer || c.Target == mate.Creature)
            .Where(c => Switches.CombatPotions || c.Potion == null).ToList();
        if (choices.Count == 0)
            return new TeammatePick(null, "结束回合 (nothing playable)");
        var d = new Decision(DecisionKind.Combat) { Context = $"第 {mate.PlayerCombatState?.TurnNumber} 回合" };
        foreach (var ch in choices)
            d.Add(ch.Card != null ? ActionKind.PlayCard : ActionKind.UsePotion, ch.Label, () => { }, a: (object?)ch.Card ?? ch.Potion, b: ch.Target);
        d.Add(ActionKind.EndTurn, "结束回合", () => { });
        try
        {
            var sw = Stopwatch.StartNew();
            // the reset options the Ironclad network was trained and checked with (dev/golden_frames.py)
            Sts2Headless.Observation.FormatOverride = 28;
            Sts2Headless.Observation.RouteSummary = true;
            Sts2Headless.Observation.Privileged = false;
            Sts2Headless.Observation.Actor = mate;
            Sts2Headless.Observation obs;
            try { obs = Sts2Headless.Observation.Build(Session, d, false); }
            finally { Sts2Headless.Observation.Actor = null; }
            if (obs.NumCands != d.Choices.Count)
                throw new InvalidOperationException($"encoder wrote {obs.NumCands} candidates for {d.Choices.Count} choices");
            float[] lg = _net!.Logits(EncodedObs.From(obs));
            int best = 0;
            for (int i = 1; i < lg.Length; i++) if (lg[i] > lg[best]) best = i;
            if (avoid != null && best < choices.Count && avoid(choices[best]))
            {
                int first = best;
                foreach (int i in Enumerable.Range(0, lg.Length).OrderByDescending(i => lg[i]))
                    if (i >= choices.Count || !avoid(choices[i])) { best = i; break; }
                StretcherSpireMod.Note($"#{mate.NetId} net: passes over {d.Choices[first].Label} (avoided), next best {d.Choices[best].Label}");
            }
            string top = string.Join(", ", Enumerable.Range(0, lg.Length).OrderByDescending(i => lg[i]).Take(3).Select(i => $"{d.Choices[i].Label} {lg[i]:F2}"));
            StretcherSpireMod.Note($"#{mate.NetId} net → {d.Choices[best].Label} | top: {top} | {lg.Length} candidates, {sw.Elapsed.TotalMilliseconds:F1} ms");
            return new TeammatePick(best < choices.Count ? choices[best] : null, d.Choices[best].Label);
        }
        catch (Exception e)
        {
            StretcherSpireMod.Note($"#{mate.NetId} net decision FAILED, rules for the rest of this turn: "
                + (_failures++ < 3 ? e.ToString() : $"{e.GetType().Name}: {e.Message}"));
            return null;
        }
    }

    /// <summary>The logits of the last successful <see cref="Pick"/> (one per choice of its decision), null after a failure.</summary>
    internal static float[]? LastLogits;

    /// <summary>
    /// The network's pick for <paramref name="mate"/> in an out-of-combat decision. Every candidate goes into the frame,
    /// as in training, but only those <paramref name="executable"/> accepts can win (a masked top choice is logged).
    /// Null when the network is not available for this teammate, nothing is executable, or encoding failed (logged).
    /// The caller sets any screen state the encoder reads (RewardsFlow, Session.Selecting) and clears it afterwards.
    /// </summary>
    internal static int? Pick(Player mate, Decision d, Func<Choice, bool> executable, string what)
    {
        LastLogits = null;
        if (!Handles(mate)) { StretcherSpireMod.Note($"#{mate.NetId} {what}: no network for {mate.Character.Id.Entry}, skip"); return null; }
        try
        {
            var sw = Stopwatch.StartNew();
            Sts2Headless.Observation.FormatOverride = 28;
            Sts2Headless.Observation.RouteSummary = true;
            Sts2Headless.Observation.Privileged = false;
            Sts2Headless.Observation.Actor = mate;
            Sts2Headless.Observation obs;
            try { obs = Sts2Headless.Observation.Build(Session, d, false); }
            finally { Sts2Headless.Observation.Actor = null; }
            if (obs.NumCands != d.Choices.Count)
                throw new InvalidOperationException($"encoder wrote {obs.NumCands} candidates for {d.Choices.Count} choices");
            float[] lg = _net!.Logits(EncodedObs.From(obs));
            LastLogits = lg;
            int best = 0, bestExec = -1;
            for (int i = 0; i < lg.Length; i++)
            {
                if (lg[i] > lg[best]) best = i;
                if (executable(d.Choices[i]) && (bestExec < 0 || lg[i] > lg[bestExec])) bestExec = i;
            }
            string top = string.Join(", ", Enumerable.Range(0, lg.Length).OrderByDescending(i => lg[i]).Take(3).Select(i => $"{d.Choices[i].Label} {lg[i]:F2}"));
            string masked = best != bestExec ? $" (top choice {d.Choices[best].Label} not available to teammates)" : "";
            StretcherSpireMod.Note($"#{mate.NetId} {what}: net → {(bestExec < 0 ? "nothing executable" : d.Choices[bestExec].Label)}{masked} | top: {top} | {lg.Length} candidates, {sw.Elapsed.TotalMilliseconds:F1} ms");
            return bestExec < 0 ? null : bestExec;
        }
        catch (Exception e)
        {
            StretcherSpireMod.Note($"#{mate.NetId} {what}: net decision FAILED, skip: " + (_failures++ < 3 ? e.ToString() : $"{e.GetType().Name}: {e.Message}"));
            return null;
        }
    }
}
