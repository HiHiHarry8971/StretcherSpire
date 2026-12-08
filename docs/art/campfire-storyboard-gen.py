# Generates rough layout previews (SVG) of the low-angle campfire key frame.
# Original silhouettes only; UI boxes are our own rectangles measured from a screenshot.
import sys, pathlib

OUT = pathlib.Path(sys.argv[1])
W, H = 1920, 1080
HORIZON = 700
FIRE_X, FIRE_Y = 960, 940
FONT = "Microsoft YaHei, SimHei, sans-serif"

DARK = "#15111b"
RIM = "#ff9a3c"


def defs():
    return f"""<defs>
<linearGradient id="sky" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#06050a"/><stop offset="0.45" stop-color="#14121e"/>
  <stop offset="0.65" stop-color="#2b1d1d"/><stop offset="1" stop-color="#2b1d1d"/></linearGradient>
<linearGradient id="ground" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#3b2619"/><stop offset="1" stop-color="#0f0a09"/></linearGradient>
<radialGradient id="glow" cx="{FIRE_X}" cy="{FIRE_Y-60}" r="900" gradientUnits="userSpaceOnUse">
  <stop offset="0" stop-color="#ffb347" stop-opacity="0.75"/>
  <stop offset="0.35" stop-color="#ff7a2a" stop-opacity="0.30"/>
  <stop offset="1" stop-color="#ff7a2a" stop-opacity="0"/></radialGradient>
<radialGradient id="vign" cx="960" cy="760" r="1250" gradientUnits="userSpaceOnUse">
  <stop offset="0.45" stop-color="#000" stop-opacity="0"/>
  <stop offset="1" stop-color="#000" stop-opacity="0.85"/></radialGradient>
<linearGradient id="shadowUp" x1="0" y1="1" x2="0" y2="0">
  <stop offset="0" stop-color="#000" stop-opacity="0.65"/><stop offset="1" stop-color="#000" stop-opacity="0"/></linearGradient>
<linearGradient id="quilt" x1="0" y1="1" x2="0" y2="0">
  <stop offset="0" stop-color="#d9733a"/><stop offset="0.5" stop-color="#8a3b2c"/><stop offset="1" stop-color="#4a2026"/></linearGradient>
<linearGradient id="wood" x1="0" y1="1" x2="0" y2="0">
  <stop offset="0" stop-color="#e0904a"/><stop offset="0.6" stop-color="#6b3f22"/><stop offset="1" stop-color="#3a2415"/></linearGradient>
<filter id="blur4"><feGaussianBlur stdDeviation="4"/></filter>
<filter id="blur2"><feGaussianBlur stdDeviation="2"/></filter>
<filter id="blur12"><feGaussianBlur stdDeviation="12"/></filter>
</defs>"""


def rimmed(path, tx, ty, s=1.0, flip=False, dx=6, dy=5, extra=""):
    """Dark silhouette with an orange under-rim on the fire side (light comes from below)."""
    sx = -s if flip else s
    t = f"translate({tx},{ty}) scale({sx},{s})"
    # the rim copy is shifted toward the fire and downward, in screen space
    rx = -dx if flip else dx
    return (f'<g transform="translate({rx},{dy}) {t}"><path d="{path}" fill="{RIM}" filter="url(#blur2)"/></g>'
            f'<g transform="{t}"><path d="{path}" fill="{DARK}"/>{extra}</g>')


