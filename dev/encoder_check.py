"""Solo check for the per-player encoder: replay the golden runs (dev/golden_frames.py) on a headless engine and require
every decision's observation to equal the recorded one, array for array. No network: the recorded actions are replayed.

Run it first on the unmodified engine (to show the replay itself is deterministic), then on the engine patched by
scripts/link_encoder.ps1 -WholeEngine (actor = Players[0], combat candidates from the mod's CombatChoices):

    $env:STS2_DOTNET = ".tools\\dotnet\\dotnet.exe"
    .venv\\Scripts\\python.exe -I dev\\encoder_check.py --dll <engine>\\bin\\Release\\net9.0\\Sts2Headless.dll
"""
from __future__ import annotations

import argparse
import pickle
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
UP = ROOT / "upstream" / "AlphaDefect-Public" / "game-v0.114.0"
sys.path[:0] = [str(UP / "python")]

import numpy as np  # noqa: E402
from sts2env.env import Sts2Env  # noqa: E402
from sts2env.protocol import parse  # noqa: E402

FIELDS = ["header", "tok_ints", "tok_feats", "tok_priv", "cand_ints", "cand_feats"]
COMBAT = 1


def diff(o, rec: dict) -> str | None:
    for k in FIELDS:
        a, b = getattr(o, k), rec[k]
        if a.shape != b.shape:
            return f"{k}: shape {a.shape} vs {b.shape}"
        if a.tobytes() != b.tobytes():
            i = np.argwhere(a != b)[0]
            return f"{k}{tuple(int(x) for x in i)}: {a[tuple(i)]} vs {b[tuple(i)]}"
    return None


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--dll", required=True)
    ap.add_argument("--golden", default=str(ROOT / "out" / "golden" / "ironclad"))
    ap.add_argument("--character", default="IRONCLAD")
    a = ap.parse_args()
    total = same = combat = 0
    bad = []
    with Sts2Env(dll=Path(a.dll)) as env:
        for p in sorted(Path(a.golden).glob("*.pkl")):
            g = pickle.load(open(p, "rb"))
            t0 = time.time()
            env._proc.send({"op": "reset", "mode": "run", "character": a.character, "ascension": 10, "seed": g["seed"],
                            "labels": False, "snapshots": True, "route_summary": True, **g["extra"]})
            o = parse(env._proc.recv())
            n_same = 0
            for i, fr in enumerate(g["frames"]):
                total += 1
                combat += int(fr["obs"]["header"][1] == COMBAT)
                why = diff(o, fr["obs"])
                if why is None:
                    same += 1; n_same += 1
                else:
                    bad.append(f"{g['seed']} frame {i}: {why}")
                    break       # the runs diverge from here; later frames say nothing
                o = env.step(fr["action"])
            print(f"{g['seed']}: {n_same}/{len(g['frames'])} frames identical, {time.time() - t0:.0f} s", flush=True)
    for b in bad:
        print("  first difference:", b)
    print(f"total: {same}/{total} identical ({combat} combat decisions)")
    sys.exit(0 if same == total else 1)


if __name__ == "__main__":
    main()
