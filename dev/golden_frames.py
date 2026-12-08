"""Record "golden frames" for porting the network to C#: play a few greedy runs with an AlphaDefect network on the
headless engine and save, for every decision, the raw observation, the collated network input and PyTorch's output.

Run from the repository root (the venv and the upstream checkout come from scripts/setup_windows.ps1):

    $env:STS2_DOTNET = ".tools\\dotnet\\dotnet.exe"
    .venv\\Scripts\\python.exe -I dev\\golden_frames.py --runs 2 --out out\\golden\\ironclad

Output: one pickle per run with a list of frames: {"obs": raw arrays, "batch": collated inputs (numpy),
"logits": policy logits, "value": value, "action": the greedy action}.
"""
from __future__ import annotations

import argparse
import json
import pickle
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
UP = ROOT / "upstream" / "AlphaDefect-Public" / "game-v0.114.0"
sys.path[:0] = [str(UP / "python"), str(UP / "tools")]

import numpy as np  # noqa: E402
import torch  # noqa: E402
from sts2env.env import Sts2Env  # noqa: E402
from sts2env.protocol import parse  # noqa: E402
from sts2rl.features import Ragged, collate_ragged  # noqa: E402

MODE_RUN = 1      # sts2rl.actor: full-run frames are mode 1 (mode 0 is combat practice)
from ability_test import load_net  # noqa: E402


def obs_arrays(o) -> dict:
    return {k: (v.copy() if isinstance(v, np.ndarray) else v) for k, v in o.__dict__.items() if k != "labels"}


def batch_arrays(b) -> dict:
    return {k: (v.copy() if isinstance(v, np.ndarray) else v) for k, v in b.__dict__.items()}


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--ckpt", default=str(UP.parent / "weights" / "files_v6" / "ironclad_ema_v24782.pt"))
    ap.add_argument("--character", default="IRONCLAD")
    ap.add_argument("--extra", default='{"obs_format": 28, "loop_cut": true, "stall_turns": 20}')
    ap.add_argument("--seeds-file", default=str(UP.parent / "seeds" / "R1.json"))
    ap.add_argument("--runs", type=int, default=2)
    ap.add_argument("--first", type=int, default=0, help="skip this many seeds of the seeds file")
    ap.add_argument("--results-only", action="store_true",
                    help="no frames: append one JSON line per run (seed, win, floor) to <out>/results.jsonl (strength comparisons)")
    ap.add_argument("--out", required=True)
    a = ap.parse_args()
    torch.set_num_threads(2)
    net, blob = load_net(a.ckpt)
    net.eval()
    seeds = json.loads(Path(a.seeds_file).read_text(encoding="utf-8"))["seeds"][a.first:a.first + a.runs]
    out = Path(a.out)
    out.mkdir(parents=True, exist_ok=True)
    extra = json.loads(a.extra)
    with Sts2Env(dll=UP / "engine" / "Sts2Headless" / "bin" / "Release" / "net9.0" / "Sts2Headless.dll") as env:
        for seed in seeds:
            t0 = time.time()
            env._proc.send({"op": "reset", "mode": "run", "character": a.character, "ascension": 10, "seed": seed,
                            "labels": False, "snapshots": True, "route_summary": True, **extra})
            o = parse(env._proc.recv())
            frames = []
            while not o.done:
                b = collate_ragged(Ragged.from_obs([o], np.array([MODE_RUN])))
                with torch.no_grad():
                    logits, value = net.forward(b.to("cpu"))[:2]
                lg = logits[0, :o.num_actions].float().numpy()
                act = int(np.argmax(lg))
                if a.results_only:
                    o = env.step(act)
                    continue
                frames.append({"obs": obs_arrays(o), "batch": batch_arrays(b), "logits": lg, "value": float(value.reshape(-1)[0]),
                               "action": act})
                o = env.step(act)
            if a.results_only:
                with open(out / "results.jsonl", "a", encoding="utf-8") as f:
                    f.write(json.dumps({"seed": seed, "win": bool(o.victory), "floor": o.floor, "s": round(time.time() - t0, 1)}) + "\n")
                print(f"{seed}: {'WIN' if o.victory else 'loss'} floor {o.floor}, {time.time() - t0:.0f} s", flush=True)
                continue
            with open(out / f"{seed}.pkl", "wb") as f:
                pickle.dump({"seed": seed, "ckpt": Path(a.ckpt).name, "extra": extra, "win": bool(o.victory),
                             "floor": o.floor, "frames": frames}, f)
            print(f"{seed}: {'WIN' if o.victory else 'loss'} floor {o.floor}, {len(frames)} frames, {time.time() - t0:.0f} s", flush=True)


if __name__ == "__main__":
    main()