def background():
    p = [f'<rect width="{W}" height="{H}" fill="url(#sky)"/>']
    # cave wall texture: a few big faint arches
    for x, r, o in [(300, 520, .10), (960, 700, .08), (1650, 560, .10)]:
        p.append(f'<ellipse cx="{x}" cy="{HORIZON}" rx="{r}" ry="{r*0.9}" fill="none" stroke="#3a2e3a" stroke-width="40" opacity="{o}"/>')
    # cave ceiling with stalactites (sits under the top bar anyway)
    pts = "M0,0 L1920,0 L1920,230 "
    xs = list(range(1920, -1, -80))
    import random
    rnd = random.Random(7)
    for x in xs:
        pts += f"L{x},{rnd.randint(150, 260)} L{x-40},{rnd.randint(190, 330)} "
    pts += "L0,200 Z"
    p.append(f'<path d="{pts}" fill="#050409"/>')
    # ground plane: low camera, almost edge-on
    p.append(f'<rect x="0" y="{HORIZON}" width="{W}" height="{H-HORIZON}" fill="url(#ground)"/>')
    p.append(f'<path d="M0,{HORIZON} Q960,{HORIZON-18} 1920,{HORIZON}" stroke="#5a3a26" stroke-width="3" fill="none" opacity=".6"/>')
    return "\n".join(p)


def up_shadow(x_base, w_base, x_top, w_top, y_base=HORIZON+120, y_top=60):
    return (f'<path d="M{x_base-w_base/2},{y_base} L{x_top-w_top/2},{y_top} L{x_top+w_top/2},{y_top} '
            f'L{x_base+w_base/2},{y_base} Z" fill="url(#shadowUp)" filter="url(#blur12)"/>')


def glow():
    return f'<rect width="{W}" height="{H}" fill="url(#glow)" style="mix-blend-mode:screen"/>'


def fire(scale=1.0):
    x, y = FIRE_X, FIRE_Y
    s = scale
    g = [f'<g transform="translate({x},{y}) scale({s})">']
    g.append('<ellipse cx="0" cy="40" rx="190" ry="34" fill="#000" opacity=".35"/>')
    # logs, lit from the flames above them -> bright tops
    g.append('<rect x="-150" y="-10" width="300" height="34" rx="16" fill="#4a2a18" transform="rotate(-12)"/>')
    g.append('<rect x="-150" y="-10" width="300" height="34" rx="16" fill="#5a321c" transform="rotate(14)"/>')
    for i, (cx, cy) in enumerate([(-170, 30), (-110, 46), (-40, 52), (40, 52), (110, 46), (170, 30)]):
        g.append(f'<ellipse cx="{cx}" cy="{cy}" rx="38" ry="11" fill="#3d3236" stroke="#ff9a3c" stroke-opacity=".5" stroke-width="3"/>')
    g.append('<path d="M-120,10 C-140,-90 -60,-120 -50,-200 C-20,-150 10,-220 0,-290 C60,-210 50,-150 80,-180 C110,-120 150,-60 120,10 Z" fill="#ff6a1f"/>')
    g.append('<path d="M-80,10 C-90,-70 -30,-90 -20,-160 C10,-120 30,-170 30,-210 C70,-150 60,-100 90,-110 C100,-60 100,-20 80,10 Z" fill="#ffb02e"/>')
    g.append('<path d="M-40,10 C-50,-40 -10,-60 0,-110 C20,-70 40,-80 45,-50 C55,-20 45,0 40,10 Z" fill="#fff0a8"/>')
    g.append('</g>')
    # sparks rising (stop below the cards)
    import random
    rnd = random.Random(3)
    for _ in range(26):
        sx = x + rnd.randint(-160, 160)
        sy = rnd.randint(520, 860)
        g.append(f'<circle cx="{sx}" cy="{sy}" r="{rnd.choice([2,3,3,4])}" fill="#ffd27a" opacity="{rnd.uniform(.4,.95):.2f}"/>')
    return "\n".join(g)


def foreground_rocks():
    return (f'<path d="M0,1080 L0,960 Q80,900 170,950 Q240,910 300,990 L340,1080 Z" fill="#07060a" filter="url(#blur4)"/>'
            f'<path d="M1920,1080 L1920,930 Q1840,880 1760,940 Q1700,920 1650,1000 L1620,1080 Z" fill="#07060a" filter="url(#blur4)"/>'
            f'<path d="M150,1080 L210,1010 L260,1080 Z" fill="#0a080d"/>')


