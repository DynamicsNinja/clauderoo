'use strict';
// The clauderoo promo timeline. Every scene positions itself from the time t alone (seconds), so
// renderAt(t) always draws the same frame. Times follow the storyboard (~80 s, 11 scenes).

const DURATION = 80;
const IMG = '../../docs/images/';
const frame = document.getElementById('frame');
const root = document.getElementById('root');
const capEl = document.getElementById('cap');
const gridEl = document.getElementById('grid');

// ---------- helpers ----------
const clamp = (x, a = 0, b = 1) => Math.min(b, Math.max(a, x));
const ease = x => (x = clamp(x), x < .5 ? 4 * x * x * x : 1 - Math.pow(-2 * x + 2, 3) / 2);   // cubic in/out
const eout = x => (x = clamp(x), 1 - Math.pow(1 - x, 3));
const back = x => { x = clamp(x); const c1 = 1.70158, c3 = c1 + 1; return 1 + c3 * Math.pow(x - 1, 3) + c1 * Math.pow(x - 1, 2); };
const prog = (t, a, d) => clamp((t - a) / d);
const lerp = (a, b, k) => a + (b - a) * k;
const esc = s => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
const rnd = i => { const x = Math.sin(i * 12.9898 + 78.233) * 43758.5453; return x - Math.floor(x); };
// Fade in over [a, a+d] and out over [b-d, b].
const window_ = (t, a, b, d = .4) => ease(prog(t, a, d)) * (1 - ease(prog(t, b - d, d)));

function el(tag, cls, parent, html, style) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (html != null) e.innerHTML = html;
  if (style) Object.assign(e.style, style);
  (parent || root).appendChild(e);
  return e;
}
const px = v => v + 'px';

// The clauderoo mark (same drawing as docs/images/logo.png).
const LOGO = (size, front = '#C8643F', backc = '#F0B8A2', stroke = '#8F3F25') =>
  `<svg viewBox="0 0 64 64" width="${size}" height="${size}">` +
  `<rect x="18" y="4" width="42" height="42" rx="9" fill="${backc}" stroke="${stroke}" stroke-width="2.4"/>` +
  `<rect x="4" y="18" width="42" height="42" rx="9" fill="${front}" stroke="${stroke}" stroke-width="2.4"/>` +
  `<path d="M33 31a9 9 0 1 0 0 16" fill="none" stroke="#fff" stroke-width="6" stroke-linecap="round"/></svg>`;

// Shortcut icon art from tools/shortcut-icons/drafts.py (hybrid() + PICS).
const W = 'fill="none" stroke="#fff" stroke-width="3.2" stroke-linecap="round" stroke-linejoin="round"';
const F = 'fill="#fff"';
const PICS = {
  Code: `<path ${W} d="M26 22l-9 10 9 10M38 22l9 10-9 10M35 18l-6 28"/>`,
  Rocket: `<path ${W} d="M32 16c6 4 9 11 8 20l-4 6h-8l-4-6c-1-9 2-16 8-20z"/><circle ${F} cx="32" cy="28" r="3"/><path ${W} d="M28 42l-4 6M36 42l4 6M32 44v5"/>`,
  Leaf: `<path ${W} d="M20 44c0-14 10-24 26-26-1 16-11 26-26 26z"/><path ${W} d="M20 44l14-14"/>`,
  Cat: `<path ${W} d="M20 24l4-8 6 6h4l6-6 4 8v10c0 7-6 12-12 12s-12-5-12-12z"/><circle ${F} cx="27" cy="33" r="2"/><circle ${F} cx="37" cy="33" r="2"/>`,
  Coffee: `<path ${W} d="M18 28h22v8a10 10 0 0 1-10 10h-2a10 10 0 0 1-10-10z"/><path ${W} d="M40 30h3a4 4 0 0 1 0 8h-3"/><path ${W} d="M24 18c-2 2 2 4 0 6M31 18c-2 2 2 4 0 6"/>`,
  Game: `<path ${W} d="M22 24h20a7 7 0 0 1 7 8l-1 8a4 4 0 0 1-7 2l-3-4H26l-3 4a4 4 0 0 1-7-2l-1-8a7 7 0 0 1 7-8z"/><path ${W} d="M23 31v6M20 34h6"/><circle ${F} cx="40" cy="32" r="1.8"/><circle ${F} cx="43" cy="36" r="1.8"/>`,
  Book: `<path ${W} d="M32 22c-4-3-9-4-14-3v24c5-1 10 0 14 3 4-3 9-4 14-3V19c-5-1-10 0-14 3zM32 22v24"/>`,
  Heart: `<path ${W} d="M32 45s-14-8-14-18a7 7 0 0 1 14-3 7 7 0 0 1 14 3c0 10-14 18-14 18z"/>`,
};
const hybrid = (color, pic, size) =>
  `<svg viewBox="0 0 64 64" width="${size}" height="${size}">` +
  `<rect x="18" y="4" width="42" height="42" rx="9" fill="#fff"/>` +
  `<rect x="18" y="4" width="42" height="42" rx="9" fill="${color}" opacity=".45"/>` +
  `<rect x="4" y="18" width="42" height="42" rx="9" fill="${color}"/>` +
  `<g transform="translate(-7 7) scale(.9) translate(3.5 3.5)">${pic}</g></svg>`;

