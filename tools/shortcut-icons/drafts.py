import sys

# 20 colours: distinct mid-tones that read on light and dark desktops.
COLORS = [
    ("Terracotta", "#D97757"), ("Ocean", "#3B82C4"), ("Forest", "#2F9E5B"), ("Plum", "#9B59B6"),
    ("Amber", "#E0A526"), ("Teal", "#1FA2A0"), ("Rose", "#D9577F"), ("Indigo", "#5865D9"),
    ("Slate", "#5B6B7F"), ("Lime", "#7DB534"), ("Coral", "#F06A5A"), ("Sky", "#3FB1E3"),
    ("Grape", "#6C4AB6"), ("Mustard", "#C99A1E"), ("Mint", "#38B58F"), ("Ruby", "#C0392B"),
    ("Cocoa", "#8B5E3C"), ("Magenta", "#C2459E"), ("Steel", "#46779B"), ("Graphite", "#3F4650"),
]

W = 'fill="none" stroke="#fff" stroke-width="3.2" stroke-linecap="round" stroke-linejoin="round"'
F = 'fill="#fff"'

# Pictograms drawn in a 64x64 box, centred around 32,32, kept inside ~18..46.
PICS = [
    ("Rocket", f'<path {W} d="M32 16c6 4 9 11 8 20l-4 6h-8l-4-6c-1-9 2-16 8-20z"/><circle {F} cx="32" cy="28" r="3"/><path {W} d="M28 42l-4 6M36 42l4 6M32 44v5"/>'),
    ("Leaf", f'<path {W} d="M20 44c0-14 10-24 26-26-1 16-11 26-26 26z"/><path {W} d="M20 44l14-14"/>'),
    ("Cat", f'<path {W} d="M20 24l4-8 6 6h4l6-6 4 8v10c0 7-6 12-12 12s-12-5-12-12z"/><circle {F} cx="27" cy="33" r="2"/><circle {F} cx="37" cy="33" r="2"/>'),
    ("Coffee", f'<path {W} d="M18 28h22v8a10 10 0 0 1-10 10h-2a10 10 0 0 1-10-10z"/><path {W} d="M40 30h3a4 4 0 0 1 0 8h-3"/><path {W} d="M24 18c-2 2 2 4 0 6M31 18c-2 2 2 4 0 6"/>'),
    ("Planet", f'<circle {W} cx="32" cy="32" r="10"/><ellipse {W} cx="32" cy="32" rx="18" ry="6" transform="rotate(-20 32 32)"/>'),
    ("Star", f'<path {W} d="M32 17l4.6 9.4 10.4 1.5-7.5 7.3 1.8 10.3L32 40.6l-9.3 4.9 1.8-10.3-7.5-7.3 10.4-1.5z"/>'),
    ("Bolt", f'<path {W} d="M35 15L22 35h10l-3 14 13-20H32z"/>'),
    ("Flame", f'<path {W} d="M32 48c-8 0-12-6-12-12 0-8 8-12 8-20 6 4 6 8 6 10 2-2 3-4 3-6 4 4 7 9 7 16 0 6-4 12-12 12z"/>'),
    ("Moon", f'<path {W} d="M40 40a14 14 0 1 1-12-22 11 11 0 0 0 12 22z"/>'),
    ("Sun", f'<circle {W} cx="32" cy="32" r="7"/><path {W} d="M32 16v4M32 44v4M16 32h4M44 32h4M20.7 20.7l2.8 2.8M40.5 40.5l2.8 2.8M20.7 43.3l2.8-2.8M40.5 23.5l2.8-2.8"/>'),
    ("Mountain", f'<path {W} d="M16 44l11-18 7 10 5-6 9 14z"/><path {W} d="M24 31l3 2 3-2"/>'),
    ("Wave", f'<path {W} d="M16 30c4-4 8-4 12 0s8 4 12 0 6-3 8-2M16 40c4-4 8-4 12 0s8 4 12 0 6-3 8-2"/>'),
    ("Flower", f'<circle {F} cx="32" cy="32" r="3.5"/><path {W} d="M32 28c-3-6 3-10 0 0zM32 28c-5-3-5-9 0-11 5 2 5 8 0 11zM36 32c3-5 9-5 11 0-2 5-8 5-11 0zM32 36c5 3 5 9 0 11-5-2-5-8 0-11zM28 32c-3 5-9 5-11 0 2-5 8-5 11 0z"/>'),
    ("Music", f'<path {W} d="M27 42V20l16-4v22"/><circle {W} cx="23" cy="42" r="4"/><circle {W} cx="39" cy="38" r="4"/>'),
    ("Game", f'<path {W} d="M22 24h20a7 7 0 0 1 7 8l-1 8a4 4 0 0 1-7 2l-3-4H26l-3 4a4 4 0 0 1-7-2l-1-8a7 7 0 0 1 7-8z"/><path {W} d="M23 31v6M20 34h6"/><circle {F} cx="40" cy="32" r="1.8"/><circle {F} cx="43" cy="36" r="1.8"/>'),
    ("Book", f'<path {W} d="M32 22c-4-3-9-4-14-3v24c5-1 10 0 14 3 4-3 9-4 14-3V19c-5-1-10 0-14 3zM32 22v24"/>'),
    ("Code", f'<path {W} d="M26 22l-9 10 9 10M38 22l9 10-9 10M35 18l-6 28"/>'),
    ("Bug", f'<rect {W} x="24" y="24" width="16" height="20" rx="8"/><path {W} d="M28 20l2 4M36 20l-2 4M24 30h-6M40 30h6M24 38h-6M40 38h6M32 26v18"/>'),
    ("Gear", f'<circle {W} cx="32" cy="32" r="5"/><path {W} d="M32 17v5M32 42v5M17 32h5M42 32h5M21.4 21.4l3.5 3.5M39.1 39.1l3.5 3.5M21.4 42.6l3.5-3.5M39.1 24.9l3.5-3.5"/><circle {W} cx="32" cy="32" r="11"/>'),
    ("Heart", f'<path {W} d="M32 45s-14-8-14-18a7 7 0 0 1 14-3 7 7 0 0 1 14 3c0 10-14 18-14 18z"/>'),
]