def zzz(x, y):
    out = []
    for i, (dx, dy, fs, op) in enumerate([(0, 0, 34, .95), (-40, -48, 46, .8), (-92, -106, 60, .6)]):
        out.append(f'<text x="{x+dx}" y="{y+dy}" font-family="{FONT}" font-weight="700" font-size="{fs}" '
                   f'fill="#f3ead0" opacity="{op}" transform="rotate(-10 {x+dx} {y+dy})">Z</text>')
    return "\n".join(out)


def bubble(x, y, w, text, tail_to, fs=28):
    h = fs + 34
    tx, ty = tail_to
    bx = min(max(tx, x + 30), x + w - 30)
    by = y + h
    return (f'<g><path d="M{bx-16},{by-2} L{tx},{ty} L{bx+16},{by-2} Z" fill="#f6efdc" stroke="#2a1d16" stroke-width="3"/>'
            f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="22" fill="#f6efdc" stroke="#2a1d16" stroke-width="3"/>'
            f'<rect x="{bx-14}" y="{by-6}" width="28" height="6" fill="#f6efdc"/>'
            f'<text x="{x+w/2}" y="{y+h/2+fs*0.36}" text-anchor="middle" font-family="{FONT}" font-weight="700" '
            f'font-size="{fs}" fill="#2a1d16">{text}</text></g>')


def boss_on_bed(kind):
    """老大 lying behind the fire. kind: 'stretcher' or 'bed' or 'plain'."""
    g = []
    y = 735  # stretcher top surface
    x0, x1 = 680, 1240
    # supports
    if kind == "bed":
        for cx in (745, 1175):  # two stuffed backpacks
            g.append(f'<path d="M{cx-60},{y+95} Q{cx-70},{y+20} {cx-30},{y+10} L{cx+30},{y+10} Q{cx+70},{y+20} {cx+60},{y+95} Z" fill="#5c4a2e"/>')
            g.append(f'<path d="M{cx-60},{y+95} Q{cx},{y+80} {cx+60},{y+95}" stroke="#e8a060" stroke-width="5" fill="none"/>')
            g.append(f'<rect x="{cx-24}" y="{y+40}" width="48" height="26" rx="6" fill="#4a3a24" stroke="#d58a4a" stroke-width="2"/>')
    else:
        for cx in (745, 1175):  # crates / rocks
            g.append(f'<rect x="{cx-55}" y="{y+15}" width="110" height="80" fill="url(#wood)" stroke="#24160d" stroke-width="3"/>')
            g.append(f'<path d="M{cx-55},{y+15} L{cx+55},{y+95} M{cx+55},{y+15} L{cx-55},{y+95}" stroke="#24160d" stroke-width="3"/>')
    # back pole, canvas, front pole (we see the underside a little: low camera)
    g.append(f'<line x1="{x0+20}" y1="{y-6}" x2="{x1-20}" y2="{y-6}" stroke="#4a2c18" stroke-width="12" stroke-linecap="round"/>')
    g.append(f'<path d="M{x0+40},{y} Q960,{y+34} {x1-40},{y} L{x1-40},{y+10} Q960,{y+46} {x0+40},{y+10} Z" fill="#b89a6a"/>')
    g.append(f'<path d="M{x0+40},{y+10} Q960,{y+46} {x1-40},{y+10}" stroke="#ffcf8a" stroke-width="4" fill="none" opacity=".8"/>')
    g.append(f'<line x1="{x0}" y1="{y+12}" x2="{x1}" y2="{y+12}" stroke="url(#wood)" stroke-width="20" stroke-linecap="round"/>')
    g.append(f'<line x1="{x0}" y1="{y+20}" x2="{x1}" y2="{y+20}" stroke="#ffb066" stroke-width="3" opacity=".7"/>')
    # pillow
    g.append(f'<ellipse cx="772" cy="{y-18}" rx="62" ry="24" fill="#d8cdb4"/>')
    # quilt mound (patched)
    g.append(f'<path d="M800,{y+2} C820,{y-70} 900,{y-92} 980,{y-80} C1060,{y-70} 1100,{y-100} 1160,{y-70} C1200,{y-50} 1215,{y-20} 1215,{y+2} Z" fill="url(#quilt)"/>')
    for px, py, pw, ph, c in [(880, y-62, 46, 34, "#6f7d4a"), (1010, y-58, 52, 30, "#3f5a78"), (1120, y-60, 40, 30, "#a8803a")]:
        g.append(f'<rect x="{px}" y="{py}" width="{pw}" height="{ph}" fill="{c}" opacity=".85" stroke="#f2d9a0" stroke-dasharray="5 4" stroke-width="2"/>')
    g.append(f'<path d="M800,{y+2} C870,{y-10} 1150,{y-10} 1215,{y+2}" stroke="#ffb066" stroke-width="5" fill="none" opacity=".7"/>')
    # feet sticking out
    g.append(f'<ellipse cx="1228" cy="{y-30}" rx="16" ry="24" fill="#c99a78"/><ellipse cx="1214" cy="{y-46}" rx="14" ry="20" fill="#b88a6a"/>')
    # head (tilted back, mouth open), nightcap on bed version
    g.append(f'<circle cx="770" cy="{y-48}" r="38" fill="#d9a27e"/>')
    g.append(f'<path d="M745,{y-12} Q770,{y+4} 798,{y-16}" stroke="#ffcf9a" stroke-width="5" fill="none"/>')
    g.append(f'<path d="M752,{y-58} q8,-6 16,0 M776,{y-62} q8,-6 16,0" stroke="#3a2418" stroke-width="4" fill="none"/>')
    g.append(f'<ellipse cx="784" cy="{y-30}" rx="12" ry="9" fill="#3a1a14"/>')
    if kind == "bed":
        g.append(f'<path d="M738,{y-62} Q760,{y-110} 810,{y-80} Q790,{y-120} 700,{y-130} Q720,{y-96} 738,{y-62} Z" fill="#3f5a78"/>')
        g.append(f'<circle cx="700" cy="{y-130}" r="12" fill="#f2ead6"/>')
    # drool string down to a bucket
    g.append(f'<path d="M786,{y-22} Q790,{y+20} 786,{y+60} T790,{y+92}" stroke="#9fe3ff" stroke-width="4" fill="none" opacity=".9"/>')
    g.append(f'<ellipse cx="790" cy="{y+100}" rx="8" ry="11" fill="#9fe3ff"/>')
    return "\n".join(g)