// ---------- terminal ----------
const PROMPT = 'PS C:\\src\\api> ';
let seedCounter = 1;
function typedTimes(text, at, cps) {
  const seed = (seedCounter += 97), ts = [];
  let tt = at;
  for (let i = 0; i < text.length; i++) {
    let d = (1 / cps) * (0.55 + 0.9 * rnd(seed + i));
    if (text[i] === ' ') d *= 1.4;
    tt += d;
    ts.push(tt);
  }
  return ts;
}
const P = at => ({ at, text: PROMPT, cls: 'pr' });
const T = (at, text, cps = 14) => ({ at, text, cls: 'cmd', cps });
const O = (at, text, cls = 'out') => ({ at, text, cls });

function Term(parent, { title, color, x, y, w, h, font }) {
  const e = el('div', 'term', parent, null, { left: px(x), top: px(y), width: px(w), height: px(h) });
  e.innerHTML = `<div class="bar"><span style="background:#ff5f57"></span><span style="background:#febc2e"></span>` +
    `<span style="background:#28c840"></span><b style="color:${color}">${esc(title)}</b></div><div class="tbody"></div>`;
  const body = e.querySelector('.tbody');
  body.style.fontSize = px(font);
  const lines = [];
  let last = '';
  return {
    el: e,
    line(...segs) {
      for (const s of segs) if (s.cps) s.times = typedTimes(s.text, s.at, s.cps);
      lines.push(segs);
      return this;
    },
    render(t) {
      const out = [];
      let lastKey = -1, typing = false;
      for (const segs of lines) {
        if (segs[0].at > t) break;
        let h = '';
        for (const s of segs) {
          if (s.at > t) break;
          let txt = s.text;
          if (s.times) {
            let n = 0;
            while (n < s.times.length && s.times[n] <= t) n++;
            txt = txt.slice(0, n);
            if (n > 0) lastKey = Math.max(lastKey, s.times[n - 1]);
            else lastKey = Math.max(lastKey, s.at);
            if (n < s.text.length) typing = true;
          } else lastKey = Math.max(lastKey, s.at);
          h += `<span class="${s.cls || ''}">${esc(txt)}</span>`;
        }
        out.push(h);
      }
      const since = t - lastKey;
      const on = typing || since < 0.45 || ((since - 0.45) % 1.0) > 0.5;
      const cur = `<span class="cur" style="opacity:${on ? 1 : 0}"></span>`;
      if (out.length) out[out.length - 1] += cur; else out.push(cur);
      const html = out.map(l => `<div>${l}</div>`).join('');
      if (html !== last) { body.innerHTML = html; last = html; }
    },
  };
}