def circle_pic(color, pic):
    return f'<svg viewBox="0 0 64 64" width="56" height="56"><circle cx="32" cy="32" r="30" fill="{color}"/>{pic}</svg>'


def logo(color):
    # The clauderoo mark: a pale square behind, a solid rounded square with a "C" in front.
    return (f'<svg viewBox="0 0 64 64" width="56" height="56">'
            f'<rect x="18" y="4" width="42" height="42" rx="9" fill="{color}" opacity=".45" stroke="{color}" stroke-width="2"/>'
            f'<rect x="4" y="18" width="42" height="42" rx="9" fill="{color}" stroke="#00000033" stroke-width="2"/>'
            f'<path d="M33 31a9 9 0 1 0 0 16" fill="none" stroke="#fff" stroke-width="6" stroke-linecap="round"/></svg>')


def hybrid(color, pic):
    # The clauderoo two-square shape, with a pictogram on the front square.
    return (f'<svg viewBox="0 0 64 64" width="56" height="56">'
            f'<rect x="18" y="4" width="42" height="42" rx="9" fill="{color}" opacity=".45"/>'
            f'<rect x="4" y="18" width="42" height="42" rx="9" fill="{color}"/>'
            f'<g transform="translate(-7 7) scale(.9) translate(3.5 3.5)">{pic}</g></svg>')


def grid(cells):
    items = "".join(
        f'<div style="display:flex;flex-direction:column;align-items:center;gap:4px;width:76px">{svg}'
        f'<span style="font-size:11px;opacity:.75">{name}</span></div>' for name, svg in cells)
    return f'<div style="display:flex;flex-wrap:wrap;gap:14px 10px;padding:12px 4px">{items}</div>'


a = grid([(n, circle_pic(COLORS[i][1], p)) for i, (n, p) in enumerate(PICS)])
b = grid([(name, logo(c)) for name, c in COLORS])
c = grid([(n, hybrid(COLORS[i][1], p)) for i, (n, p) in enumerate(PICS)])

desk_items = [("Claude · work · api", circle_pic(COLORS[1][1], PICS[16][1])),
              ("Claude · personal · blog", circle_pic(COLORS[2][1], PICS[1][1])),
              ("Claude · work · infra", hybrid(COLORS[0][1], PICS[18][1])),
              ("Claude · personal · game", hybrid(COLORS[7][1], PICS[14][1])),
              ("Claude · work · docs", logo(COLORS[5][1])),
              ("Claude · personal · notes", logo(COLORS[3][1]))]
desk = "".join(
    f'<div style="display:flex;flex-direction:column;align-items:center;gap:6px;width:96px;text-align:center">{svg}'
    f'<span style="font-size:11px;color:#fff;text-shadow:0 1px 2px #000">{t}</span></div>' for t, svg in desk_items)

html = f"""<h2>Shortcut icons: pick a direction</h2>
<p class="subtitle">Three original sets of 20. Click the one you like (you can mix: tell me in the terminal). Shown at roughly desktop size.</p>

<div class="cards">
  <div class="card" data-choice="pictures" onclick="toggleSelect(this)">
    <div class="card-image">{a}</div>
    <div class="card-body"><h3>A. Pictures on coloured circles</h3>
      <p>Closest to the Chrome/Edge profile feel. Each icon is its own picture and colour, so projects are easy to tell apart. Doesn't say "clauderoo" at a glance.</p></div>
  </div>
  <div class="card" data-choice="logo-colours" onclick="toggleSelect(this)">
    <div class="card-image">{b}</div>
    <div class="card-body"><h3>B. The clauderoo logo in 20 colours</h3>
      <p>Always reads as clauderoo; colour tells shortcuts apart (e.g. one colour per profile). Harder to tell apart past 4-5 shortcuts.</p></div>
  </div>
  <div class="card" data-choice="hybrid" onclick="toggleSelect(this)">
    <div class="card-image">{c}</div>
    <div class="card-body"><h3>C. Pictures on the clauderoo shape</h3>
      <p>A mix: the logo's two-square shape says clauderoo, the picture and colour say which project.</p></div>
  </div>
</div>

<h3 style="margin-top:28px">How they'd look on a desktop</h3>
<div style="background:linear-gradient(135deg,#1e3a5f,#4a6d8c);border-radius:10px;padding:22px;display:flex;flex-wrap:wrap;gap:18px">{desk}</div>
"""

open(sys.argv[1], "w", encoding="utf-8").write(html)