def bucket(x, y, label=True):
    s = (f'<path d="M{x-40},{y} L{x+40},{y} L{x+32},{y+64} L{x-32},{y+64} Z" fill="#5a4a3a" stroke="#ffb066" stroke-width="3"/>'
         f'<ellipse cx="{x}" cy="{y}" rx="40" ry="4" fill="#9fe3ff" opacity=".85"/>')
    if label:
        s += f'<text x="{x}" y="{y+44}" text-anchor="middle" font-family="{FONT}" font-size="22" font-weight="700" fill="#f2d9a0">口水</text>'
    return s


# ---------- figures (original, generic silhouettes; local origin = feet) ----------
STAND_BIG = ("M-120,0 L-80,-230 L-135,-290 Q-150,-430 -70,-470 L70,-470 Q150,-430 135,-290 L80,-230 L120,0 "
             "L35,0 L12,-190 L-12,-190 L-35,0 Z M0,-470 m-50,-30 a52,52 0 1,0 100,0 a52,52 0 1,0 -100,0 Z "
             "M-10,-580 q10,-30 22,0 z")
STAND_SLIM = ("M-85,0 L-55,-250 L-95,-300 Q-105,-450 -50,-480 L50,-480 Q105,-450 95,-300 L55,-250 L85,0 "
              "L25,0 L8,-210 L-8,-210 L-25,0 Z M0,-480 m-44,-34 a44,44 0 1,0 88,0 a44,44 0 1,0 -88,0 Z")