// ---------- screenshot with a camera ----------
function Shot(parent, src, w, h) {
  const e = el('div', 'shot', parent, null, { width: px(w), height: px(h) });
  const img = el('img', null, e);
  img.src = IMG + src; img.width = w; img.height = h; img.alt = '';
  const spot = el('div', 'spot', e);
  return {
    el: e, w, h, S: 1, X: 0, Y: 0,
    // Scale S, with image point F placed at screen point P.
    set(S, Fp, Pp, alpha = 1) {
      this.S = S; this.X = Pp[0] - Fp[0] * S; this.Y = Pp[1] - Fp[1] * S;
      e.style.transform = `translate(${this.X}px,${this.Y}px) scale(${S})`;
      e.style.opacity = alpha;
    },
    cam(keys, t, alpha = 1) { const c = camAt(keys, t); this.set(c.S, c.F, c.P, alpha); },
    map(x, y) { return [this.X + x * this.S, this.Y + y * this.S]; },
    // Dim everything but rect r = [x1, y1, x2, y2] (image pixels) and ring it.
    spot(r, a, dim = .58) {
      if (!r || a <= 0.001) { spot.style.display = 'none'; return; }
      Object.assign(spot.style, {
        display: 'block', left: px(r[0]), top: px(r[1]), width: px(r[2] - r[0]), height: px(r[3] - r[1]),
        borderRadius: px(8 / this.S), boxShadow: `0 0 0 4000px rgba(12,8,7,${dim * a})`,
        outline: `${3.5 / this.S}px solid rgba(232,145,111,${a})`, outlineOffset: px(2 / this.S),
      });
    },
  };
}
function camAt(keys, t) {
  if (t <= keys[0].t) return keys[0];
  for (let i = 0; i < keys.length - 1; i++) {
    const a = keys[i], b = keys[i + 1];
    if (t <= b.t) {
      const k = ease((t - a.t) / (b.t - a.t));
      return { S: lerp(a.S, b.S, k), F: [lerp(a.F[0], b.F[0], k), lerp(a.F[1], b.F[1], k)], P: [lerp(a.P[0], b.P[0], k), lerp(a.P[1], b.P[1], k)] };
    }
  }
  return keys[keys.length - 1];
}
const rectLerp = (a, b, k) => a.map((v, i) => lerp(v, b[i], ease(k)));

// ---------- scenes ----------
const scenes = [];
function scene(s, e, build) {
  const sceneEl = el('div', 'scene');
  const stage = el('div', 'stage', sceneEl);
  const sc = { s, e, el: sceneEl, update: build(stage) };
  scenes.push(sc);
  return sc;
}
function sceneAlpha(sc, t) {
  let a = sc.s > 0 ? ease(prog(t, sc.s, .45)) : ease(prog(t, 0, .4));
  if (sc.e < DURATION) a *= 1 - ease(prog(t, sc.e - .4, .4));
  return a;
}

// Captions (verbatim from the storyboard); scene 2's line is the on-screen tagline, scene 11 has none.
const CAPTIONS = [
  [0.7, 4.75, 'Two Claude accounts. One folder. Logging out all day?'],
  [11.0, 19.6, 'Work and personal, open at the same time.'],
  [21.0, 27.6, 'Set up once. Every profile shares your plugins, skills and MCP servers.'],
  [29.0, 35.6, 'Four ways to sign in. Keys encrypted with Windows DPAPI.'],
  [37.0, 44.6, "See every account's limits. Switch automatically when one runs low."],
  [46.0, 52.6, 'One-click desktop shortcuts, in a terminal or VS Code.'],
  [53.9, 58.65, 'Pick up right where you left off.'],
  [60.0, 66.6, 'Ctrl+Alt+C: any project, the right account, from anywhere.'],
  [67.7, 72.65, 'Hit a limit mid-task? Move the conversation to another account.'],
];

// 1. Hook (0–5 s)
scene(0, 5, stage => {
  const term = Term(stage, { title: 'Windows PowerShell', color: '#d8ccc6', x: 360, y: 230, w: 1200, h: 360, font: 40 });
  term.line(P(0.3), T(0.6, 'claude /logout', 12))
    .line(P(2.15), T(2.4, 'claude /login', 12));
  return t => {
    term.render(t);
    const k = eout(prog(t, 0, .6));
    term.el.style.transform = `translateY(${(1 - k) * 30}px)`;
  };
});

