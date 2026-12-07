using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace StretcherSpire;

/// <summary>
/// The game loads a mod with <c>AssemblyLoadContext.LoadFromAssemblyPath</c>, which does not look in the mod's folder
/// for the mod's own dependencies. This resolves ONNX Runtime's managed assembly and its native library from there.
/// Call <see cref="Install"/> before any code that touches ONNX Runtime types is compiled.
/// </summary>
internal static class ModDependencies
{
    internal static readonly string ModDir = Path.GetDirectoryName(typeof(ModDependencies).Assembly.Location)!;
    private static bool _installed;

    internal static void Install()
    {
        if (_installed) return;
        _installed = true;
        AssemblyLoadContext alc = AssemblyLoadContext.GetLoadContext(typeof(ModDependencies).Assembly) ?? AssemblyLoadContext.Default;
        alc.Resolving += (ctx, name) =>
        {
            string path = Path.Combine(ModDir, name.Name + ".dll");
            return File.Exists(path) ? ctx.LoadFromAssemblyPath(path) : null;
        };
        alc.ResolvingUnmanagedDll += (asm, lib) =>
        {
            string file = lib.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? lib : lib + ".dll";
            string path = Path.Combine(ModDir, file);
            return File.Exists(path) && NativeLibrary.TryLoad(path, out IntPtr h) ? h : IntPtr.Zero;
        };
    }
}

/// <summary>Spike check: can ONNX Runtime run a model inside the game process? Runs a one-node model (y = x + x).</summary>
internal static class OnnxProbe
{
    internal static void Run()
    {
        try
        {
            ModDependencies.Install();
            StretcherSpireMod.Note("onnx probe: " + RunInner());
        }
        catch (Exception e)
        {
            StretcherSpireMod.Note("onnx probe FAILED: " + e.GetType().Name + ": " + e.Message + (e.InnerException == null ? "" : " / " + e.InnerException.Message));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string RunInner()
    {
        byte[] model;
        using (Stream s = typeof(OnnxProbe).Assembly.GetManifestResourceStream("StretcherSpire.probe.onnx")!)
        using (var ms = new MemoryStream())
        {
            s.CopyTo(ms);
            model = ms.ToArray();
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var session = new Microsoft.ML.OnnxRuntime.InferenceSession(model);
        var x = new Microsoft.ML.OnnxRuntime.Tensors.DenseTensor<float>(new float[] { 1, 2, 3 }, new[] { 3 });
        using var results = session.Run(new[] { Microsoft.ML.OnnxRuntime.NamedOnnxValue.CreateFromTensor("x", x) });
        float[] y = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.First(results).AsEnumerable<float>());
        return $"OK, [1,2,3] → [{string.Join(",", y)}] in {sw.ElapsedMilliseconds} ms (ONNX Runtime {typeof(Microsoft.ML.OnnxRuntime.InferenceSession).Assembly.GetName().Version})";
    }
}