SEATED = ("M-150,0 Q-160,-90 -40,-110 L140,-110 Q170,-60 150,0 Z "  # rock
          "M-90,-110 L-150,-120 L-170,-40 L-130,-40 L-120,-90 L-40,-150 L-20,-300 Q0,-350 60,-345 Q120,-330 115,-250 L90,-110 Z "
          "M40,-350 m-42,-22 a42,42 0 1,0 84,0 a42,42 0 1,0 -84,0 Z")
KNEEL = ("M-60,0 L-120,-10 L-150,-120 L-60,-150 L-70,-330 Q-60,-410 20,-410 Q90,-400 90,-330 L70,-150 L120,-120 L90,0 Z "
         "M15,-410 m-46,-36 a46,46 0 1,0 92,0 a46,46 0 1,0 -92,0 Z")


def eyes(x, y, both=True, dx=18):
    s = f'<circle cx="{x+dx}" cy="{y}" r="7" fill="#ffd25a"/>'
    if both:
        s += f'<circle cx="{x-dx}" cy="{y}" r="7" fill="#ffd25a"/>'
    else:
        s += f'<path d="M{x-dx-8},{y} h16" stroke="#ffd25a" stroke-width="3"/>'
    return s


def ui_overlay(note_y=None):
    st = 'fill="#ffffff" fill-opacity=".06" stroke="#ffffff" stroke-opacity=".75" stroke-width="3" stroke-dasharray="14 10"'
    lab = f'font-family="{FONT}" font-size="22" fill="#ffffff" fill-opacity=".85"'
    o = [f'<rect x="4" y="4" width="1912" height="186" {st}/>',
         f'<text x="24" y="180" {lab}>顶栏 + 遗物栏（游戏 UI）</text>',
         f'<rect x="760" y="198" width="400" height="58" {st}/>',
         f'<text x="960" y="236" text-anchor="middle" {lab}>标题</text>',
         f'<rect x="325" y="282" width="1275" height="196" {st}/>',
         f'<text x="962" y="390" text-anchor="middle" {lab}>四张选项卡（休息 / 锻造 / …）</text>',
         f'<rect x="4" y="198" width="246" height="178" {st}/>',
         f'<text x="18" y="295" {lab}>队友面板</text>',
         f'<rect x="1580" y="840" width="336" height="236" {st}/>',
         f'<text x="1748" y="955" text-anchor="middle" {lab}>继续按钮</text>',
         f'<text x="1748" y="985" text-anchor="middle" {lab}>（位置未确认，预留）</text>',
         f'<line x1="0" y1="492" x2="1920" y2="492" stroke="#7fe0ff" stroke-width="2" stroke-dasharray="6 8" opacity=".8"/>',
         f'<text x="1900" y="516" text-anchor="end" font-family="{FONT}" font-size="20" fill="#7fe0ff">人物安全线 y ≥ 492（45%）</text>',
         f'<text x="1900" y="{HORIZON-8}" text-anchor="end" font-family="{FONT}" font-size="20" fill="#7fe0ff" opacity=".8">地平线 ≈ 65%（镜头很低）</text>']
    return "\n".join(o)


def label(title):
    return (f'<rect x="380" y="120" width="1160" height="62" rx="10" fill="#000" fill-opacity=".7"/>'
            f'<text x="960" y="162" text-anchor="middle" font-family="{FONT}" font-size="30" font-weight="700" fill="#ffe08a">'
            f'粗略布局预览 · 非最终美术 ｜ {title}</text>')


def annot(x, y, tx, ty, text, anchor="start"):
    return (f'<line x1="{x}" y1="{y}" x2="{tx}" y2="{ty}" stroke="#7fe0ff" stroke-width="2"/>'
            f'<circle cx="{x}" cy="{y}" r="6" fill="#7fe0ff"/>'
            f'<text x="{tx + (8 if anchor=="start" else -8)}" y="{ty+7}" text-anchor="{anchor}" font-family="{FONT}" '
            f'font-size="22" fill="#e9fbff" stroke="#000" stroke-width="5" paint-order="stroke">{text}</text>')


def tag(x, y, t):
    return (f'<text x="{x}" y="{y}" text-anchor="middle" font-family="{FONT}" font-size="24" font-weight="700" '
            f'fill="#ffe08a" stroke="#000" stroke-width="6" paint-order="stroke">{t}</text>')