// 2. Title (5–10 s)
scene(5, 10, stage => {
  const brand = el('div', 'brand abs', stage, `<span class="logo">${LOGO(190)}</span><h1>clauderoo</h1>`,
    { left: 0, right: 0, top: px(250) });
  const logo = brand.querySelector('.logo'), name = brand.querySelector('h1');
  const tag = el('div', 'tagline abs', stage,
    'Run <em>Claude Code</em> under several accounts on Windows, <em>side by side</em>.',
    { left: px(260), right: px(260), top: px(520) });
  return t => {
    const a = back(prog(t, 5.15, .6));
    logo.style.transform = `scale(${lerp(.4, 1, a)})`; logo.style.opacity = ease(prog(t, 5.15, .35));
    const b = eout(prog(t, 5.45, .55));
    name.style.opacity = b; name.style.transform = `translateX(${(1 - b) * -30}px)`;
    const c = eout(prog(t, 6.05, .55));
    tag.style.opacity = c; tag.style.transform = `translateY(${(1 - c) * 24}px)`;
  };
});

// 3. Side by side (10–20 s)
scene(10, 20, stage => {
  const out1 = 'Starting Claude as personal in C:\\src\\api. This can take a few seconds...';
  const out2 = 'Starting Claude as work in C:\\src\\api. This can take a few seconds...';
  const a = Term(stage, { title: 'Claude · personal', color: '#F0B8A2', x: 90, y: 170, w: 860, h: 440, font: 27 });
  const b = Term(stage, { title: 'Claude · work', color: '#8FC1F0', x: 970, y: 230, w: 860, h: 440, font: 27 });
  a.line(P(10.8), T(11.05, 'cr start personal')).line(O(12.75, out1));
  b.line(P(12.6), T(12.9, 'cr start work')).line(O(14.35, out2));
  return t => {
    const ka = eout(prog(t, 10.1, .6)), kb = eout(prog(t, 10.3, .6));
    a.el.style.transform = `translateX(${(1 - ka) * -260}px)`; a.el.style.opacity = ka;
    b.el.style.transform = `translateX(${(1 - kb) * 260}px)`; b.el.style.opacity = kb;
    a.render(t); b.render(t);
    // Both sessions alive: a soft glow in each profile's colour.
    const g1 = prog(t, 13.0, .6) * (0.6 + 0.4 * Math.sin(t * 2.4)), g2 = prog(t, 14.6, .6) * (0.6 + 0.4 * Math.sin(t * 2.4 + 1));
    a.el.style.boxShadow = `0 30px 70px #000000a0, 0 0 ${40 * g1}px rgba(240,184,162,${.35 * g1})`;
    b.el.style.boxShadow = `0 30px 70px #000000a0, 0 0 ${40 * g2}px rgba(143,193,240,${.35 * g2})`;
  };
});

