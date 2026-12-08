"""Export an AlphaDefect network's policy (candidate logits) for one decision at a time (batch of one) to ONNX, and
check it against PyTorch on golden frames (dev/golden_frames.py).

The upstream model batches many decisions with Python-level grouping (b["groups"], the integer b["width"], branches on
whether an optional index tensor is empty). A traced ONNX graph would freeze those. For a batch of one this script
rewrites exactly those spots as plain tensor operations, by patching the upstream source text at load time; every other
line of the model runs unchanged. The value head is not exported: teammates only need the policy.

    .venv\\Scripts\\python.exe -I dev\\export_onnx.py --golden out\\golden\\ironclad --out out\\onnx\\ironclad.onnx
"""
from __future__ import annotations

import argparse
import inspect
import pickle
import sys
import textwrap
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
UP = ROOT / "upstream" / "AlphaDefect-Public" / "game-v0.114.0"
sys.path[:0] = [str(UP / "python"), str(UP / "tools")]

import numpy as np  # noqa: E402
import torch  # noqa: E402
import sts2rl.model as M  # noqa: E402
import torch.nn.functional as F  # noqa: E402,F401
from ability_test import load_net  # noqa: E402

# Inputs of the exported graph, in order. Everything the policy path reads; nothing of the value head.
INPUTS = ["tok_ints", "tok_feats", "pw_src", "pw_dst", "mv_src", "mv_dst", "pool_tok", "pool_dst", "pool_cnt", "core_idx",
          "cand_ints", "cand_feats", "cand_a", "cand_b", "decision", "mode", "macro", "glob_tok", "glob_boss", "glob_hist",
          "glob_last", "glob_stage", "glob_draw", "glob_shop", "glob_v18", "glob_v19", "gain_tok", "gain_id", "enc_src", "enc_dst"]


def _patch(fn, replacements: list[tuple[str, str]]):
    """Recompile an upstream method with exact text replacements; each old text must occur exactly once."""
    src = textwrap.dedent(inspect.getsource(fn))
    for old, new in replacements:
        old, new = old.strip("\n"), new.strip("\n")     # multi-line texts come pre-indented (_lines)
        if src.count(old) != 1:
            raise RuntimeError(f"patch text found {src.count(old)} times in {fn.__name__}: {old[:80]!r}")
        src = src.replace(old, new)
    ns: dict = {}
    exec(compile(src, f"<patched {fn.__name__}>", "exec"), M.__dict__, ns)
    return ns[fn.__name__]


def _lines(s: str, indent: int) -> str:
    return textwrap.indent(textwrap.dedent(s).strip("\n"), " " * indent)


ENCODE_ATTN_OLD = _lines('''
    no_pad = torch.zeros(B, N_POOLS, dtype=torch.bool, device=e.device)
    g = e.new_zeros(B, d); pos, val = [], []
    for idx, kg in b["groups"]:
        ci, cm = b["core_idx"][idx, :kg], b["core_mask"][idx, :kg]
        x = torch.cat([e[ci], pools[idx]], 1)
        pad = torch.cat([~cm, no_pad[idx]], 1)
        h = self.norm(self.encoder(x, src_key_padding_mask=pad))
        valid = (~pad).to(h.dtype)[..., None]
        pos.append(ci[cm]); val.append(h[:, :kg][cm])
        # .to(g.dtype)：fp32 下是空操作；推理用 bf16 / fp16 自动混合精度时 h 是半精度、g 是 fp32，index_put 要求同类型
        g = g.index_put((idx,), ((h * valid).sum(1) / valid.sum(1).clamp(min=1)).to(g.dtype))
    val = torch.cat(val)
    ctx = val.new_zeros(e.shape[0], d).index_put((torch.cat(pos),), val)
''', 4)
ENCODE_ATTN_NEW = _lines('''
    # batch of one (export): every core record is valid, no padding
    ci = b["core_idx"][0]
    x = torch.cat([e[ci], pools[0]], 0)
    # the same computation as nn.TransformerEncoderLayer(norm_first=True, relu, no dropout), written out like the
    # upstream _attend_packed so that no sequence length is frozen into the graph
    H = self.cfg.heads
    dh = d // H
    for layer in self.encoder.layers:
        hh = layer.norm1(x)
        qkv = F.linear(hh, layer.self_attn.in_proj_weight, layer.self_attn.in_proj_bias).reshape(-1, 3, H, dh)
        q, k, v = qkv[:, 0].transpose(0, 1), qkv[:, 1].transpose(0, 1), qkv[:, 2].transpose(0, 1)
        att = torch.softmax(torch.matmul(q, k.transpose(1, 2)) * (1.0 / dh ** 0.5), -1)
        o = torch.matmul(att, v).transpose(0, 1).reshape(-1, d)
        x = x + layer.self_attn.out_proj(o)
        x = x + layer.linear2(F.relu(layer.linear1(layer.norm2(x))))
    h = self.norm(x)[None]
    g = h.mean(1)
    slot = torch.cumsum(torch.ones_like(ci), 0) - 1
    ctx = e.new_zeros(e.shape[0], d).index_put((ci,), h[0][slot])
''', 4)


