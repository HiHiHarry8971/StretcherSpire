"""Turn the golden-frame pickles (dev/golden_frames.py) into one flat binary file that the C# check (dev/PolicyCheck) can
read without Python: for every decision, the raw observation, the collated network inputs PyTorch saw, the policy
logits and the greedy action.

    .venv\\Scripts\\python.exe -I dev\\dump_golden.py out\\golden\\ironclad out\\golden\\ironclad.bin

Format (little-endian): magic "GOLD1", int32 frame count; per frame int32 array count, then per array: int32 name
length, UTF-8 name, int32 dtype (0 int64, 1 float32, 2 bool, 3 int32), int32 ndim, int32 dims, raw data.
Array names: "obs.<field>" (raw observation), "exp.<input>" (collated input), "logits", "action".
"""
from __future__ import annotations

import pickle
import struct
import sys
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "dev"))
from export_onnx import INPUTS  # noqa: E402

OBS = ["header", "tok_ints", "tok_feats", "tok_priv", "cand_ints", "cand_feats"]
DTYPES = {np.dtype(np.int64): 0, np.dtype(np.float32): 1, np.dtype(np.bool_): 2, np.dtype(np.int32): 3}


def put(f, name: str, a: np.ndarray) -> None:
    a = np.ascontiguousarray(a)
    nb = name.encode("utf-8")
    f.write(struct.pack("<i", len(nb)) + nb + struct.pack("<ii", DTYPES[a.dtype], a.ndim))
    f.write(struct.pack(f"<{a.ndim}i", *a.shape))
    f.write(a.astype(a.dtype.newbyteorder("<"), copy=False).tobytes())


def main() -> None:
    src, dst = Path(sys.argv[1]), Path(sys.argv[2])
    frames = [fr for p in sorted(src.glob("*.pkl")) for fr in pickle.load(open(p, "rb"))["frames"]]
    with open(dst, "wb") as f:
        f.write(b"GOLD1" + struct.pack("<i", len(frames)))
        for fr in frames:
            arrays = [(f"obs.{k}", fr["obs"][k]) for k in OBS] + [(f"exp.{k}", fr["batch"][k]) for k in INPUTS]
            arrays += [("logits", np.asarray(fr["logits"], np.float32)), ("action", np.array([fr["action"]], np.int64))]
            f.write(struct.pack("<i", len(arrays)))
            for name, a in arrays:
                put(f, name, np.asarray(a))
    print(f"{len(frames)} frames → {dst} ({dst.stat().st_size / 1e6:.1f} MB)")


if __name__ == "__main__":
    main()
