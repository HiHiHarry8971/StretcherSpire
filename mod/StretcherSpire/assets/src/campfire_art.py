# Original campfire props for the stretcher team's rest site (drawn from scratch; no game art traced or copied).
# Writes SVGs next to this script; scripts render them to PNG at 2x the in-game size (see render step in the doc).
# Look: painterly-ish: wobbly dark outlines, turbulence texture, under-lighting from a fire below/in front.
import pathlib, sys

OUT = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else pathlib.Path(__file__).parent
INK = "#1c120c"

COMMON = """
<filter id="wob" x="-5%" y="-5%" width="110%" height="110%">
  <feTurbulence type="fractalNoise" baseFrequency="0.018" numOctaves="2" seed="{seed}" result="n"/>
  <feDisplacementMap in="SourceGraphic" in2="n" scale="7" xChannelSelector="R" yChannelSelector="G"/>
</filter>
<filter id="grain" x="0" y="0" width="100%" height="100%">
  <feTurbulence type="fractalNoise" baseFrequency="0.9" numOctaves="3" seed="{seed}" result="g"/>
  <feColorMatrix in="g" type="matrix" values="0 0 0 0 0  0 0 0 0 0  0 0 0 0 0  0 0 0 0.55 -0.12" result="ga"/>
  <feComposite in="ga" in2="SourceGraphic" operator="in"/>
</filter>
<filter id="streak" x="0" y="0" width="100%" height="100%">
  <feTurbulence type="fractalNoise" baseFrequency="0.004 0.12" numOctaves="2" seed="{seed}" result="g"/>
  <feColorMatrix in="g" type="matrix" values="0 0 0 0 0.08  0 0 0 0 0.04  0 0 0 0 0.02  0 0 0 0.9 -0.25" result="ga"/>
  <feComposite in="ga" in2="SourceGraphic" operator="in"/>
</filter>
<filter id="soft"><feGaussianBlur stdDeviation="3"/></filter>
"""


def svg(w, h, body, seed=3, extra_defs=""):
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" viewBox="0 0 {w} {h}">'
            f'<defs>{COMMON.format(seed=seed)}{extra_defs}</defs>{body}</svg>')


def textured(shape, fill, grain=True, streak=False, outline=6):
    """A shape filled, then grain/streak texture clipped to it, then a wobbly ink outline."""
    s = f'<g filter="url(#wob)">{shape.format(fill=fill, stroke="none", sw=0)}'
    if streak:
        s += f'<g filter="url(#streak)">{shape.format(fill="#000", stroke="none", sw=0)}</g>'
    if grain:
        s += f'<g filter="url(#grain)">{shape.format(fill="#000", stroke="none", sw=0)}</g>'
    if outline:
        s += shape.format(fill="none", stroke=INK, sw=outline)
    return s + '</g>'


