using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using StretcherSpire.Ai;

// Golden-frame check for the C# network input (see PolicyCheck.csproj): every collated input must equal what PyTorch
// saw, and the exported policy must pick the same action.
if (args.Length < 2)
{
    Console.WriteLine("usage: PolicyCheck <golden.bin> <model.onnx>");
    return 2;
}
var frames = Golden.Read(args[0]);
Console.WriteLine($"{frames.Count} frames");

int inputMismatch = 0, multi = 0, agree = 0;
double worstFeat = 0, worstLogit = 0;
var ms = new List<double>();
var firstBad = new List<string>();
using var net = new PolicyNet(args[1]);
for (int fi = 0; fi < frames.Count; fi++)
{
    var f = frames[fi];
    var o = new Observation
    {
        Header = (int[])f["obs.header"].Data,
        Tokens = (int[])f["obs.tok_ints"].Data,
        TokenFeats = (float[])f["obs.tok_feats"].Data,
        Cands = (int[])f["obs.cand_ints"].Data,
        CandFeatsRaw = (float[])f["obs.cand_feats"].Data,
        CandFeatWidth = f["obs.cand_feats"].Shape[1],
    };
    var inputs = PolicyInput.Build(o);
    bool bad = false;
    foreach (var x in inputs)
    {
        var e = f["exp." + x.Name];
        string? why = Compare(x, e, ref worstFeat);
        if (why != null)
        {
            bad = true;
            if (firstBad.Count < 10) firstBad.Add($"frame {fi}: {x.Name}: {why}");
        }
    }
    if (bad) inputMismatch++;

    if (o.NumCands < 2) continue;
    multi++;
    var sw = Stopwatch.StartNew();
    float[] lg = net.Run(inputs);
    ms.Add(sw.Elapsed.TotalMilliseconds);
    var gold = (float[])f["logits"].Data;
    for (int i = 0; i < lg.Length; i++) worstLogit = Math.Max(worstLogit, Math.Abs(lg[i] - gold[i]));
    int act = 0;
    for (int i = 1; i < lg.Length; i++) if (lg[i] > lg[act]) act = i;
    if (act == ((long[])f["action"].Data)[0]) agree++;
    else if (firstBad.Count < 10) firstBad.Add($"frame {fi}: action {act} vs golden {((long[])f["action"].Data)[0]}");
}
foreach (var s in firstBad) Console.WriteLine("  " + s);
ms.Sort();
Console.WriteLine($"inputs: {frames.Count - inputMismatch}/{frames.Count} frames identical (float inputs within 1e-6; worst |diff| {worstFeat:E2})");
Console.WriteLine($"policy: {agree}/{multi} multi-candidate decisions pick the golden action; worst logit |diff| {worstLogit:E2}");
if (ms.Count > 0)
    Console.WriteLine($"time: median {ms[ms.Count / 2]:F1} ms, p99 {ms[(int)(ms.Count * 0.99)]:F1} ms (first run {ms.Max():F0} ms max)");
return inputMismatch == 0 ? 0 : 1;

static string? Compare(NetInput x, Golden.Arr e, ref double worst)
{
    // the golden shape of a 1-row batch tensor may carry an explicit leading 1 that ours also has; compare element counts and dims
    if (!x.Shape.SequenceEqual(e.Shape))
        return $"shape [{string.Join(",", x.Shape)}] vs [{string.Join(",", e.Shape)}]";
    switch (x.Data)
    {
        case long[] a:
            var b = e.Data as long[] ?? throw new Exception($"{x.Name}: golden is {e.Data.GetType().Name}");
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return $"[{i}] {a[i]} vs {b[i]}";
            return null;
        case bool[] a:
            var bb = (bool[])e.Data;
            for (int i = 0; i < a.Length; i++) if (a[i] != bb[i]) return $"[{i}] {a[i]} vs {bb[i]}";
            return null;
        case float[] a:
            var bf = (float[])e.Data;
            for (int i = 0; i < a.Length; i++)
            {
                double d = Math.Abs(a[i] - bf[i]);
                worst = Math.Max(worst, d);
                if (d > 1e-6) return $"[{i}] {a[i]} vs {bf[i]}";
            }
            return null;
    }
    return "unknown type";
}

static class Golden
{
    public sealed record Arr(Array Data, int[] Shape);

    public static List<Dictionary<string, Arr>> Read(string path)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        if (Encoding.ASCII.GetString(r.ReadBytes(5)) != "GOLD1") throw new Exception("not a golden file");
        int n = r.ReadInt32();
        var frames = new List<Dictionary<string, Arr>>(n);
        for (int i = 0; i < n; i++)
        {
            int k = r.ReadInt32();
            var d = new Dictionary<string, Arr>();
            for (int j = 0; j < k; j++)
            {
                string name = Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
                int dt = r.ReadInt32(), nd = r.ReadInt32();
                var shape = new int[nd];
                for (int s = 0; s < nd; s++) shape[s] = r.ReadInt32();
                int count = shape.Aggregate(1, (a, b) => a * b);
                Array data = dt switch
                {
                    0 => Enumerable.Range(0, count).Select(_ => r.ReadInt64()).ToArray(),
                    1 => Enumerable.Range(0, count).Select(_ => r.ReadSingle()).ToArray(),
                    2 => Enumerable.Range(0, count).Select(_ => r.ReadByte() != 0).ToArray(),
                    3 => Enumerable.Range(0, count).Select(_ => r.ReadInt32()).ToArray(),
                    _ => throw new Exception("bad dtype"),
                };
                d[name] = new Arr(data, shape);
            }
            frames.Add(d);
        }
        return frames;
    }
}