// 4. Shared setup diagram (20–28 s)
scene(20, 28, stage => {
  const RES = [['plugins', '#E8916F'], ['skills', '#8FC1F0'], ['MCP servers', '#7fae6e'], ['CLAUDE.md', '#E0A526']];
  const svgNS = 'http://www.w3.org/2000/svg';
  const svg = document.createElementNS(svgNS, 'svg');
  svg.setAttribute('width', 1920); svg.setAttribute('height', 880);
  svg.style.position = 'absolute'; svg.style.left = 0; svg.style.top = 0;
  stage.appendChild(svg);

  const center = el('div', 'card', stage, `<div style="padding:34px 40px 0">
      <div style="display:flex;align-items:center;gap:18px">${LOGO(54)}<span style="font-size:44px;font-weight:700">home profile</span></div>
      <div class="mono" style="font-size:26px;color:#9a8e88;margin:8px 0 0 72px">~/.claude</div></div>`,
  { left: px(680), top: px(220), width: px(560), height: px(350) });
  const chips = RES.map(([n, c], i) => el('div', 'rchip', center, `<i style="background:${c}"></i>${n}`,
    { left: px(32 + (i % 2) * 256), top: px(160 + Math.floor(i / 2) * 86) }));

  const prof = (x, name, sub, colors) => {
    const c = el('div', 'card', stage, `<div style="display:flex;align-items:center;gap:20px;padding:30px 30px">
        ${LOGO(64, colors[0], colors[1], colors[2])}<div><div style="font-size:42px;font-weight:700;line-height:1.1">${name}</div>
        <div style="font-size:24px;color:#9a8e88">${sub}</div></div></div>`,
    { left: px(x), top: px(300), width: px(360), height: px(150) });
    const checks = RES.map(([n, col], i) => el('div', 'check', stage, `<b>✓</b><i style="background:${col}"></i>${n}`,
      { left: px(x + 40), top: px(490 + i * 46) }));
    return { c, checks };
  };
  const L = prof(80, 'personal', 'Claude login', ['#C8643F', '#F0B8A2', '#8F3F25']);
  const R = prof(1480, 'work', 'Google Vertex AI', ['#3B82C4', '#A9CBEB', '#24527C']);

  const paths = [];
  RES.forEach(([, col], i) => {
    const ys = 300 + i * 70, ye = 375 + i * 6;
    for (const side of [-1, 1]) {
      const x0 = side < 0 ? 680 : 1240, x1 = side < 0 ? 440 : 1480, mx = (x0 + x1) / 2;
      const p = document.createElementNS(svgNS, 'path');
      p.setAttribute('d', `M${x0},${ys} C${mx},${ys} ${mx},${ye} ${x1},${ye}`);
      p.setAttribute('fill', 'none'); p.setAttribute('stroke', col); p.setAttribute('stroke-width', 3);
      p.setAttribute('stroke-opacity', .55);
      svg.appendChild(p);
      const len = p.getTotalLength();
      p.style.strokeDasharray = len;
      const dots = [0, 1].map(() => {
        const d = document.createElementNS(svgNS, 'circle');
        d.setAttribute('r', 8); d.setAttribute('fill', col); svg.appendChild(d); return d;
      });
      paths.push({ p, len, dots, i });
    }
  });

  return t => {
    const kc = eout(prog(t, 20.15, .5));
    center.style.opacity = kc; center.style.transform = `scale(${lerp(.9, 1, kc)})`;
    chips.forEach((c, i) => { const k = back(prog(t, 20.6 + i * .22, .45)); c.style.opacity = clamp(k); c.style.transform = `scale(${lerp(.5, 1, k)})`; });
    [[L, 21.35, -1], [R, 21.55, 1]].forEach(([s, at, dir]) => {
      const k = eout(prog(t, at, .5));
      s.c.style.opacity = k; s.c.style.transform = `translateX(${dir * (1 - k) * 60}px)`;
      s.checks.forEach((c, i) => { const kk = eout(prog(t, 23.0 + i * .35, .4)); c.style.opacity = kk; c.style.transform = `translateY(${(1 - kk) * 12}px)`; });
    });
    for (const { p, len, dots, i } of paths) {
      const k = ease(prog(t, 21.8 + i * .12, .8));
      p.style.strokeDashoffset = len * (1 - k);
      dots.forEach((d, j) => {
        const on = prog(t, 22.6 + i * .12, .4);
        const ph = ((t - 22.6) * .55 + j / 2 + i * .13) % 1;
        const pt = p.getPointAtLength(len * ph);
        d.setAttribute('cx', pt.x); d.setAttribute('cy', pt.y);
        d.setAttribute('opacity', on * Math.sin(Math.PI * ph) * (t > 22.6 ? 1 : 0));
      });
    }
  };
});