def frame(body, title):
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{H}" viewBox="0 0 {W} {H}">'
            f'{defs()}{body}{ui_overlay()}{label(title)}</svg>')


# ---------- A: stretcher, fan + 肃静 board / seated one-eyed watch ----------
def scene_a():
    b = [background(),
         up_shadow(430, 260, 330, 520), up_shadow(1320, 300, 1440, 560), up_shadow(960, 420, 960, 700),
         boss_on_bed("stretcher"), bucket(700, 835), fire(0.72), glow()]
    # 肃静 board planted in the ground, left
    b.append('<line x1="160" y1="1060" x2="160" y2="620" stroke="#3a2415" stroke-width="16"/>')
    b.append('<rect x="95" y="560" width="130" height="250" rx="8" fill="#7a2a22" stroke="#e8a060" stroke-width="5"/>')
    b.append(f'<text x="160" y="660" text-anchor="middle" font-family="{FONT}" font-size="72" font-weight="900" fill="#f6e2b0">肃</text>')
    b.append(f'<text x="160" y="760" text-anchor="middle" font-family="{FONT}" font-size="72" font-weight="900" fill="#f6e2b0">静</text>')
    # 前担: standing, big, holding a long palm fan over 老大's head
    fan = ('<g transform="translate(170,-455)"><line x1="0" y1="0" x2="150" y2="-80" stroke="#b07a40" stroke-width="16" stroke-linecap="round"/>'
           '<g transform="translate(190,-100) rotate(-25)"><ellipse rx="70" ry="46" fill="#8fae4a"/>'
           '<path d="M-60,0 L60,0 M-42,-30 L42,30 M-42,30 L42,-30 M0,-44 L0,44" stroke="#5f7a2c" stroke-width="5"/></g></g>'
           '<path d="M90,-420 L170,-455" stroke="#15111b" stroke-width="44" stroke-linecap="round"/>')
    b.append(rimmed(STAND_BIG, 440, 1110, 0.95, extra=fan + eyes(0, -500)))
    # 后担: seated on a rock, arms crossed, one eye open, spare pole leaned beside
    b.append('<line x1="1490" y1="1080" x2="1450" y2="580" stroke="#4a2c18" stroke-width="18" stroke-linecap="round"/>')
    arms = '<path d="M-30,-250 L90,-240" stroke="#2a2230" stroke-width="30" stroke-linecap="round"/>'
    b.append(rimmed(SEATED, 1320, 1060, 1.15, flip=True, extra=arms + eyes(40, -375, both=False)))
    b.append(zzz(735, 655))
    b.append(bubble(30, 498, 380, "老大睡吧，小的们守夜。", (420, 600)))
    b.append(foreground_rocks())
    b.append('<rect width="1920" height="1080" fill="url(#vign)"/>')
    return frame("\n".join(b), "A 担架 · 前担扇风举「肃静」 · 后担睁一只眼")


