# Renders an SVG to a transparent PNG with headless Edge: renders on black and on white, recovers alpha from the
# difference (works whether or not the browser honours a transparent background).
import subprocess, sys, pathlib, re
import numpy as np
from PIL import Image

EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"


def shot(svg_path, w, h, bg, out):
    html = out.with_suffix(".html")
    html.write_text(f'<html><body style="margin:0;background:{bg}"><img src="{svg_path.as_uri()}" width="{w}" height="{h}"></body></html>', encoding="utf-8")
    subprocess.run([EDGE, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--force-device-scale-factor=1",
                    f"--window-size={max(w, 600)},{max(h, 600)}", f"--screenshot={out}", html.as_uri()], capture_output=True)
    html.unlink()
    return np.asarray(Image.open(out).convert("RGB").crop((0, 0, w, h)), dtype=np.float32) / 255.0


def render(svg_path: pathlib.Path, png_path: pathlib.Path, tmp: pathlib.Path):
    head = svg_path.read_text(encoding="utf-8")[:300]
    w, h = (int(x) for x in re.search(r'width="(\d+)" height="(\d+)"', head).groups())
    k = shot(svg_path, w, h, "#000", tmp / "k.png")
    wt = shot(svg_path, w, h, "#fff", tmp / "w.png")
    a = 1.0 - (wt - k).mean(axis=2)
    a = np.clip(a, 0, 1)
    rgb = np.where(a[..., None] > 1e-3, k / np.maximum(a[..., None], 1e-3), 0)
    img = np.dstack([np.clip(rgb, 0, 1), a])
    Image.fromarray((img * 255 + 0.5).astype(np.uint8), "RGBA").save(png_path)
    return w, h


if __name__ == "__main__":
    src, dst, tmp = (pathlib.Path(p).resolve() for p in sys.argv[1:4])
    for svg in sorted(src.glob("campfire_*.svg")):
        png = dst / (svg.stem + ".png")
        print(png.name, render(svg, png, tmp))