def patch_model(net) -> None:
    enc = _patch(M.PolicyValueNet._encode, [
        (ENCODE_ATTN_OLD, ENCODE_ATTN_NEW),
        ('if b.get("gain_tok") is not None and b["gain_tok"].numel():', 'if True:'),
        ('if b.get("enc_src") is not None and b["enc_src"].numel():', 'if True:'),
        ('if self.fast and e.is_cuda:', 'if False:'),
    ])
    cl = _patch(M.PolicyValueNet._cand_logits, [
        ('logits = score.new_full((B, b["width"]), float("-inf")).index_put((b["cand_step"], b["cand_slot"]), score)',
         'logits = score[None]'),
        ('logits = torch.where((~b["has_cand"])[:, None] & (torch.arange(logits.shape[1], device=e.device) == 0), 0.0, logits)', 'pass'),
    ])
    net._encode = enc.__get__(net)
    net._cand_logits = cl.__get__(net)


_INDEX_ADD, _INDEX_ADD_ = torch.Tensor.index_add, torch.Tensor.index_add_


def _scatter_index(index: torch.Tensor, source: torch.Tensor) -> torch.Tensor:
    return index.reshape(-1, *([1] * (source.dim() - 1))).expand_as(source)


def _index_add(self, dim, index, source, *, alpha=1):
    assert dim == 0 and alpha == 1
    return self.scatter_add(0, _scatter_index(index, source), source)


def _index_add_(self, dim, index, source, *, alpha=1):
    assert dim == 0 and alpha == 1
    return self.scatter_add_(0, _scatter_index(index, source), source)


class Policy(torch.nn.Module):
    """Positional inputs (INPUTS) → logits [n_cands] for one decision with at least two candidates."""

    def __init__(self, net):
        super().__init__()
        self.net = net

    def forward(self, *xs):
        # index_add exports to a scatter that overwrites repeated indices (several powers on one creature) instead of
        # summing them; scatter_add exports with reduction "add", so use it while the policy runs
        torch.Tensor.index_add, torch.Tensor.index_add_ = _index_add, _index_add_
        try:
            return self._forward(*xs)
        finally:
            torch.Tensor.index_add, torch.Tensor.index_add_ = _INDEX_ADD, _INDEX_ADD_

    def _forward(self, *xs):
        b = dict(zip(INPUTS, xs))
        n = b["cand_ints"].shape[0]
        zeros = torch.zeros_like(b["cand_a"])
        b.update(core_mask=torch.ones_like(b["core_idx"], dtype=torch.bool), cand_step=zeros, cand_slot=torch.cumsum(torch.ones_like(zeros), 0) - 1,
                 has_cand=torch.ones_like(b["macro"]), attend=False)
        net = self.net
        rec = net._recycle(b) if net.cfg.recycle else None
        e, ctx, g = net._encode(b, rec)
        logits, _ = net._cand_logits(b, e, ctx, g, None if rec is None else rec["cand"])
        return logits[0]


