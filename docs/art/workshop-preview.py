# Composes the Steam Workshop preview image (docs/art/workshop-preview.png, 1024x1024, must stay under 1 MB) from
# the mod's own campfire art (mod/StretcherSpire/assets, original art). No game assets.
# Run: .venv\Scripts\python.exe docs\art\workshop-preview.py
import math, os, pathlib, random
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = pathlib.Path(__file__).resolve().parents[2]
ASSETS = ROOT / "mod" / "StretcherSpire" / "assets"
OUT = ROOT / "docs" / "art" / "workshop-preview.png"
S = 1024


def font(names, size):
    for n in names:
        p = pathlib.Path(os.environ.get("WINDIR", r"C:\Windows")) / "Fonts" / n
        if p.exists():
            return ImageFont.truetype(str(p), size)
    return ImageFont.load_default()


def scaled(name, width):
    im = Image.open(ASSETS / name).convert("RGBA")
    return im.resize((width, round(im.height * width / im.width)), Image.LANCZOS)


# Background: dark spire night with a warm glow at the bottom (like a fire off-screen).
bg = Image.new("RGB", (S, S))
px = bg.load()
for y in range(S):
    for x in range(S):
        d = math.hypot((x - S / 2) / S, (y - S * 0.92) / S)
        t = max(0.0, 1.0 - d * 1.6)
        top = (18, 16, 26)
        warm = (150, 72, 28)
        px[x, y] = tuple(int(top[i] + (warm[i] - top[i]) * t * t) for i in range(3))
img = bg.convert("RGBA")

# Embers.
rnd = random.Random(7)
glow = Image.new("RGBA", (S, S))
g = ImageDraw.Draw(glow)
for _ in range(70):
    x, y = rnd.uniform(60, S - 60), rnd.uniform(S * 0.35, S * 0.95)
    r = rnd.uniform(1.5, 4)
    g.ellipse((x - r, y - r, x + r, y + r), fill=(255, 190, 90, rnd.randint(120, 230)))
img = Image.alpha_composite(img, glow.filter(ImageFilter.GaussianBlur(1)))

# The stretcher with 老大 tucked in: stretcher, blanket on top, pillow at the head end, bucket beside it.
stretcher = scaled("campfire_stretcher.png", 820)
blanket = scaled("campfire_blanket.png", 585)
pillow = scaled("campfire_pillow.png", 155)
bucket = scaled("campfire_bucket.png", 120)
sx, sy = (S - stretcher.width) // 2, 600
# Shadow under it.
sh = Image.new("RGBA", (S, S))
ImageDraw.Draw(sh).ellipse((sx + 40, sy + stretcher.height - 40, sx + stretcher.width - 40, sy + stretcher.height + 30), fill=(0, 0, 0, 150))
img = Image.alpha_composite(img, sh.filter(ImageFilter.GaussianBlur(14)))
img.alpha_composite(stretcher, (sx, sy))
deck = sy + round(stretcher.height * 0.33)  # top of the canvas bed
img.alpha_composite(pillow, (sx + 100, deck - pillow.height + 30))
img.alpha_composite(blanket, (sx + 192, deck - blanket.height + 40))
img.alpha_composite(bucket, (sx + stretcher.width - 30, sy + stretcher.height - bucket.height + 10))

# Zzz over the pillow.
d = ImageDraw.Draw(img)
zf = [font(["segoeuib.ttf", "arialbd.ttf"], s) for s in (40, 54, 70)]
for i, (dx, dy) in enumerate(((0, 0), (40, -60), (95, -135))):
    d.text((sx + 150 + dx, deck - 120 + dy), "Z", font=zf[i], fill=(230, 220, 200, 210 - i * 30))

# Title.
zh = font(["msyhbd.ttc", "simhei.ttf"], 150)
en = font(["segoeuib.ttf", "arialbd.ttf"], 64)
sub = font(["msyh.ttc", "simhei.ttf"], 40)


def centered(text, f, y, fill, stroke=6):
    w = d.textlength(text, font=f)
    d.text(((S - w) / 2, y), text, font=f, fill=fill, stroke_width=stroke, stroke_fill=(20, 12, 8))


centered("担架尖塔", zh, 110, (255, 214, 120))
centered("STRETCHER SPIRE", en, 300, (240, 232, 214), 4)
centered("两个 AI 小弟，抬着你爬塔", sub, 405, (225, 205, 175), 3)

img.convert("RGB").save(OUT, optimize=True)
print(OUT, img.size, OUT.stat().st_size, "bytes")
assert OUT.stat().st_size < 1_000_000, "Workshop preview must be under 1 MB"
