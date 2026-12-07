using System;
using System.Collections.Generic;

namespace StretcherSpire.Ai;

/// <summary>
/// One decision as the AlphaDefect encoder writes it: records (tokens) and candidates, flattened row by row.
/// Widths are fixed by the observation format: 5 ints and 30 features per record, 5 ints and up to 20 features per candidate.
/// </summary>
public sealed class Observation
{
    public const int TokInts = 5, TokFeats = 30, CandInts = 5, CandFeats = 20, HeaderInts = 34;

    public int[] Header = Array.Empty<int>();       // up to HeaderInts; shorter headers count as zero-padded
    public int[] Tokens = Array.Empty<int>();       // [n × TokInts]: kind, vocabulary id, zone, owner record, extra id
    public float[] TokenFeats = Array.Empty<float>();  // [n × TokFeats], raw (not squashed)
    public int[] Cands = Array.Empty<int>();        // [m × CandInts]: action kind, record A, record B, vocabulary id, reserved
    public float[] CandFeatsRaw = Array.Empty<float>();  // [m × candFeatWidth], raw
    public int CandFeatWidth = CandFeats;           // older formats wrote 8 or 12; padded with zeros

    public int NumTokens => Tokens.Length / TokInts;
    public int NumCands => Cands.Length / CandInts;
    public int H(int i) => i < Header.Length ? Header[i] : 0;
}

/// <summary>A named input array for the network: data is long[], float[] or bool[], row-major with the given shape.</summary>
public readonly record struct NetInput(string Name, Array Data, int[] Shape);

/// <summary>
/// Port of sts2rl.features.collate_ragged for a batch of one full-run decision (mode 1) without the extended attention
/// of macro_attend networks. Produces exactly the policy inputs of the exported ONNX graph (dev/export_onnx.py INPUTS), in order.
/// </summary>
public static class PolicyInput
{
    // TokenKind
    const int Global = 1, Power = 3, Card = 4, Relic = 5, Option = 9, Move = 10, CombatStat = 15, EncounterPool = 16, FutureContent = 17, Oracle = 20;
    // Zone
    const int Ally = 1, Draw = 4, Discard = 5, Exhaust = 6, Deck = 7, Hand = 3;
    // DecisionKind
    const int Stuck = 0, Combat = 1, GameOver = 12;
    public const int NPools = 5;
    const int ModeRun = 1;

    /// <summary>Record role: 0..4 pool slot, -1 core, -2 power or combat stat, -3 intent, -4 encounter pool, -5 future content, -6 oracle.</summary>
    static int Role(int kind, int zone)
    {
        switch (kind)
        {
            case Card:
                return zone switch { Draw => 0, Discard => 1, Exhaust => 2, Deck => 3, _ => -1 };
            case Relic: return zone == Ally ? 4 : -1;
            case Power: case CombatStat: return -2;
            case Move: return -3;
            case EncounterPool: return -4;
            case FutureContent: return -5;
            case Oracle: return -6;
            default: return -1;
        }
    }

    /// <summary>sign(x) · log1p(min(|x|, 1e4)), in single precision like numpy.</summary>
    public static float Squash(float x)
    {
        float a = MathF.Min(MathF.Abs(x), 1e4f);
        float l = (float)Math.Log(1.0 + a);    // log1p, rounded once to single
        return x > 0 ? l : x < 0 ? -l : 0f;
    }

    public static bool IsMacro(Observation o)
    {
        int d = o.H(1);
        return o.H(11) == 0 && d != Combat && d != GameOver && d != Stuck;
    }