# ---------- B: sick bed, socks on a stick / ledger ----------
def scene_b():
    b = [background(),
         up_shadow(470, 300, 380, 600), up_shadow(1400, 260, 1500, 520), up_shadow(960, 420, 960, 700),
         boss_on_bed("bed"), bucket(700, 835)]
    # hanging sign on the bed pole
    b.append('<line x1="1236" y1="748" x2="1236" y2="790" stroke="#3a2415" stroke-width="3"/>')
    b.append('<rect x="1176" y="788" width="120" height="44" rx="6" fill="#d9c49a" stroke="#3a2415" stroke-width="3"/>')
    b.append(f'<text x="1236" y="818" text-anchor="middle" font-family="{FONT}" font-size="20" font-weight="700" fill="#3a2415">休息中</text>')
    b.append(fire(0.72))
    # socks drying on a stick over the fire (held by 前担)
    b.append('<line x1="640" y1="820" x2="900" y2="760" stroke="#5a3a20" stroke-width="9" stroke-linecap="round"/>')
    b.append('<path d="M850,770 l0,46 q0,14 18,14 l18,0 l0,-14 l-18,-2 l0,-48 z" fill="#c8c0b0"/>')
    b.append('<path d="M880,764 l0,40 q0,14 18,14 l18,0 l0,-14 l-18,-2 l0,-42 z" fill="#a8b0c8"/>')
    for i in range(3):
        b.append(f'<path d="M{858+i*16},740 q8,-14 0,-28 q-8,-14 0,-28" stroke="#ddd" stroke-width="3" fill="none" opacity=".45"/>')
    b.append(glow())
    arm = '<path d="M60,-300 L170,-235" stroke="#15111b" stroke-width="40" stroke-linecap="round"/>'
    b.append(rimmed(KNEEL, 470, 1075, 1.1, extra=arm + eyes(30, -455)))
    # 后担 standing, leaning on a pole, holding an open ledger
    b.append('<line x1="1290" y1="1080" x2="1290" y2="520" stroke="#4a2c18" stroke-width="18" stroke-linecap="round"/>')
    book = ('<g transform="rotate(8)"><rect x="-70" y="-46" width="140" height="92" fill="#e9dcb8" stroke="#3a2415" stroke-width="3"/>'
            '<line x1="0" y1="-46" x2="0" y2="46" stroke="#3a2415" stroke-width="3"/>'
            f'<text x="-35" y="14" text-anchor="middle" font-family="{FONT}" font-size="34" font-weight="900" fill="#7a2a22">账</text>'
            '<path d="M14,-20 h40 M14,0 h40 M14,20 h30" stroke="#3a2415" stroke-width="3"/></g>')
    b.append(rimmed(STAND_SLIM, 1420, 1110, 0.93, flip=True, extra=eyes(0, -514, both=False)))
    b.append(f'<g transform="translate(1480,800)">{book}</g>')
    b.append(zzz(735, 655))
    b.append(bubble(1480, 520, 420, "老大流口水的样子，像极了智慧。", (1430, 600), fs=26))
    b.append(foreground_rocks())
    b.append('<rect width="1920" height="1080" fill="url(#vign)"/>')
    return frame("\n".join(b), "B 病床 · 前担烤袜子 · 后担记账")


# ---------- C: buildable map (stock poses + shipped art + code) ----------
def scene_c():
    b = [background(),
         up_shadow(430, 300, 330, 560), up_shadow(1340, 300, 1460, 560), up_shadow(960, 420, 960, 700),
         boss_on_bed("stretcher"), bucket(700, 835, label=False), fire(0.72), glow()]
    b.append(rimmed(SEATED, 470, 1060, 1.2, extra=eyes(40, -375)))
    b.append(rimmed(SEATED, 1340, 1060, 1.2, flip=True, extra=eyes(40, -375)))
    b.append(zzz(735, 655))
    b.append(foreground_rocks())
    b.append('<rect width="1920" height="1080" fill="url(#vign)"/>')
    b.append(annot(470, 760, 40, 560, "游戏自带：小弟休息坐姿（Spine，按幕三选一）"))
    b.append(annot(1390, 760, 1560, 615, "同上：镜像 + 放大 + 压低"))
    b.append(annot(1000, 640, 1120, 545, "老大：die 末帧？（是否躺平未确认）＋ mod 自带被子图"))
    b.append(annot(1180, 790, 1260, 815, "mod 自带：担架/箱子图（要手绘）"))
    b.append(annot(960, 820, 600, 990, "游戏自带火堆 ＋ 代码画暖光叠加"))
    b.append(annot(790, 790, 300, 900, "代码画：口水、Zzz、火星"))
    b.append(annot(300, 430, 30, 440, "代码画：向上长影"))
    return frame("\n".join(b), "C 可落地版 · 每块用什么做")


for name, fn in [("A", scene_a), ("B", scene_b), ("C", scene_c)]:
    (OUT / f"campfire-storyboard-{name}.svg").write_text(fn(), encoding="utf-8")
print("ok")
