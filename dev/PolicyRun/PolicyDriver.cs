// Headless end-to-end check of the pure C# decision chain the mod uses: encoder (Observation.Build) → padding
// (StretcherSpire.Ai.EncodedObs) → network input (PolicyInput) → ONNX policy (PolicyNet) → argmax. No Python.
// Copied into a patched headless engine by scripts/link_encoder.ps1 -WholeEngine, which also adds the "policy" mode to
// Program.cs; run it with dev/policy_run.ps1.
//
//   Sts2Headless policy <model.onnx> <seeds.json> <first> <count> <out.jsonl> [--encode-all] [--character IRONCLAD] [--format 28]
//
// Plays A10 full runs of one character (default Ironclad) with the reset options of the golden frames (obs_format: the
// character's network format, default 28; loop_cut, stall_turns 20,
// route_summary, snapshots) and writes one JSON line per run: seed, win, floor, every action index, timings.
// Single-candidate decisions skip the encoder and the network (like the mod); --encode-all encodes them anyway (like the
// Python server, which encodes every frame).
using System.Diagnostics;
using System.Text.Json;
using Net = StretcherSpire.Ai;

namespace Sts2Headless;

public static class PolicyDriver
{
    public static void Run(List<string> pos, string[] args)
    {
        string model = pos[1], seedsFile = pos[2];
        int first = int.Parse(pos[3]), count = int.Parse(pos[4]);
        string outPath = pos[5];
        bool encodeAll = args.Contains("--encode-all");
        string character = Opt(args, "--character") ?? "IRONCLAD";
        int format = int.Parse(Opt(args, "--format") ?? "28");
        if (Vocab.Count <= 2) throw new InvalidOperationException($"vocabulary not loaded ({Vocab.DefaultPath})");
        var seeds = JsonDocument.Parse(File.ReadAllText(seedsFile)).RootElement.GetProperty("seeds")
            .EnumerateArray().Select(e => e.GetString()!).Skip(first).Take(count).ToList();

        // the reset options of the golden frames (dev/golden_frames.py), as Server.Run sets them
        Observation.FormatOverride = format;
        Observation.RouteSummary = true;
        Observation.Privileged = false;
        Observation.FutureContent = false;
        Observation.Oracle = false;
        RunSession.LoopCut = true;
        RunSession.StallTurns = 20;
        RewardsFlow.AutoGold = true;
        RewardsFlow.AutoRelics = true;
        ActStart.Export = true;
        ActStart.Pending = null;
        HeadlessRun.Mode = MegaCrit.Sts2.Core.Runs.GameMode.Standard;
        HeadlessRun.BonusHp = 0;

        using var net = new Net.PolicyNet(model);
        using var w = new StreamWriter(outPath) { AutoFlush = true };
        int wins = 0, done = 0;
        long netCalls = 0, decisions = 0;
        double netMs = 0, wallMs = 0;
        foreach (string seed in seeds)
        {
            var wall = Stopwatch.StartNew();
            var acts = new List<int>();
            double runNetMs = 0;
            int runNetCalls = 0;
            bool inCombat = false;
            string end;
            bool win = false;
            int floor = 0;
            using (var run = RunSession.Start(character, 10, seed))
            {
                var d = run.GetDecision();
                try
                {
                    while (d.Kind is not (DecisionKind.GameOver or DecisionKind.Stuck) && acts.Count < 20000)
                    {
                        int a = 0;
                        if (d.Choices.Count > 1 || encodeAll)
                        {
                            var t = Stopwatch.StartNew();
                            var obs = Observation.Build(run, d, false);
                            Snapshot.Extra(d, ref inCombat);    // the server runs it on every frame; keep its side effects identical
                            if (d.Choices.Count > 1)
                            {
                                a = net.Choose(Net.EncodedObs.From(obs));
                                runNetMs += t.Elapsed.TotalMilliseconds;
                                runNetCalls++;
                            }
                        }
                        acts.Add(a);
                        run.Choose(d, a);
                        d = run.GetDecision();
                    }
                    end = d.Kind == DecisionKind.GameOver ? (run.IsVictory ? "win" : "loss") : d.Kind == DecisionKind.Stuck ? "stuck: " + d.Context : "step cap";
                    win = d.Kind == DecisionKind.GameOver && run.IsVictory;
                }
                catch (Exception e) { end = "error: " + e.GetBaseException().Message; }
                floor = RunSession.State.TotalFloor;
            }
            wall.Stop();
            done++;
            if (win) wins++;
            netCalls += runNetCalls; decisions += acts.Count; netMs += runNetMs; wallMs += wall.Elapsed.TotalMilliseconds;
            w.WriteLine(JsonSerializer.Serialize(new
            {
                seed, win, end, floor, decisions = acts.Count, net_calls = runNetCalls,
                ms_per_net_decision = runNetCalls > 0 ? runNetMs / runNetCalls : 0, wall_s = wall.Elapsed.TotalSeconds, actions = acts,
            }));
            Console.WriteLine($"{seed}: {end}, floor {floor}, {acts.Count} decisions ({runNetCalls} by the network, {(runNetCalls > 0 ? runNetMs / runNetCalls : 0):F1} ms each), {wall.Elapsed.TotalSeconds:F0} s   [{wins}/{done}]");
        }
        Console.WriteLine($"{character} (format {format}) won {wins}/{done}; {decisions} decisions, {netCalls} by the network, encode+network {netMs / Math.Max(1, netCalls):F1} ms per network decision, wall {wallMs / Math.Max(1, decisions):F1} ms per decision");
    }

    static string? Opt(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
