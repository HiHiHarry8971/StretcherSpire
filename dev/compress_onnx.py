"""Store the network's weights as fp16 to halve the model file; all compute stays fp32 (docs/model-size.md).

    .venv\\Scripts\\python.exe -I dev\\compress_onnx.py                     # out/onnx/ironclad.onnx -> out/onnx/ironclad.fp16w.onnx

Every float32 initializer with at least 1024 elements becomes an fp16 initializer followed by a Cast back to float32,
so the graph computes exactly as before on weights rounded to fp16. ONNX Runtime folds the casts when it loads the
session. Unlike a full fp16 conversion this needs no fp16 kernels (ScatterElements with add has none on CPU), and unlike
dynamic int8 quantization it keeps the agreement with the fp32 model (checked with dev/PolicyCheck).
"""
from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
import onnx
from onnx import TensorProto, helper, numpy_helper

ROOT = Path(__file__).resolve().parent.parent


def main() -> None:
    src = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "out" / "onnx" / "ironclad.onnx"
    dst = Path(sys.argv[2]) if len(sys.argv) > 2 else src.with_name(src.stem + ".fp16w.onnx")
    model = onnx.load(str(src))
    g = model.graph
    inits, casts = [], []
    for t in g.initializer:
        a = numpy_helper.to_array(t)
        if a.dtype != np.float32 or a.size < 1024:
            inits.append(t)
            continue
        inits.append(numpy_helper.from_array(a.astype(np.float16), t.name + "_f16"))
        casts.append(helper.make_node("Cast", [t.name + "_f16"], [t.name], to=TensorProto.FLOAT, name=t.name + "_cast"))
    del g.initializer[:]
    g.initializer.extend(inits)
    nodes = casts + list(g.node)
    del g.node[:]
    g.node.extend(nodes)
    onnx.checker.check_model(model)
    onnx.save(model, str(dst))
    print(f"{len(casts)} weights to fp16: {src.stat().st_size / 1e6:.1f} MB -> {dst.stat().st_size / 1e6:.1f} MB ({dst})")


if __name__ == "__main__":
    main()