    public static List<NetInput> Build(Observation o)
    {
        int S = o.NumTokens, C = o.NumCands;
        var role = new int[S];
        var isCore = new bool[S];
        int nCore = 0;
        for (int i = 0; i < S; i++)
        {
            role[i] = Role(o.Tokens[i * 5], o.Tokens[i * 5 + 2]);
            if (role[i] == -1) { isCore[i] = true; nCore++; }
        }

        // records: ints widened, features squashed
        var tokInts = new long[S * 5];
        for (int i = 0; i < tokInts.Length; i++) tokInts[i] = o.Tokens[i];
        var tokFeats = new float[S * Observation.TokFeats];
        for (int i = 0; i < tokFeats.Length; i++) tokFeats[i] = Squash(o.TokenFeats[i]);

        // core records (padded index 0 when there is none)
        int K = Math.Max(1, nCore);
        var coreIdx = new long[K];
        for (int i = 0, r = 0; i < S; i++) if (isCore[i]) coreIdx[r++] = i;

        // powers and combat stats → owning creature; intents → owning monster
        var pwSrc = new List<long>(); var pwDst = new List<long>();
        var mvSrc = new List<long>(); var mvDst = new List<long>();
        var poolTok = new List<long>(); var poolDst = new List<long>();
        var poolCnt = new float[NPools];
        var globTok = new List<long>();
        long globOf = -1;
        var enc = new List<long>();
        var gainTok = new List<long>(); var gainId = new List<long>();
        int nHand = 0;
        for (int i = 0; i < S; i++)
        {
            int kind = o.Tokens[i * 5], zone = o.Tokens[i * 5 + 2], owner = o.Tokens[i * 5 + 3];
            if (role[i] == -2 && owner >= 0 && owner < S) { pwSrc.Add(i); pwDst.Add(owner); }
            if (role[i] == -3 && owner >= 0 && owner < S) { mvSrc.Add(i); mvDst.Add(owner); }
            if (role[i] >= 0) { poolTok.Add(i); poolDst.Add(role[i]); poolCnt[role[i]] += 1f; }
            if (kind == Global) { globTok.Add(i); globOf = i; }
            if (role[i] == -4) enc.Add(i);
            if (kind == Option && o.TokenFeats[i * Observation.TokFeats + 15] > 0)
            {
                gainTok.Add(i);
                gainId.Add((long)Math.Round(o.TokenFeats[i * Observation.TokFeats + 15], MidpointRounding.ToEven));
            }
            if (kind == Card && zone == Hand) nHand++;
        }
        var encDst = new List<long>();
        if (globOf < 0) enc.Clear();
        else foreach (long _ in enc) encDst.Add(globOf);

        // candidates: a referenced core record points at its context row (index), any other record at its own embedding (S + index)
        var candInts = new long[C * 5];
        for (int i = 0; i < candInts.Length; i++) candInts[i] = o.Cands[i];
        var candFeats = new float[C * Observation.CandFeats];
        for (int c = 0; c < C; c++)
            for (int j = 0; j < Math.Min(o.CandFeatWidth, Observation.CandFeats); j++)
                candFeats[c * Observation.CandFeats + j] = Squash(o.CandFeatsRaw[c * o.CandFeatWidth + j]);
        var candA = new long[C]; var candB = new long[C];
        for (int c = 0; c < C; c++)
        {
            candA[c] = Ref(o.Cands[c * 5 + 1]);
            candB[c] = Ref(o.Cands[c * 5 + 2]);
        }
        long Ref(int a)
        {
            if (a < 0 || S == 0) return -1;
            int g = Math.Clamp(a, 0, S - 1);
            return isCore[g] ? g : S + g;
        }

        // per-global-record header features (one global record per decision in practice)
        int G = globTok.Count;
        var globBoss = new long[G * 2]; var globHist = new float[G * 3]; var globLast = new long[G * 2];
        var globStage = new float[G * 2]; var globDraw = new float[G * 2]; var globShop = new float[G * 2];
        var globV18 = new float[G * 2]; var globV19 = new float[G * 2];
        int ver = o.H(0);
        for (int g = 0; g < G; g++)
        {
            globBoss[g * 2] = o.H(16); globBoss[g * 2 + 1] = o.H(17);
            for (int j = 0; j < 3; j++) globHist[g * 3 + j] = Squash(o.H(18 + j));
            globLast[g * 2] = o.H(21); globLast[g * 2 + 1] = o.H(22);
            globStage[g * 2] = o.H(24); globStage[g * 2 + 1] = o.H(25);
            bool old = ver < 16;
            globDraw[g * 2] = old ? 1f : o.H(26);
            int space = (old ? Math.Max(0, 10 - nHand) : o.H(27)) * (o.H(11) > 0 ? 1 : 0);
            globDraw[g * 2 + 1] = space / 10f;
            if (ver >= 17) { globShop[g * 2] = o.H(28) / 5f; globShop[g * 2 + 1] = o.H(29) / 300f; }
            if (ver >= 18) { globV18[g * 2] = o.H(30) / 3f; globV18[g * 2 + 1] = o.H(31) / 10f; }
            if (ver >= 19) { globV19[g * 2] = o.H(32) / 10f; globV19[g * 2 + 1] = o.H(33) / 10f; }
        }

        return new List<NetInput>
        {
            new("tok_ints", tokInts, new[] { S, 5 }),
            new("tok_feats", tokFeats, new[] { S, Observation.TokFeats }),
            L("pw_src", pwSrc), L("pw_dst", pwDst), L("mv_src", mvSrc), L("mv_dst", mvDst),
            L("pool_tok", poolTok), L("pool_dst", poolDst),
            new("pool_cnt", poolCnt, new[] { 1, NPools }),
            new("core_idx", coreIdx, new[] { 1, K }),
            new("cand_ints", candInts, new[] { C, 5 }),
            new("cand_feats", candFeats, new[] { C, Observation.CandFeats }),
            new("cand_a", candA, new[] { C }), new("cand_b", candB, new[] { C }),
            new("decision", new long[] { o.H(1) }, new[] { 1 }),
            new("mode", new long[] { ModeRun }, new[] { 1 }),
            new("macro", new[] { IsMacro(o) }, new[] { 1 }),
            L("glob_tok", globTok),
            new("glob_boss", globBoss, new[] { G, 2 }),
            new("glob_hist", globHist, new[] { G, 3 }),
            new("glob_last", globLast, new[] { G, 2 }),
            new("glob_stage", globStage, new[] { G, 2 }),
            new("glob_draw", globDraw, new[] { G, 2 }),
            new("glob_shop", globShop, new[] { G, 2 }),
            new("glob_v18", globV18, new[] { G, 2 }),
            new("glob_v19", globV19, new[] { G, 2 }),
            L("gain_tok", gainTok), L("gain_id", gainId),
            L("enc_src", enc), L("enc_dst", encDst),
        };
    }

    static NetInput L(string name, List<long> v) => new(name, v.ToArray(), new[] { v.Count });
}