// 5. Sign-in (28–36 s)
scene(28, 36, stage => {
  const shot = Shot(stage, 'profiles-window.png', 1354, 1007);
  const keys = [
    { t: 28, S: .70, F: [677, 503], P: [960, 450] },
    { t: 29.8, S: .76, F: [677, 503], P: [960, 450] },
    { t: 31.2, S: 1.25, F: [214, 225], P: [560, 440] },
    { t: 36, S: 1.3, F: [214, 225], P: [560, 440] },
  ];
  const rows = [[125, 'Claude login'], [193, 'Vertex AI'], [261, 'Claude token'], [329, 'API key']];
  const chips = rows.map(([, n]) => el('div', 'chip', stage, `<i></i>${n}`));
  const links = rows.map(() => el('div', 'link', stage));
  return t => {
    shot.cam(keys, t);
    shot.spot([22, 92, 407, 360], ease(prog(t, 30.6, .6)));
    rows.forEach(([y], i) => {
      const k = back(prog(t, 31.5 + i * .25, .45));
      const [x0, yy] = shot.map(408, y);
      const c = chips[i];
      c.style.left = px(x0 + 46); c.style.top = px(yy - 30);
      c.style.opacity = clamp(k * 2); c.style.transform = `translateX(${(1 - clamp(k)) * 30}px) scale(${lerp(.8, 1, k)})`;
      const l = links[i];
      l.style.left = px(x0 + 6); l.style.top = px(yy - 1.5); l.style.width = px(40 * clamp(k)); l.style.opacity = clamp(k);
    });
  };
});

// 6. Usage + auto-switch (36–45 s)
scene(36, 45, stage => {
  const tray = Shot(stage, 'tray-menu.png', 982, 466);
  const auto = Shot(stage, 'auto-switch.png', 580, 484);
  const keys = [
    { t: 36, S: .92, F: [491, 233], P: [960, 440] },
    { t: 37.2, S: 1.0, F: [491, 233], P: [960, 440] },
    { t: 38.6, S: 1.45, F: [310, 160], P: [800, 420] },
    { t: 40.0, S: 1.48, F: [310, 160], P: [800, 420] },
    { t: 40.9, S: .8, F: [491, 233], P: [620, 440] },
    { t: 45, S: .82, F: [491, 233], P: [620, 440] },
  ];
  return t => {
    tray.cam(keys, t);
    tray.spot([34, 101, 592, 135], ease(prog(t, 38.3, .5)) * (1 - ease(prog(t, 40.0, .6))));
    const k = eout(prog(t, 40.3, .75));
    auto.set(lerp(1.08, 1.12, prog(t, 40.3, 4.7)), [290, 242], [lerp(2350, 1420, k), 440], clamp(k * 1.5));
    auto.spot([16, 96, 474, 142], ease(prog(t, 41.7, .5)), .45);
  };
});

// 7. Shortcuts (45–53 s)
scene(45, 53, stage => {
  const shot = Shot(stage, 'shortcut-dialog.png', 670, 800);
  const ICONS = [['Code', '#3B82C4'], ['Rocket', '#D97757'], ['Leaf', '#2F9E5B'], ['Cat', '#9B59B6'],
    ['Coffee', '#8B5E3C'], ['Game', '#5865D9'], ['Book', '#1FA2A0'], ['Heart', '#D9577F']];
  const icons = ICONS.map(([n, c], i) => el('div', 'abs', stage, hybrid(c, PICS[n], 156),
    { left: px(1060 + (i % 4) * 196), top: px(220 + Math.floor(i / 4) * 230) }));
  const opens = [18, 148, 252, 202], grid = [18, 418, 518, 588];
  return t => {
    shot.set(lerp(.9, .94, ease(prog(t, 45, 8))), [335, 400], [560, 445]);
    const a = ease(prog(t, 45.8, .5)) * (1 - ease(prog(t, 51.2, .6)));
    shot.spot(rectLerp(opens, grid, prog(t, 47.1, .6)), a, .45);
    icons.forEach((ic, i) => {
      const k = back(prog(t, 47.4 + i * .3, .5));
      ic.style.opacity = clamp(prog(t, 47.4 + i * .3, .2));
      ic.style.transform = `scale(${Math.max(0, k)}) translateY(${Math.sin((t - 50) * 1.6 + i) * 3 * prog(t, 50, 1)}px)`;
    });
  };
});

