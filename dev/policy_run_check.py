"""Compare the actions of the headless C# policy runs (dev/policy_run.ps1) with the golden runs (dev/golden_frames.py).

    .venv\\Scripts\\python.exe -I dev\\policy_run_check.py out\\policy\\golden.jsonl [out\\golden\\<character>]

For each golden seed: how many leading decisions agree, the first divergence (with the golden logits there, to see
whether it is a near-tie), and both outcomes.
"""
from __future__ import annotations

import json
import pickle
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
GOLDEN = ROOT / "out" / "golden" / "ironclad"


def main() -> None:
    golden = Path(sys.argv[2]) if len(sys.argv) > 2 else GOLDEN
    runs = [json.loads(line) for line in Path(sys.argv[1]).read_text(encoding="utf-8").splitlines() if line.strip()]
    for r in runs:
        p = golden / f"{r['seed']}.pkl"
        if not p.exists():
            continue
        g = pickle.load(open(p, "rb"))
        ga = [int(f["action"]) for f in g["frames"]]
        ca = r["actions"]
        n = next((i for i, (x, y) in enumerate(zip(ga, ca)) if x != y), min(len(ga), len(ca)))
        print(f"{r['seed']}: golden {len(ga)} decisions ({'win' if g['win'] else 'loss'}), C# {len(ca)} ({r['end']}); "
              f"first {n} identical")
        if n < min(len(ga), len(ca)):
            lg = [float(x) for x in g["frames"][n]["logits"]]
            top = sorted(range(len(lg)), key=lambda i: -lg[i])[:3]
            print(f"   diverges at {n}: golden {ga[n]}, C# {ca[n]}; golden logits top: "
                  + ", ".join(f"{i}={lg[i]:.4f}" for i in top))
        elif len(ga) == len(ca):
            print("   all actions identical")


if __name__ == "__main__":
    main()