def to_inputs(batch: dict) -> list[torch.Tensor]:
    return [torch.from_numpy(np.ascontiguousarray(batch[k])) for k in INPUTS]


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--ckpt", default=str(UP.parent / "weights" / "files_v6" / "ironclad_ema_v24782.pt"))
    ap.add_argument("--golden", required=True)
    ap.add_argument("--out", required=True)
    a = ap.parse_args()
    torch.set_num_threads(4)
    torch.backends.mha.set_fastpath_enabled(False)
    net, blob = load_net(a.ckpt)
    net.eval()
    print("config:", {k: blob["config"]["model"].get(k) for k in ("recycle", "macro_attend", "obs_v16", "future_head", "fast", "d_model", "layers")})
    frames = [f for p in sorted(Path(a.golden).glob("*.pkl")) for f in pickle.load(open(p, "rb"))["frames"]]
    multi = [f for f in frames if len(f["logits"]) >= 2]
    print(f"{len(frames)} golden frames, {len(multi)} with two or more candidates")

    # numeric noise of the unpatched model itself: fast path on (as when the golden frames were recorded) vs off
    from sts2rl.features import Ragged  # noqa: F401
    with torch.no_grad():
        worst = 0.0
        for f in multi[:400]:
            bt = {k: (torch.from_numpy(v) if isinstance(v, np.ndarray) else v) for k, v in f["batch"].items()}
            bt["groups"] = [(torch.from_numpy(i) if isinstance(i, np.ndarray) else i, kg) for i, kg in f["batch"]["groups"]]
            lg = net.forward(bt)[0][0, :len(f["logits"])].numpy()
            worst = max(worst, float(np.abs(lg - f["logits"]).max()))
    print(f"unpatched model, fast path off vs golden (400 frames): max |diff| {worst:.2e}")
    patch_model(net)
    pol = Policy(net).eval()
    # 1. the patched PyTorch model against the golden logits
    worst, agree = 0.0, 0
    with torch.no_grad():
        for f in multi:
            lg = pol(*to_inputs(f["batch"])).numpy()
            worst = max(worst, float(np.abs(lg - f["logits"]).max()))
            agree += int(np.argmax(lg) == f["action"])
    print(f"patched PyTorch vs golden: max |diff| {worst:.2e}, same action {agree}/{len(multi)}")

    # 2. export: the example should have every optional index tensor non-empty where possible
    def score(f):
        return sum(f["batch"][k].size > 0 for k in ("pw_src", "mv_src", "gain_tok", "enc_src")) * 1000 + len(f["batch"]["tok_ints"])
    ex = max(multi, key=score)
    out = Path(a.out); out.parent.mkdir(parents=True, exist_ok=True)
    dyn = {}
    for k in INPUTS:
        arr = ex["batch"][k]
        dyn[k] = {i: f"{k}_d{i}" for i in range(arr.ndim) if not (arr.ndim == 2 and i == 1 and k not in ("core_idx",)) and not (k in ("decision", "mode", "macro") )}
    t0 = time.time()
    with torch.no_grad():
        torch.onnx.export(pol, tuple(to_inputs(ex["batch"])), str(out), input_names=INPUTS, output_names=["logits"],
                          dynamic_axes={**dyn, "logits": {0: "n_cands"}}, opset_version=17, dynamo=False)
    print(f"exported {out} ({out.stat().st_size / 1e6:.1f} MB) in {time.time() - t0:.0f} s")

    # 3. ONNX Runtime against the golden logits
    import onnxruntime as ort
    so = ort.SessionOptions(); so.intra_op_num_threads = 2
    sess = ort.InferenceSession(str(out), so, providers=["CPUExecutionProvider"])
    used = {i.name for i in sess.get_inputs()}      # torch drops inputs a network never reads (older formats)
    if len(used) < len(INPUTS):
        print("inputs not in the graph:", [k for k in INPUTS if k not in used])
    worst, agree, ms = 0.0, 0, []
    for f in multi:
        feed = {k: np.ascontiguousarray(f["batch"][k]) for k in INPUTS if k in used}
        t = time.perf_counter()
        lg = sess.run(None, feed)[0]
        ms.append((time.perf_counter() - t) * 1000)
        worst = max(worst, float(np.abs(lg - f["logits"]).max()))
        agree += int(np.argmax(lg) == f["action"])
    print(f"ONNX Runtime vs golden: max |diff| {worst:.2e}, same action {agree}/{len(multi)}, "
          f"median {np.median(ms):.1f} ms, p99 {np.percentile(ms, 99):.1f} ms (2 threads)")


if __name__ == "__main__":
    main()