// 8. Resume (53–59 s)
scene(53, 59, stage => {
  const term = Term(stage, { title: 'Claude · work', color: '#8FC1F0', x: 210, y: 190, w: 1500, h: 470, font: 31 });
  term.line(P(53.2), T(53.45, 'cr start work --previous ask', 16))
    .line(O(55.65, 'Last conversation here: 2 hours ago — "fix the login redirect bug"', 'hi'))
    .line(O(56.0, 'Resume it? [Y/n] ', 'hi'), T(56.75, 'Y', 10))
    .line(O(57.25, 'Starting Claude as work in C:\\src\\api. Resuming your conversation from 2 hours ago. This can take a few seconds...'));
  return t => {
    term.render(t);
    const k = eout(prog(t, 53, .5));
    term.el.style.transform = `translateY(${(1 - k) * 30}px)`;
  };
});

// 9. Launcher (59–67 s)
scene(59, 67, stage => {
  const keysEl = el('div', 'keys', stage);
  const caps = [['Ctrl', 230], ['Alt', 200], ['C', 170]].map(([n, w], i) => {
    if (i) el('div', 'plus', keysEl, '+');
    return el('div', 'key', keysEl, n, { width: px(w) });
  });
  const shot = Shot(stage, 'launcher.png', 964, 677);
  const company = [278, 108, 943, 176], api = [278, 244, 943, 312];
  return t => {
    const kin = back(prog(t, 59.15, .55));
    const up = ease(prog(t, 61.0, .65));
    const sc = lerp(.6, 1, kin) * lerp(1, .5, up);
    keysEl.style.opacity = clamp(prog(t, 59.15, .3));
    keysEl.style.transform = `translate(-50%, ${lerp(380, 112, up) - 75}px) scale(${sc})`;
    caps.forEach((c, i) => {
      const down = prog(t, 59.85 + i * .22, .08) * (1 - prog(t, 60.85, .1));
      c.style.transform = `translateY(${down * 10}px)`;
      c.style.boxShadow = `0 ${lerp(12, 2, down)}px 0 #120d0c, 0 ${lerp(22, 6, down)}px 34px #000a` +
        (down > 0 ? `, 0 0 ${30 * down}px rgba(232,145,111,${.5 * down})` : '');
      c.style.borderColor = down > .5 ? '#E8916F' : '#ffffff22';
      c.style.color = down > .5 ? '#ffd2bf' : '#f4ece8';
    });
    const k = eout(prog(t, 61.25, .6));
    shot.set(lerp(.72, .9, k) + .03 * prog(t, 61.85, 5.15), [482, 338], [960, 520], k);
    const a = ease(prog(t, 62.3, .45));
    shot.spot(rectLerp(company, api, prog(t, 63.4, .55)), a, .4);
  };
});

// 10. Move a conversation (67–73 s)
scene(67, 73, stage => {
  const shot = Shot(stage, 'conversations.png', 1294, 767);
  const keys = [
    { t: 67, S: .78, F: [647, 383], P: [960, 450] },
    { t: 68.7, S: .82, F: [647, 383], P: [960, 450] },
    { t: 70.1, S: 1.15, F: [450, 500], P: [800, 470] },
    { t: 73, S: 1.18, F: [450, 500], P: [800, 470] },
  ];
  const row = [22, 142, 1272, 171], cont = [18, 704, 548, 748];
  return t => {
    shot.cam(keys, t);
    shot.spot(rectLerp(row, cont, prog(t, 68.9, 1.2)), ease(prog(t, 67.9, .45)), .45);
  };
});

