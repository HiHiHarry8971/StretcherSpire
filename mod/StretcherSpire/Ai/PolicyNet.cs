using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace StretcherSpire.Ai;

/// <summary>An exported AlphaDefect policy (dev/export_onnx.py): one decision in, one logit per candidate out.</summary>
public sealed class PolicyNet : IDisposable
{
    private readonly InferenceSession _session;

    public PolicyNet(byte[] model, int threads = 2)
    {
        var so = new SessionOptions { IntraOpNumThreads = threads, InterOpNumThreads = 1 };
        _session = new InferenceSession(model, so);
    }

    public PolicyNet(string path, int threads = 2)
    {
        var so = new SessionOptions { IntraOpNumThreads = threads, InterOpNumThreads = 1 };
        _session = new InferenceSession(path, so);
    }

    /// <summary>Logits for every candidate. The graph is traced for two or more candidates; a single one is returned as [0].</summary>
    public float[] Logits(Observation o) => o.NumCands < 2 ? new float[o.NumCands] : Run(PolicyInput.Build(o));

    public float[] Run(List<NetInput> inputs)
    {
        // the exporter drops inputs a network never reads (older formats: no gains or enchantment edges); feed only the graph's own
        var feed = inputs.Where(x => _session.InputMetadata.ContainsKey(x.Name)).Select(ToValue).ToList();
        using var results = _session.Run(feed);
        return results.First().AsEnumerable<float>().ToArray();
    }

    /// <summary>Index of the best candidate (the first on ties, like numpy argmax).</summary>
    public int Choose(Observation o)
    {
        float[] lg = Logits(o);
        int best = 0;
        for (int i = 1; i < lg.Length; i++) if (lg[i] > lg[best]) best = i;
        return best;
    }

    private static NamedOnnxValue ToValue(NetInput x) => x.Data switch
    {
        long[] l => NamedOnnxValue.CreateFromTensor(x.Name, new DenseTensor<long>(l, x.Shape)),
        float[] f => NamedOnnxValue.CreateFromTensor(x.Name, new DenseTensor<float>(f, x.Shape)),
        bool[] b => NamedOnnxValue.CreateFromTensor(x.Name, new DenseTensor<bool>(b, x.Shape)),
        _ => throw new ArgumentException("unsupported input type for " + x.Name),
    };

    public void Dispose() => _session.Dispose();
}
