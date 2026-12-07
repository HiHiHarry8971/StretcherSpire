using System;

namespace StretcherSpire.Ai;

/// <summary>
/// Turns one frame of AlphaDefect's encoder (Sts2Headless.Observation, linked by scripts/link_encoder.ps1) into the
/// network's input rows, padded like Python's sts2env.protocol.parse: record features to 30, candidate features to 20
/// (older formats write fewer: format 28 has 22 per record and 14 per candidate). Privileged features are dropped: the
/// policy never reads them. Used by the mod and by the headless policy check (dev/PolicyRun).
/// </summary>
public static class EncodedObs
{
    public static Observation From(Sts2Headless.Observation e)
    {
        int n = e.NumTokens, m = e.NumCands;
        int tw = Width(e.TF.Count, n, Observation.TokFeats, "record");
        int cw = Width(e.CF.Count, m, Observation.CandFeats, "candidate");
        return new Observation
        {
            Header = (int[])e.Header.Clone(),
            Tokens = e.TI.ToArray(),
            TokenFeats = Pad(e.TF.ToArray(), n, tw, Observation.TokFeats),
            Cands = e.CI.ToArray(),
            CandFeatsRaw = Pad(e.CF.ToArray(), m, cw, Observation.CandFeats),
            CandFeatWidth = Observation.CandFeats,
        };
    }

    static int Width(int count, int rows, int max, string what)
    {
        if (rows == 0) return max;
        if (count % rows != 0 || count / rows > max)
            throw new InvalidOperationException($"encoder wrote {count} {what} features for {rows} rows (at most {max} per row expected)");
        return count / rows;
    }

    static float[] Pad(float[] src, int rows, int from, int to)
    {
        if (from == to) return src;
        var dst = new float[rows * to];
        for (int r = 0; r < rows; r++) Array.Copy(src, r * from, dst, r * to, from);
        return dst;
    }
}