# ---------------- stretcher on two crates (1120 x 380, 2x) ----------------
def stretcher():
    d = """
<linearGradient id="wood" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#4a2f1c"/><stop offset="0.55" stop-color="#7a4c2a"/><stop offset="1" stop-color="#d98b47"/></linearGradient>
<linearGradient id="woodDark" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#2e1d12"/><stop offset="1" stop-color="#6a4224"/></linearGradient>
<linearGradient id="crate" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#3a2516"/><stop offset="0.5" stop-color="#6b4325"/><stop offset="1" stop-color="#c47a3c"/></linearGradient>
<linearGradient id="canvas" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#6e6450"/><stop offset="0.6" stop-color="#a8987a"/><stop offset="1" stop-color="#e7c08a"/></linearGradient>
<linearGradient id="rope" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#8a7350"/><stop offset="1" stop-color="#e3b878"/></linearGradient>
"""
    b = []
    # crates (under everything)
    for cx in (230, 890):
        x0, y0, w, h = cx - 105, 205, 210, 165
        rect = f'<path d="M{x0},{y0+6} L{x0+w},{y0} L{x0+w+4},{y0+h} L{x0-3},{y0+h-2} Z" fill="{{fill}}" stroke="{{stroke}}" stroke-width="{{sw}}" stroke-linejoin="round"/>'
        b.append(textured(rect, "url(#crate)", streak=True))
        # planks and cross brace
        for i in (1, 2):
            yy = y0 + i * h / 3
            b.append(f'<path d="M{x0+4},{yy+3} L{x0+w-2},{yy-2}" stroke="{INK}" stroke-width="4" opacity=".8" filter="url(#wob)"/>')
        b.append(f'<path d="M{x0+10},{y0+h-10} L{x0+w-10},{y0+14}" stroke="#2a1a10" stroke-width="16" stroke-linecap="round" filter="url(#wob)"/>')
        b.append(f'<path d="M{x0+12},{y0+h-4} L{x0+w-8},{y0+20}" stroke="#d08a48" stroke-width="4" opacity=".7" filter="url(#wob)"/>')
        b.append(f'<path d="M{x0},{y0+h-3} L{x0+w},{y0+h-3}" stroke="#ffb066" stroke-width="5" opacity=".55"/>')
    # back pole
    bp = '<path d="M28,118 Q560,108 1092,116 L1094,140 Q560,134 26,142 Z" fill="{fill}" stroke="{stroke}" stroke-width="{sw}" stroke-linejoin="round"/>'
    b.append(textured(bp, "url(#woodDark)", streak=True))
    # canvas sagging between the poles (seen a little from below: the belly shows)
    cv = '<path d="M150,128 Q560,150 970,128 L978,196 Q560,262 142,196 Z" fill="{fill}" stroke="{stroke}" stroke-width="{sw}" stroke-linejoin="round"/>'
    b.append(textured(cv, "url(#canvas)"))
    for x in range(200, 960, 70):  # stitched seams / folds
        b.append(f'<path d="M{x},{140} Q{x+8},{185} {x+2},{212 + 18*(1-abs(x-560)/420)}" stroke="#5a4c38" stroke-width="3" opacity=".45" filter="url(#wob)"/>')
    b.append('<path d="M160,200 Q560,262 960,200" stroke="#ffd29a" stroke-width="5" fill="none" opacity=".7" filter="url(#wob)"/>')
    # rope lashings at the canvas ends
    for x in (150, 970):
        for k in range(4):
            b.append(f'<path d="M{x-14+k*9},{118} q6,48 2,96" stroke="url(#rope)" stroke-width="6" fill="none" stroke-linecap="round" filter="url(#wob)"/>')
    # front pole: thick, lit from below, worn handles
    fp = '<path d="M14,186 Q560,176 1106,184 L1108,222 Q560,216 12,226 Z" fill="{fill}" stroke="{stroke}" stroke-width="{sw}" stroke-linejoin="round"/>'
    b.append(textured(fp, "url(#wood)", streak=True))
    for x0, x1 in ((14, 110), (1010, 1106)):
        b.append(f'<path d="M{x0+4},{190} L{x1},{188} L{x1},{220} L{x0+4},{224} Z" fill="#2a1a10" opacity=".45" filter="url(#wob)"/>')
    b.append('<path d="M20,222 Q560,214 1102,220" stroke="#ffc37e" stroke-width="5" fill="none" opacity=".75" filter="url(#wob)"/>')
    # wrap bindings on the front pole
    for x in (140, 980):
        for k in range(3):
            b.append(f'<path d="M{x-10+k*10},180 q5,25 0,48" stroke="url(#rope)" stroke-width="7" fill="none" stroke-linecap="round" filter="url(#wob)"/>')
    return svg(1120, 380, "".join(b), seed=5, extra_defs=d)


