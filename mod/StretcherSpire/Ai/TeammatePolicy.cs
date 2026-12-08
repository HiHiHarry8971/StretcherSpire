using System;
using System.Collections.Generic;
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
/// Decisions of teammates by AlphaDefect's network for their character (out/onnx/&lt;character&gt;.onnx, made by
/// dev/export_onnx.py): the same chain as the headless check dev/policy_run.ps1 — candidates from
/// <see cref="CombatChoices"/> plus end turn, AlphaDefect's encoder for the teammate (Observation.Actor) in that network's
/// observation format, padding (<see cref="EncodedObs"/>), network, argmax. The shared vocabulary loads on first use, each
/// character's model on its first decision, from the mod folder; if a file is missing or loading fails, that is logged once
/// and teammates of that character keep the simple rules.
/// Game thread only, between actions: the encoder uses static state.
/// </summary>
internal static class TeammatePolicy
{
    /// <summary>One character's network: model file in the mod folder, the observation format it was trained and checked
    /// with (dev/golden_frames.py), and its headless solo A10 win rate on R1 seeds (docs/characters.md), which orders the
    /// teammates' characters.</summary>
    internal sealed record NetSpec(string Character, string File, int Format, int WinRate);

    /// <summary>Every character with a network, strongest first (docs/characters.md: R1 seeds 0–99, solo A10, pure C#,
    /// fp16 weights; ties broken by upstream's own win rate).</summary>
    internal static readonly NetSpec[] Nets =
    {
        new("REGENT", "regent.onnx", 20, 69),           // regent_student_e8
        new("SILENT", "silent.onnx", 23, 69),           // silent_ema_v26428
        new("DEFECT", "defect.onnx", 19, 66),           // student_e_v165018
        new("NECROBINDER", "necrobinder.onnx", 28, 66), // necrobinder_raw_v25875
        new("IRONCLAD", "ironclad.onnx", 28, 62),       // ironclad_ema_v24782
        new("FOOL", "fool.onnx", 27, 23),               // fool_ema_v24181: trained before v0.114.0 reworked the Fool
    };

    private static readonly Dictionary<string, PolicyNet> _nets = new();
    private static readonly HashSet<string> _failed = new();
    private static bool? _vocab;
    private static int _failures;
    /// <summary>The encoder's run stand-in; out-of-combat callers set its Selecting while encoding a card choice.</summary>
    internal static readonly RunSession Session = new();

    internal static NetSpec? Spec(string character) => Nets.FirstOrDefault(n => n.Character == character);

    /// <summary>Characters whose model file is installed, strongest first (no loading).</summary>
    internal static IEnumerable<NetSpec> Installed() => Nets.Where(n => File.Exists(Path.Combine(ModDependencies.ModDir, n.File)));

    internal static bool Handles(Player p) => Net(p) != null;

    private static (PolicyNet net, NetSpec spec)? Net(Player p)
    {
        NetSpec? spec = Spec(p.Character.Id.Entry);
        if (spec == null || _failed.Contains(spec.Character) || !VocabReady()) return null;
        if (_nets.TryGetValue(spec.Character, out var net)) return (net, spec);
        try
        {
            string model = Path.Combine(ModDependencies.ModDir, spec.File);
            if (!File.Exists(model)) throw new FileNotFoundException("missing " + model);
            var sw = Stopwatch.StartNew();
            net = Create(model);
            _nets[spec.Character] = net;
            StretcherSpireMod.Note($"policy: {spec.Character} network loaded in {sw.ElapsedMilliseconds} ms ({spec.File}, format {spec.Format})");
            return (net, spec);
        }
        catch (Exception e)
        {
            _failed.Add(spec.Character);
            StretcherSpireMod.Note($"policy: loading the {spec.Character} network FAILED, its teammates use the simple rules: " + e.GetType().Name + ": " + e.Message
                + (e.InnerException == null ? "" : " / " + e.InnerException.Message));
            return null;
        }
    }

    private static bool VocabReady()
    {
        if (_vocab is { } v) return v;
        try
        {
            ModDependencies.Install();
            string dir = ModDependencies.ModDir;
            string vocab = Path.Combine(dir, "vocab.txt"), aliases = Path.Combine(dir, "aliases.txt");
            foreach (string f in new[] { vocab, aliases })
                if (!File.Exists(f)) throw new FileNotFoundException("missing " + f);
            Vocab.Load(vocab);
            // Vocab.Load only warns when the file is missing (everything becomes <unk>): here that is fatal
            if (Vocab.Count <= 2) throw new InvalidOperationException("vocabulary did not load from " + vocab);
            StretcherSpireMod.Note($"policy: vocabulary {Vocab.Count} keys, {Vocab.AliasIds.Count} aliases; networks installed: "
                + string.Join(", ", Installed().Select(n => n.Character)));
            _vocab = true;
        }
        catch (Exception e)
        {
            _vocab = false;
            StretcherSpireMod.Note("policy: loading the vocabulary FAILED, teammates use the simple rules: " + e.GetType().Name + ": " + e.Message);
        }
        return _vocab.Value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static PolicyNet Create(string path) => new(path, threads: 2);

    /// <summary>The network's choice for <paramref name="mate"/> now; null if encoding or the network failed (logged).</summary>
    /// <remarks><paramref name="avoid"/>: candidates to pass over (best effort: the best remaining one wins, end turn always stays).</remarks>
    internal static TeammatePick? Choose(Player mate, Func<CombatChoice, bool>? avoid = null)
    {
        // The network was trained solo: it has never seen another player as a target, and the encoder does not index the
        // other players' creatures. Leave those choices out (few cards and potions target an ally).
        if (Net(mate) is not { } found) return null;
        var (net, spec) = found;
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
            // the reset options the network was trained and checked with (dev/golden_frames.py)
            Sts2Headless.Observation.FormatOverride = spec.Format;
            Sts2Headless.Observation.RouteSummary = true;
            Sts2Headless.Observation.Privileged = false;
            Sts2Headless.Observation.Actor = mate;
            Sts2Headless.Observation obs;
            try { obs = Sts2Headless.Observation.Build(Session, d, false); }
            finally { Sts2Headless.Observation.Actor = null; }
            if (obs.NumCands != d.Choices.Count)
                throw new InvalidOperationException($"encoder wrote {obs.NumCands} candidates for {d.Choices.Count} choices");
            float[] lg = net.Logits(EncodedObs.From(obs));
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
        if (Net(mate) is not { } found) { StretcherSpireMod.Note($"#{mate.NetId} {what}: no network for {mate.Character.Id.Entry}, skip"); return null; }
        var (net, spec) = found;
        try
        {
            var sw = Stopwatch.StartNew();
            Sts2Headless.Observation.FormatOverride = spec.Format;
            Sts2Headless.Observation.RouteSummary = true;
            Sts2Headless.Observation.Privileged = false;
            Sts2Headless.Observation.Actor = mate;
            Sts2Headless.Observation obs;
            try { obs = Sts2Headless.Observation.Build(Session, d, false); }
            finally { Sts2Headless.Observation.Actor = null; }
            if (obs.NumCands != d.Choices.Count)
                throw new InvalidOperationException($"encoder wrote {obs.NumCands} candidates for {d.Choices.Count} choices");
            float[] lg = net.Logits(EncodedObs.From(obs));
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