// 11. End card (73–80 s)
scene(73, 80, stage => {
  const brand = el('div', 'brand abs', stage, `<span class="logo">${LOGO(150)}</span><h1 style="font-size:124px">clauderoo</h1>`,
    { left: 0, right: 0, top: px(210) });
  const l1 = el('div', 'abs', stage, 'Free · open source · MIT · Windows 10/11',
    { left: 0, right: 0, top: px(450), textAlign: 'center', fontSize: px(46), fontWeight: 600, color: '#e8ddd8' });
  const l2 = el('div', 'abs mono accent', stage, 'github.com/DynamicsNinja/clauderoo',
    { left: 0, right: 0, top: px(540), textAlign: 'center', fontSize: px(42) });
  const l3 = el('div', 'abs', stage,
    `<span style="color:#b9ada7">Set up in a minute:</span> <span class="cmdchip">clauderoo install</span> <span class="accent">→</span> ` +
    `<span class="cmdchip">cr init</span> <span class="accent">→</span> <span class="cmdchip">cr add work</span>`,
    { left: 0, right: 0, top: px(650), display: 'flex', justifyContent: 'center', alignItems: 'center', gap: '22px', fontSize: px(36) });
  return t => {
    const k = back(prog(t, 73.1, .6));
    brand.style.opacity = clamp(prog(t, 73.1, .35)); brand.style.transform = `scale(${lerp(.85, 1, k)})`;
    [[l1, 73.7], [l2, 74.2], [l3, 74.8]].forEach(([e, at]) => {
      const kk = eout(prog(t, at, .5)); e.style.opacity = kk; e.style.transform = `translateY(${(1 - kk) * 20}px)`;
    });
  };
});

// ---------- frame ----------
let lastCap = null;
function renderAt(t) {
  t = clamp(t, 0, DURATION);
  gridEl.style.backgroundPosition = `${-t * 5}px ${-t * 2.5}px`;
  for (const sc of scenes) {
    const a = (t >= sc.s && t <= sc.e) ? sceneAlpha(sc, t) : 0;
    if (a <= 0) { sc.el.style.display = 'none'; continue; }
    sc.el.style.display = 'block';
    sc.el.style.opacity = a;
    sc.update(t);
  }
  const c = CAPTIONS.find(([a, b]) => t >= a && t <= b);
  if (c) {
    if (lastCap !== c[2]) { capEl.textContent = c[2]; lastCap = c[2]; }
    const a = window_(t, c[0], c[1], .35);
    capEl.style.display = 'block';
    capEl.style.opacity = a;
    capEl.style.transform = `translateY(${(1 - ease(prog(t, c[0], .45))) * 18}px)`;
  } else capEl.style.display = 'none';
  return true;
}
window.renderAt = renderAt;
window.DURATION = DURATION;
window.SCENES = scenes.map(s => s.s);

// ---------- play mode (no ?render): plays in real time, scaled to the window, with a control bar ----------
if (!new URLSearchParams(location.search).has('render')) {
  const bar = document.createElement('div');
  bar.id = 'controls';
  bar.innerHTML = `<button id="pp">Pause</button><input id="scrub" type="range" min="0" max="${DURATION}" step="0.01" value="0">` +
    `<span class="time" id="tm"></span>` + scenes.map((s, i) => `<button data-s="${s.s}">${i + 1}</button>`).join('');
  document.body.appendChild(bar);
  const scrub = bar.querySelector('#scrub'), tm = bar.querySelector('#tm'), pp = bar.querySelector('#pp');
  const hashT = parseFloat((location.hash.match(/t=([\d.]+)/) || [])[1]);
  let playing = isNaN(hashT), pos = isNaN(hashT) ? 0 : hashT, lastNow = null;
  const fit = () => {
    const s = Math.min(innerWidth / 1920, (innerHeight - 44) / 1080);
    frame.style.transform = `translate(${(innerWidth - 1920 * s) / 2}px, ${(innerHeight - 44 - 1080 * s) / 2}px) scale(${s})`;
  };
  addEventListener('resize', fit); fit();
  const show = () => { renderAt(pos); scrub.value = pos; tm.textContent = `${pos.toFixed(1)} / ${DURATION}s`; pp.textContent = playing ? 'Pause' : 'Play'; };
  pp.onclick = () => { playing = !playing; lastNow = null; show(); };
  scrub.oninput = () => { pos = +scrub.value; show(); };
  bar.querySelectorAll('[data-s]').forEach(b => b.onclick = () => { pos = +b.dataset.s; lastNow = null; show(); });
  addEventListener('keydown', e => { if (e.code === 'Space') { pp.click(); e.preventDefault(); } });
  const tick = now => {
    if (playing) { if (lastNow != null) pos += (now - lastNow) / 1000; if (pos >= DURATION) pos = 0; }
    lastNow = now;
    show();
    requestAnimationFrame(tick);
  };
  requestAnimationFrame(tick);
}