# ---------------- patched quilt mound (880 x 300, 2x) ----------------
def blanket():
    d = """
<linearGradient id="quilt" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#3e1a1f"/><stop offset="0.45" stop-color="#7a3326"/><stop offset="0.85" stop-color="#c7612f"/><stop offset="1" stop-color="#f09a4a"/></linearGradient>
<linearGradient id="fold" x1="0" y1="0" x2="1" y2="0">
  <stop offset="0" stop-color="#d8c7a0"/><stop offset="1" stop-color="#9c8a66"/></linearGradient>
<clipPath id="qclip"><path d="M30,286 C24,210 70,150 150,132 C250,108 330,70 450,82 C560,92 620,60 720,84 C800,104 850,170 856,286 Z"/></clipPath>
"""
    mound = '<path d="M30,286 C24,210 70,150 150,132 C250,108 330,70 450,82 C560,92 620,60 720,84 C800,104 850,170 856,286 Z" fill="{fill}" stroke="{stroke}" stroke-width="{sw}" stroke-linejoin="round"/>'
    b = [textured(mound, "url(#quilt)", outline=0)]
    # patches (inside the mound), stitched
    patches = [(160, 150, 120, 80, "#56683a", -6), (330, 110, 140, 90, "#34506e", 4), (520, 100, 110, 80, "#9a7432", -3),
               (660, 130, 120, 95, "#56683a", 8), (250, 200, 130, 70, "#9a7432", 2), (470, 190, 150, 75, "#34506e", -4)]
    pg = []
    for x, y, w, h, c, r in patches:
        pg.append(f'<g transform="rotate({r} {x+w/2} {y+h/2})"><rect x="{x}" y="{y}" width="{w}" height="{h}" fill="{c}" opacity=".88"/>'
                  f'<rect x="{x+7}" y="{y+7}" width="{w-14}" height="{h-14}" fill="none" stroke="#f2d9a0" stroke-width="3" stroke-dasharray="9 7" opacity=".8"/></g>')
    b.append(f'<g clip-path="url(#qclip)" filter="url(#wob)">{"".join(pg)}'
             # under-light wash and top shadow over the patches
             '<rect x="0" y="210" width="880" height="90" fill="#ff8a3a" opacity=".35"/>'
             '<rect x="0" y="0" width="880" height="120" fill="#1a0c10" opacity=".35"/>'
             # folds
             '<path d="M120,286 Q170,200 150,140 M330,286 Q360,180 340,92 M560,286 Q590,190 600,88 M760,286 Q770,200 740,96" '
             'stroke="#200d10" stroke-width="10" fill="none" opacity=".35" filter="url(#soft)"/></g>')
    # grain over the whole quilt
    b.append(f'<g filter="url(#wob)"><g filter="url(#grain)">{mound.format(fill="#000", stroke="none", sw=0)}</g></g>')
    # turned-down hem at the head end (left), lighter cloth
    hem = '<path d="M30,286 C24,214 60,160 120,140 C140,190 140,240 132,286 Z" fill="{fill}" stroke="{stroke}" stroke-width="{sw}" stroke-linejoin="round"/>'
    b.append(textured(hem, "url(#fold)", outline=5))
    b.append(f'<g filter="url(#wob)">{mound.format(fill="none", stroke=INK, sw=6)}</g>')
    b.append('<path d="M40,282 C300,270 600,270 850,282" stroke="#ffc27a" stroke-width="6" fill="none" opacity=".75" filter="url(#wob)"/>')
    return svg(880, 300, "".join(b), seed=9, extra_defs=d)


# ---------------- pillow (280 x 130, 2x) ----------------
def pillow():
    d = """<linearGradient id="pil" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#8f8472"/><stop offset="0.6" stop-color="#d2c6ad"/><stop offset="1" stop-color="#f3d6a8"/></linearGradient>"""
    p = '<path d="M20,70 C10,30 60,16 140,22 C220,16 272,30 262,70 C272,108 220,120 140,114 C60,120 10,108 20,70 Z" fill="{fill}" stroke="{stroke}" stroke-width="{sw}"/>'
    b = textured(p, "url(#pil)", outline=5)
    b += '<path d="M60,40 Q140,60 220,38 M70,96 Q140,80 210,98" stroke="#6f6454" stroke-width="4" fill="none" opacity=".5" filter="url(#wob)"/>'
    return svg(280, 130, b, seed=11, extra_defs=d)


# ---------------- bucket, no words (170 x 190, 2x) ----------------
def bucket():
    d = """<linearGradient id="bk" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#3a2416"/><stop offset="0.6" stop-color="#6a4226"/><stop offset="1" stop-color="#cf8442"/></linearGradient>
<linearGradient id="band" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#3b3a40"/><stop offset="1" stop-color="#b88a5a"/></linearGradient>"""
    body = '<path d="M18,40 L152,40 L138,178 L32,178 Z" fill="{fill}" stroke="{stroke}" stroke-width="{sw}" stroke-linejoin="round"/>'
    b = textured(body, "url(#bk)", streak=True, outline=5)
    for x in (52, 85, 118):
        b += f'<path d="M{x},44 L{x-3 + (x-85)*-0.08},176" stroke="{INK}" stroke-width="3" opacity=".6" filter="url(#wob)"/>'
    for y, w in ((70, 128), (150, 104)):
        b += f'<rect x="{85-w/2-3}" y="{y}" width="{w+6}" height="12" rx="3" fill="url(#band)" stroke="{INK}" stroke-width="3" filter="url(#wob)"/>'
    b += f'<ellipse cx="85" cy="40" rx="67" ry="9" fill="#9fdcf2" stroke="{INK}" stroke-width="5" filter="url(#wob)"/>'
    b += '<ellipse cx="80" cy="39" rx="40" ry="4" fill="#e6fbff" opacity=".7"/>'
    b += '<path d="M36,174 L136,174" stroke="#ffb066" stroke-width="5" opacity=".6"/>'
    return svg(170, 190, b, seed=13, extra_defs=d)


for name, fn in (("stretcher", stretcher), ("blanket", blanket), ("pillow", pillow), ("bucket", bucket)):
    (OUT / f"campfire_{name}.svg").write_text(fn(), encoding="utf-8")
print("svgs ok")
