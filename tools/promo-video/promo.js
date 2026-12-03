'use strict';
// The clauderoo promo timeline. Every scene positions itself from the time t alone (seconds), so
// renderAt(t) always draws the same frame. The UI scenes are built from the app's real state frames (frames/,
// made by tools/Screenshots --promo), with a cursor, key caps and a camera drawn on top (~94 s, 14 scenes).

const DURATION = 94.5;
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

// A code editor opened on a folder, with Claude running in its terminal panel (what Open in VS Code does).
function Ide(parent, { folder, profile, color, x, y, w, h, font }) {
  const e = el('div', 'ide', parent, null, { left: px(x), top: px(y), width: px(w), height: px(h) });
  const L = (n, html) => `<span class="n">${n}</span>${html}`;
  const code = [
    L(1, '<span class="k">import</span> { createServer } <span class="k">from</span> <span class="s">"node:http"</span>;'),
    L(2, ''),
    L(3, '<span class="c">// The API the company app talks to.</span>'),
    L(4, '<span class="k">const</span> port = Number(process.env.PORT ?? <span class="s">8080</span>);'),
    L(5, ''),
    L(6, '<span class="f">createServer</span>((req, res) => {'),
    L(7, '  res.<span class="f">writeHead</span>(<span class="s">200</span>, { <span class="s">"content-type"</span>: <span class="s">"application/json"</span> });'),
    L(8, '  res.<span class="f">end</span>(JSON.<span class="f">stringify</span>({ ok: <span class="k">true</span> }));'),
    L(9, '}).<span class="f">listen</span>(port);'),
  ].join('\n');
  e.innerHTML =
    `<div class="tb">${esc(folder)} — Visual Studio Code<i><u>—</u><u>☐</u><u>✕</u></i></div>` +
    `<div class="main"><div class="act"><b class="on"></b><b></b><b></b><b></b></div>` +
    `<div class="side"><h6>EXPLORER</h6><div class="root">⌄ ${esc(folder.toUpperCase())}</div>` +
    `<div>› node_modules</div><div>› src</div><div class="sel">server.js</div><div>package.json</div><div>README.md</div></div>` +
    `<div class="ed"><div class="tabs"><span>server.js</span></div><div class="code">${code}</div>` +
    `<div class="panel"><div class="ph"><span>PROBLEMS</span><span>OUTPUT</span><span class="on">TERMINAL</span>` +
    `<em>Claude · ${esc(profile)}</em></div><div class="tslot"></div></div></div></div>`;
  const panel = e.querySelector('.panel');
  const t = Term(panel.querySelector('.tslot'), { title: '', color, x: 0, y: 0, w: 0, h: 0, font });
  Object.assign(t.el.style, { position: 'static', width: 'auto', height: 'auto', background: 'none', border: '0',
    borderRadius: '0', boxShadow: 'none' });
  t.el.querySelector('.bar').remove();
  return { el: e, line(...a) { t.line(...a); return this; }, render: tt => t.render(tt) };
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

// ---------- the app's own state frames (tools/Screenshots --promo) ----------
// frames/frames.json lists every frame per theme: its PNG, its size in DIP, and the anchor rectangles of its controls
// ([x, y, w, h] in DIP from the window's top left). Windows are drawn from these frames; the cursor aims at the anchors.
const FRAMES_DIR = 'frames/';
const FR = (() => {
  try {
    const x = new XMLHttpRequest();
    x.open('GET', FRAMES_DIR + 'frames.json', false);
    x.send();
    if (x.status === 0 || x.status === 200) return JSON.parse(x.responseText).frames;
  } catch { }
  capEl.textContent = 'No frames: run  dotnet run --project tools/Screenshots -- --promo tools/promo-video/frames  and open this page over http (see README).';
  capEl.style.fontSize = '30px';
  throw new Error('frames/frames.json could not be loaded');
})();
// 'name:theme' -> manifest entry
function frameOf(key) {
  const [n, th] = key.split(':');
  const f = FR[n] && (FR[n][th] || FR[n].any);
  if (!f) throw new Error('missing frame ' + key);
  return f;
}

// Camera over a scene's world: S is the zoom, world point F lands on screen point P.
// bounds [w, h]: keep the view inside the world (the desktop scenes), so a zoom never shows past its edges.
function World(parent, bounds) {
  const w = el('div', 'world', parent);
  return {
    el: w,
    cam(keys, t) {
      const c = camAt(keys.map(k => ({ t: k.t, S: k.S, F: k.F, P: k.P || [960, 440] })), t);
      let x = c.P[0] - c.F[0] * c.S, y = c.P[1] - c.F[1] * c.S;
      if (bounds) { x = clamp(x, bounds[0] * (1 - c.S), 0); y = clamp(y, bounds[1] * (1 - c.S), 0); }
      w.style.transform = `translate(${x}px,${y}px) scale(${c.S})`;
    },
  };
}

// A window (or flyout, or dialog) drawn from state frames, at world (x, y), k world pixels per DIP. Every frame is a
// layer; show() cross-fades between them along a sequence of [time, key, fade].
function Win(parent, keys, x, y, k, cls = '') {
  const e = el('div', 'win ' + cls, parent);
  const L = {};
  for (const key of keys) {
    const f = frameOf(key);
    const img = el('img', null, e, null, { width: px(f.width), height: px(f.height) });
    img.src = FRAMES_DIR + f.file; img.alt = '';
    L[key] = { img, f };
  }
  let cur = keys[0];
  const w = {
    el: e, x, y, k, L,
    rect(key, name) {
      if (Array.isArray(name)) return name;
      const r = frameOf(key).anchors[name];
      if (!r) throw new Error(`no anchor "${name}" in ${key}`);
      return r;
    },
    // World point inside an anchor (fx, fy: 0..1 across it).
    at(key, name, fx = .5, fy = .5) {
      const r = w.rect(key, name);
      return [w.x + (r[0] + r[2] * fx) * w.k, w.y + (r[1] + r[3] * fy) * w.k];
    },
    // Appear / leave: s scales about the centre, dy shifts in DIP.
    pose(a = 1, s = 1, dy = 0) {
      const f = L[cur].f;
      e.style.transform = `translate(${w.x + f.width * w.k * (1 - s) / 2}px,${w.y + (dy + f.height * (1 - s) / 2) * w.k}px) scale(${w.k * s})`;
      e.style.opacity = a;
    },
    // An entry with an origin [x, y] (DIP) reveals the new frame in a soft circle growing from that point instead.
    show(t, seq) {
      let i = 0;
      while (i + 1 < seq.length && t >= seq[i + 1][0]) i++;
      const [t1, k1, d1 = .2, o] = seq[i];
      const prev = i > 0 ? seq[i - 1][1] : null;
      const a = prev && prev !== k1 ? ease(prog(t, t1, d1)) : 1;
      for (const key in L) {
        const s = L[key].img.style;
        s.webkitMaskImage = 'none';
        if (key === k1) {
          s.zIndex = 2;
          if (o && a < 1) {
            const f = L[key].f, R = Math.hypot(Math.max(o[0], f.width - o[0]), Math.max(o[1], f.height - o[1])) + 36, r = a * R;
            s.opacity = 1;
            s.webkitMaskImage = `radial-gradient(circle at ${o[0]}px ${o[1]}px, #000 ${Math.max(0, r - 36)}px, transparent ${r}px)`;
          } else s.opacity = a;
        }
        else if (key === prev && a < 1) { s.opacity = 1; s.zIndex = 1; }
        else s.opacity = 0;
      }
      const f1 = L[k1].f, f0 = prev ? L[prev].f : f1;
      e.style.width = px(lerp(f0.width, f1.width, a));
      e.style.height = px(lerp(f0.height, f1.height, a));
      cur = k1;
      return k1;
    },
    // A plain overlay (hover tint, ring) over a DIP rectangle.
    box(rect, style) {
      return el('div', 'ov', e, null, Object.assign({ left: px(rect[0]), top: px(rect[1]), width: px(rect[2]), height: px(rect[3]) }, style));
    },
    // A piece of another frame laid over this one (used for keystrokes that have no frame of their own).
    patch(key, rect) {
      const f = frameOf(key);
      const p = el('div', 'ov', e, null, { left: px(rect[0]), top: px(rect[1]), width: px(rect[2]), height: px(rect[3]), overflow: 'hidden' });
      const img = el('img', null, p, null, { position: 'absolute', left: px(-rect[0]), top: px(-rect[1]), width: px(f.width), height: px(f.height), maxWidth: 'none' });
      img.src = FRAMES_DIR + f.file; img.alt = '';
      return p;
    },
  };
  w.pose();
  return w;
}
const HOVER_LIGHT = { background: 'rgba(0,0,0,.045)', borderRadius: '4px' };
const HOVER_DARK = { background: 'rgba(255,255,255,.065)', borderRadius: '4px' };
const HOVER_ACCENT = { background: 'rgba(255,255,255,.16)', borderRadius: '4px' };
// Hover tint on from `on` until just after the click at `off`.
const hov = (t, on, off) => clamp(prog(t, on, .1)) * (1 - prog(t, off + .2, .15));

// The mouse pointer: a Windows arrow on eased, slightly curved paths, with a press and a ripple per click.
const ARROW = `<svg viewBox="0 0 13 20" width="22" height="34"><path d="M1 1 L1 16.4 L4.7 13 L7.2 18.7 L9.6 17.7 L7.1 12.1 L12 12.1 Z"
  fill="#fff" stroke="#111" stroke-width=".9" stroke-linejoin="round"/></svg>`;
function Cursor(parent, start, moves, clicks, vis) {
  const ripples = clicks.map(() => el('div', 'ripple', parent));
  const c = el('div', 'cursor', parent, ARROW);
  const posAt = t => {
    let p = start;
    for (const [at, dur, to] of moves) {
      if (t <= at) break;
      const k = ease((t - at) / dur);
      if (k >= 1) { p = to; continue; }
      const dx = to[0] - p[0], dy = to[1] - p[1], arc = Math.sin(Math.PI * k) * .07;
      return [p[0] + dx * k - dy * arc, p[1] + dy * k + dx * arc];
    }
    return p;
  };
  return {
    pos: posAt,
    update(t) {
      const [x, y] = posAt(t);
      let press = 0;
      for (const ct of clicks) press = Math.max(press, prog(t, ct - .06, .06) * (1 - prog(t, ct + .08, .1)));
      c.style.transform = `translate(${x - 1.7}px,${y - 1.7}px) scale(${1 - .12 * press})`;
      c.style.opacity = window_(t, vis[0], vis[1], .3);
      clicks.forEach((ct, i) => {
        const r = ripples[i], k = prog(t, ct, .5);
        if (t < ct || k >= 1) { r.style.opacity = 0; return; }
        const [rx, ry] = posAt(ct), d = lerp(8, 58, eout(k));
        Object.assign(r.style, { left: px(rx - d / 2), top: px(ry - d / 2), width: px(d), height: px(d), opacity: (1 - k) * .9 });
      });
    },
  };
}

// Key caps for a shortcut, in screen space: pop in, press in turn, release, fade.
function Keys(parent, names, { x = 960, y = 400, at, press, release, out }) {
  const box = el('div', 'kc', parent, null, { left: px(x), top: px(y) });
  const caps = names.map((n, i) => {
    if (i) el('div', 'plus', box, '+');
    return el('div', 'key', box, n);
  });
  return t => {
    const kin = back(prog(t, at, .45)), ko = ease(prog(t, out, .35));
    box.style.opacity = clamp(prog(t, at, .2)) * (1 - ko);
    box.style.transform = `translate(-50%,-50%) scale(${lerp(.7, 1, kin) * lerp(1, .92, ko)}) translateY(${-14 * ko}px)`;
    caps.forEach((c, i) => {
      const down = prog(t, press + i * .12, .07) * (1 - prog(t, release, .1));
      c.style.transform = `translateY(${down * 7}px)`;
      c.style.boxShadow = `0 ${lerp(9, 2, down)}px 0 #120d0c, 0 ${lerp(18, 6, down)}px 30px #000b` +
        (down > 0 ? `, 0 0 ${26 * down}px rgba(232,145,111,${.5 * down})` : '');
      c.style.borderColor = down > .5 ? '#E8916F' : '#ffffff22';
      c.style.color = down > .5 ? '#ffd2bf' : '#f4ece8';
    });
  };
}

// A Windows 11 style desktop at 125 % scaling, 1920x880 so it ends above the caption: wallpaper, a few icons, and the
// taskbar with clauderoo in the tray.
const D = 1.25;
const GLYPH = {
  folder: `<svg viewBox="0 0 32 32" width="100%" height="100%"><path d="M3 8a2 2 0 0 1 2-2h7l3 3h12a2 2 0 0 1 2 2v13a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z" fill="#E8B23A"/><path d="M3 12h26v12a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z" fill="#F6C94E"/></svg>`,
  doc: `<svg viewBox="0 0 32 32" width="100%" height="100%"><path d="M8 3h11l6 6v19a1 1 0 0 1-1 1H8a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1z" fill="#f4f4f4"/><path d="M19 3v6h6" fill="#d4d4d4"/><path d="M11 15h10M11 19h10M11 23h7" stroke="#8aa0b8" stroke-width="1.6"/></svg>`,
  start: `<svg viewBox="0 0 24 24" width="26" height="26"><rect x="3" y="3" width="8.4" height="8.4" rx="1.6" fill="#62B3F4"/><rect x="12.6" y="3" width="8.4" height="8.4" rx="1.6" fill="#62B3F4"/><rect x="3" y="12.6" width="8.4" height="8.4" rx="1.6" fill="#3C8EDB"/><rect x="12.6" y="12.6" width="8.4" height="8.4" rx="1.6" fill="#3C8EDB"/></svg>`,
  search: `<svg viewBox="0 0 24 24" width="24" height="24"><circle cx="10.5" cy="10.5" r="6" fill="none" stroke="#e8e8e8" stroke-width="2"/><path d="M15 15l5 5" stroke="#e8e8e8" stroke-width="2" stroke-linecap="round"/></svg>`,
  term: `<svg viewBox="0 0 24 24" width="28" height="28"><rect x="2" y="4" width="20" height="16" rx="3" fill="#2b2b2f" stroke="#5a5a62"/><path d="M6 9l3 3-3 3M11 15h6" stroke="#e8e8e8" stroke-width="1.7" fill="none" stroke-linecap="round"/></svg>`,
  code: `<svg viewBox="0 0 24 24" width="28" height="28"><rect x="2" y="2" width="20" height="20" rx="5" fill="#2d7fd3"/><path d="M9.5 8l-4 4 4 4M14.5 8l4 4-4 4" stroke="#fff" stroke-width="1.9" fill="none" stroke-linecap="round" stroke-linejoin="round"/></svg>`,
  wifi: `<svg viewBox="0 0 24 24" width="22" height="22"><path d="M3 9.5a13 13 0 0 1 18 0M6 13a8.5 8.5 0 0 1 12 0M9 16.4a4 4 0 0 1 6 0" stroke="#eee" stroke-width="1.7" fill="none" stroke-linecap="round"/><circle cx="12" cy="19.4" r="1.3" fill="#eee"/></svg>`,
  vol: `<svg viewBox="0 0 24 24" width="22" height="22"><path d="M4 9.5h3.5L12 5.5v13l-4.5-4H4z" fill="none" stroke="#eee" stroke-width="1.6" stroke-linejoin="round"/><path d="M15.5 9a4 4 0 0 1 0 6M18 6.5a7.5 7.5 0 0 1 0 11" stroke="#eee" stroke-width="1.6" fill="none" stroke-linecap="round"/></svg>`,
  chev: `<svg viewBox="0 0 24 24" width="18" height="18"><path d="M7 14.5l5-5 5 5" stroke="#eee" stroke-width="1.7" fill="none" stroke-linecap="round" stroke-linejoin="round"/></svg>`,
};
function Desktop(parent, icons = []) {
  const d = el('div', 'desk', parent);
  el('div', 'bloom', d, null, { left: '980px', top: '-260px', width: '1300px', height: '900px', background: 'radial-gradient(closest-side, #E8916F66, transparent)' });
  el('div', 'bloom', d, null, { left: '-300px', top: '420px', width: '1200px', height: '900px', background: 'radial-gradient(closest-side, #4F7FC255, transparent)' });
  el('div', 'bloom', d, null, { left: '560px', top: '260px', width: '900px', height: '600px', background: 'radial-gradient(closest-side, #8F3F2540, transparent)' });
  icons.forEach(([g, name], i) => el('div', 'dicon', d, `<div class="dimg">${GLYPH[g]}</div><div>${name}</div>`, { left: '34px', top: px(30 + i * 150) }));
  const bar = el('div', 'taskbar', d);
  const mid = el('div', 'tb-mid', bar);
  for (const g of ['start', 'search', 'folder', 'term', 'code']) el('div', 'tb-ic', mid, g === 'folder' ? `<div style="width:30px;height:30px">${GLYPH.folder}</div>` : GLYPH[g]);
  el('div', 'tb-ic', mid, LOGO(30));
  mid.lastChild.style.borderBottom = '3px solid #E8916F'; mid.lastChild.style.boxSizing = 'border-box';
  const tray = el('div', 'tb-tray', bar);
  el('div', 'tb-ti', tray, GLYPH.chev);
  const me = el('div', 'tb-ti', tray, LOGO(24));
  el('div', 'tb-ti', tray, GLYPH.wifi);
  el('div', 'tb-ti', tray, GLYPH.vol);
  el('div', 'tb-clock', tray, '14:25<br>03/12/2026');
  // The tray icon's centre in world coordinates (the taskbar is 60 px tall at the bottom of the 1920x880 desktop).
  return { el: d, me, tray: [1704, 850] };
}

// ---------- scenes ----------
const scenes = [];
// opts.full: the scene uses the whole frame (the desktop scenes); otherwise its stage stops above the caption.
function scene(s, e, build, opts = {}) {
  const sceneEl = el('div', 'scene');
  const stage = el('div', opts.full ? 'stage full' : 'stage', sceneEl);
  const sc = { s, e, el: sceneEl, update: build(stage) };
  scenes.push(sc);
  return sc;
}
function sceneAlpha(sc, t) {
  let a = sc.s > 0 ? ease(prog(t, sc.s, .45)) : ease(prog(t, 0, .4));
  if (sc.e < DURATION) a *= 1 - ease(prog(t, sc.e - .4, .4));
  return a;
}

// Captions; scene 2's line is the on-screen tagline, the end card has none.
const CAPTIONS = [
  [0.7, 4.75, 'Two Claude accounts. One folder. Logging out all day?'],
  [11.0, 19.6, 'Work and personal, open at the same time.'],
  [21.0, 27.6, 'Set up once. Every profile shares your plugins, skills and MCP servers.'],
  [28.7, 34.6, 'Every account is one click away in the tray.'],
  [35.6, 42.1, 'Every profile keeps its own sign-in, usage and folders.'],
  [43.0, 48.1, 'A fresh look for Windows 11, in light or dark.'],
  [49.0, 53.6, 'Ctrl+K: start, switch or open anything.'],
  [54.6, 60.1, "See every account's limits. Switch automatically when one runs low."],
  [61.0, 66.1, 'Ctrl+Alt+C: any project, the right account, from anywhere.'],
  [67.0, 75.6, 'One-click desktop shortcuts, with an icon of your own.'],
  [76.9, 81.65, 'Pick up right where you left off.'],
  [82.7, 87.1, 'Hit a limit mid-task? Move the conversation to another account.'],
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

// 5. The tray (28–35 s): click the tray icon, the flyout rises, hover work, click its ▶, a terminal opens.
scene(28, 35, stage => {
  const world = World(stage, [1920, 880]);
  const desk = Desktop(world.el, [['folder', 'Projects'], ['doc', 'Notes']]);
  const trayHover = el('div', 'ov', desk.me, null, { inset: '0', background: 'rgba(255,255,255,.1)', borderRadius: '6px' });
  const fx = 1920 - (12 + 396) * D, fy = 820 - 12 * D - 383.33 * D;
  const fly = Win(world.el, ['tray-flyout:light'], fx, fy, D, 'flyout');
  const K = 'tray-flyout:light';
  const tile = fly.box([12.5, 157.5, 371, 52.5], Object.assign({}, HOVER_LIGHT, { borderRadius: '7px' }));
  const playR = fly.rect(K, 'Start work');
  const play = fly.box(playR, HOVER_ACCENT);
  const term = Term(world.el, { title: 'Claude · work', color: '#8FC1F0', x: 330, y: 150, w: 1160, h: 380, font: 28 });
  term.line(O(32.75, 'Starting Claude as work in C:\\Users\\you. This can take a few seconds...'))
    .line(O(33.5, ' '))
    .line(O(33.6, '✻ Welcome to Claude Code!', 'hi'))
    .line(O(33.9, '  Google Vertex AI · my-gcp-project · europe-west1'));
  const cur = Cursor(world.el, [1250, 760], [
    [28.3, .95, [desk.tray[0] + 2, desk.tray[1] - 2]],
    [30.15, .7, fly.at(K, [200, 183, 0, 0])],
    [31.05, .45, fly.at(K, 'Start work', .48, .55)],
  ], [29.55, 31.85], [28.15, 34.6]);
  const keys = [
    { t: 28, S: 1, F: [960, 440] },
    { t: 29.6, S: 1, F: [960, 440] },
    { t: 30.6, S: 1.3, F: [1920, 880], P: [1920, 880] },
    { t: 32.15, S: 1.3, F: [1920, 880], P: [1920, 880] },
    { t: 33.1, S: 1, F: [960, 440] },
  ];
  return t => {
    world.cam(keys, t);
    trayHover.style.opacity = hov(t, 29.25, 29.55);
    fly.show(t, [[0, K]]);
    const up = eout(prog(t, 29.62, .32)), down = ease(prog(t, 32.0, .22));
    fly.pose(clamp(up * 1.4) * (1 - down), 1, (1 - up) * 26 + down * 14);
    tile.style.opacity = hov(t, 30.85, 31.85);
    play.style.opacity = hov(t, 31.5, 31.85);
    const kt = eout(prog(t, 32.3, .45));
    term.el.style.opacity = kt; term.el.style.transform = `translateY(${(1 - kt) * 24}px) scale(${lerp(.97, 1, kt)})`;
    term.render(t);
    cur.update(t);
  };
}, { full: true });

// The main window's place in the world for the window scenes: 1.2 world pixels per DIP, centred above the caption.
const MW = [384, 46, 1.2];

// 6. The main window (35–42.5 s): pick work in the sidebar, open its Folders tab, hover the folder, Open in VS Code.
scene(35, 42.5, stage => {
  const world = World(stage);
  const A = 'main-account:light', Wk = 'main-work:light', FH = 'main-folders-hover:light', CH = 'main-folders-code-hover:light';
  const win = Win(world.el, [A, Wk, FH, CH], ...MW);
  const workRow = win.rect(A, 'work — Google Vertex AI · my-gcp-project');
  const rowHover = win.box(workRow, HOVER_LIGHT);
  const TAB = [322, 122, 78, 36];   // the "Folders (1)" tab (not in the manifest)
  const tabHover = win.box(TAB, HOVER_LIGHT);
  const code = win.rect(CH, 'Open in VS Code');
  const unhover = win.patch(FH, [code[0] - 2, code[1] - 2, code[2] + 4, code[3] + 4]);
  const term = Ide(world.el, { folder: 'company', profile: 'work', color: '#8FC1F0', x: 300, y: 70, w: 1320, h: 760, font: 21 });
  term.line(O(40.6, 'Starting Claude as work in C:\\src\\company. This can take a few seconds...'))
    .line(O(41.1, ' '))
    .line(O(41.2, '✻ Welcome to Claude Code!', 'hi'));
  const cur = Cursor(world.el, [1480, 700], [
    [35.35, .85, win.at(A, workRow, .45, .55)],
    [36.85, .6, win.at(Wk, TAB, .5, .6)],
    [37.85, .55, win.at(FH, 'C:\\src\\company, work', .3, .55)],
    [38.95, .75, win.at(CH, 'Open in VS Code', .55, .55)],
  ], [36.45, 37.6, 38.6, 40.0], [35.1, 42.1]);
  const F = win.at(A, [596, 330, 0, 0]);
  const keys = [
    { t: 35, S: 1, F: [960, 440] },
    { t: 38.4, S: 1, F: [960, 440] },
    { t: 39.4, S: 1.3, F },
    { t: 40.4, S: 1.3, F },
    { t: 41.4, S: 1, F: [960, 440] },
  ];
  return t => {
    world.cam(keys, t);
    const k = eout(prog(t, 35, .5));
    win.pose(1, lerp(.98, 1, k));
    win.show(t, [[0, A], [36.5, Wk], [37.65, FH], [38.65, CH]]);
    rowHover.style.opacity = hov(t, 36.2, 36.45) * (t < 36.7 ? 1 : 0);
    tabHover.style.opacity = hov(t, 37.45, 37.6) * (t < 37.85 ? 1 : 0);
    unhover.style.opacity = t < 38.65 ? 0 : 1 - prog(t, 39.6, .1);
    const kt = eout(prog(t, 40.2, .45));
    term.el.style.opacity = kt; term.el.style.transform = `translateY(${(1 - kt) * 30}px) scale(${lerp(.96, 1, kt)})`;
    term.render(t);
    cur.update(t);
  };
});

// 7. NEW: the theme (42.5–48.5 s): Settings › Theme › Dark, and the whole window turns dark under the cursor.
scene(42.5, 48.5, stage => {
  const world = World(stage);
  const A = 'main-account:light', SL = 'main-settings:light', SD = 'main-settings:dark';
  const win = Win(world.el, [A, SL, SD], ...MW);
  const set = win.rect(A, 'Settings');
  const setHover = win.box(set, HOVER_LIGHT);
  const dark = win.rect(SL, 'Dark');
  const darkHover = win.box(dark, HOVER_LIGHT);
  const cur = Cursor(world.el, [1200, 640], [
    [42.75, .85, win.at(A, set, .4, .55)],
    [44.45, .9, win.at(SL, dark, .5, .6)],
  ], [43.95, 45.75], [42.6, 48.1]);
  const F = win.at(SL, [600, 215, 0, 0]);
  const keys = [
    { t: 42.5, S: 1, F: [960, 440] },
    { t: 44.2, S: 1, F: [960, 440] },
    { t: 45.25, S: 1.5, F, P: [960, 400] },
    { t: 46.1, S: 1.5, F, P: [960, 400] },
    { t: 47.3, S: 1, F: [960, 440] },
  ];
  return t => {
    world.cam(keys, t);
    win.pose(1, lerp(.98, 1, eout(prog(t, 42.5, .5))));
    win.show(t, [[0, A], [43.95, SL], [45.8, SD, 1.1, [dark[0] + dark[2] / 2, dark[1] + dark[3] / 2]]]);
    setHover.style.opacity = hov(t, 43.7, 43.95) * (t < 44.15 ? 1 : 0);
    darkHover.style.opacity = hov(t, 45.35, 45.6);
    cur.update(t);
  };
});

// 8. NEW: Ctrl+K (48.5–54 s): the bar opens over the window, type "work", the results narrow.
scene(48.5, 54, stage => {
  const world = World(stage);
  const A = 'main-account:dark', C0 = 'main-cmdk:dark', C1 = 'main-cmdk-w:dark', C4 = 'main-cmdk-work:dark';
  const win = Win(world.el, [A, C0, C1, C4], ...MW);
  // "wo" and "wor" have no frames: lay the matching slice of the "work" frame's text over the "w" frame.
  const c1 = win.rect(C1, 'caret')[0], cy = win.rect(C1, 'caret')[1];
  const ends = [c1 + 8.0, c1 + 12.9];
  const pw = ends.map(x => win.patch(C4, [c1 - .4, cy - 3, x - c1 + .4, 25]));
  const caret = win.box([0, cy, 1, 18.6], { background: '#e8e8e8' });
  const TK = [50.75, 50.95, 51.12, 51.32];
  const capsUp = Keys(stage, ['Ctrl', 'K'], { x: 960, y: 690, at: 48.95, press: 49.3, release: 49.6, out: 49.75 });
  const F = win.at(C0, [480, 215, 0, 0]);
  const keys = [
    { t: 48.5, S: 1, F: [960, 440] },
    { t: 49.7, S: 1, F: [960, 440] },
    { t: 50.6, S: 1.4, F, P: [960, 430] },
    { t: 52.7, S: 1.4, F, P: [960, 430] },
    { t: 53.7, S: 1.05, F: [960, 440] },
  ];
  return t => {
    world.cam(keys, t);
    win.pose(1, lerp(.98, 1, eout(prog(t, 48.5, .5))));
    win.show(t, [[0, A], [49.5, C0, .18], [TK[0], C1, .06], [TK[3], C4, .06]]);
    const n = TK.filter(x => t >= x).length;
    pw[0].style.opacity = n === 2 ? 1 : 0;
    pw[1].style.opacity = n === 3 ? 1 : 0;
    caret.style.opacity = n === 2 || n === 3 ? 1 : 0;
    caret.style.left = px(ends[Math.min(1, Math.max(0, n - 2))]);
    capsUp(t);
  };
});

// 9. Usage + auto-switch (54–60.5 s): personal's 5-hour use climbs to 90 %, the default moves to work.
scene(54, 60.5, stage => {
  const world = World(stage);
  const A = 'main-account:dark', AS = 'main-auto-switch:dark';
  const win = Win(world.el, [A, AS], ...MW);
  // Over the 5-hour tile: its number and bar, redrawn as the use climbs.
  const BG = '#12151a';
  const cover = win.box([267, 172, 190, 41], { background: BG, borderRadius: '0' });
  const num = el('div', 'ov usage-num', win.el, '42%', { left: '269.4px', top: '175.2px' });
  const track = win.box([269.5, 206, 193, 4], { background: '#1f232b', borderRadius: '2px' });
  const fill = win.box([269.5, 206, 81, 4], { background: '#d9734a', borderRadius: '2px' });
  const sw = win.rect(A, 'Auto-switch');
  const swHover = win.box(sw, HOVER_DARK);
  const toast = el('div', 'toast', stage, `<div class="th">${LOGO(20)}<span>clauderoo</span></div>` +
    `<b>Switched default to work</b><div>personal reached 90% of its 5-hour limit.</div>`);
  const cur = Cursor(world.el, win.at(A, [790, 290, 0, 0]), [
    [57.75, .85, win.at(A, sw, .4, .55)],
    [59.15, .6, win.at(AS, 'Switch at, percent of a limit', .5, .55)],
  ], [58.85], [54.2, 60.1]);
  const F = win.at(A, [596, 192, 0, 0]), F2 = win.at(AS, [600, 260, 0, 0]);
  const keys = [
    { t: 54, S: 1, F: [960, 440] },
    { t: 54.4, S: 1, F: [960, 440] },
    { t: 55.3, S: 1.5, F, P: [960, 400] },
    { t: 57.5, S: 1.5, F, P: [960, 400] },
    { t: 58.4, S: 1, F: [960, 440] },
    { t: 59.05, S: 1, F: [960, 440] },
    { t: 60.3, S: 1.22, F: F2 },
  ];
  return t => {
    world.cam(keys, t);
    win.pose(1, lerp(.98, 1, eout(prog(t, 54, .5))));
    const page = win.show(t, [[0, A], [58.9, AS]]);
    const v = Math.round(lerp(42, 90, ease(prog(t, 55.2, 2.0))));
    num.textContent = v + '%';
    fill.style.width = px(193 * v / 100);
    const o = page === A ? 1 : 1 - prog(t, 58.9, .2);
    for (const e of [cover, num, track, fill]) e.style.opacity = o;
    num.style.color = v >= 90 ? '#ffb48f' : '#f1f1f1';
    swHover.style.opacity = hov(t, 58.6, 58.85);
    const kt = eout(prog(t, 57.35, .45)), ko = ease(prog(t, 60.0, .4));
    toast.style.opacity = kt * (1 - ko);
    toast.style.transform = `translateX(${(1 - kt) * 60}px)`;
    cur.update(t);
  };
});

// 10. The launcher (60.5–66.5 s): Ctrl+Alt+C, type "api" as the list filters, Enter, Claude starts.
scene(60.5, 66.5, stage => {
  const world = World(stage);
  const L0 = 'launcher:dark', La = 'launcher-a:dark', Lap = 'launcher-ap:dark', Lapi = 'launcher-api:dark';
  const win = Win(world.el, [L0, La, Lap, Lapi], 492, 120, 1.3);
  const caps = Keys(stage, ['Ctrl', 'Alt', 'C'], { x: 960, y: 420, at: 60.65, press: 61.05, release: 61.65, out: 61.75 });
  const enter = Keys(stage, ['Enter'], { x: 960, y: 96, at: 63.95, press: 64.25, release: 64.55, out: 64.75 });
  const term = Term(world.el, { title: 'Claude · work', color: '#8FC1F0', x: 360, y: 170, w: 1200, h: 380, font: 28 });
  term.line(P(64.9), T(64.95, 'cr start', 30))
    .line(O(65.3, 'Starting Claude as work in C:\\src\\api. This can take a few seconds...'));
  const F = win.at(L0, [360, 150, 0, 0]);
  const keys = [
    { t: 60.5, S: 1, F: [960, 440] },
    { t: 62.4, S: 1, F: [960, 440] },
    { t: 63.4, S: 1.18, F, P: [960, 420] },
    { t: 64.6, S: 1.18, F, P: [960, 420] },
    { t: 65.4, S: 1, F: [960, 440] },
  ];
  return t => {
    world.cam(keys, t);
    const k = eout(prog(t, 61.85, .4)), out = ease(prog(t, 64.45, .25));
    win.pose(clamp(k * 1.3) * (1 - out), lerp(.95, 1, k) * lerp(1, .97, out));
    win.show(t, [[0, L0], [62.75, La, .06], [62.98, Lap, .06], [63.2, Lapi, .06]]);
    caps(t); enter(t);
    const kt = eout(prog(t, 64.65, .45));
    term.el.style.opacity = kt; term.el.style.transform = `translateY(${(1 - kt) * 24}px) scale(${lerp(.97, 1, kt)})`;
    term.render(t);
  };
});

// 11. The shortcut (66.5–76 s): pick a colour, More icons…, type "rocket", choose it, Create, and it lands on the desktop.
scene(66.5, 76, stage => {
  const world = World(stage, [1920, 880]);
  const desk = Desktop(world.el, [['folder', 'Projects'], ['doc', 'Notes']]);
  const S0 = 'shortcut:dark', SP = 'shortcut-dot-picked:dark', SM = 'shortcut-more-hover:dark', SR = 'shortcut-rocket:dark', SC = 'shortcut-create-hover:dark';
  const dlg = Win(world.el, [S0, SP, SM, SR, SC], 1080, 28, 1.05);
  const dot = dlg.rect(S0, 'Terracotta');
  const ring = dlg.box([dot[0] - 3, dot[1] - 3, dot[2] + 6, dot[3] + 6], { borderRadius: '50%', boxShadow: '0 0 0 2px rgba(255,255,255,.35)' });
  const Pk = ['picker:dark', 'picker-r:dark', 'picker-ro:dark', 'picker-rock:dark', 'picker-rocket:dark', 'picker-rocket-chosen:dark'];
  const pk = Win(world.el, Pk, 1100, 96, 1.05);
  const cx = k => pk.rect(k, 'caret');
  const cy = cx(Pk[2])[1];
  // "roc" and "rocke" have no frames: the next frame's text, revealed up to where the letter ends.
  const pRoc = pk.patch(Pk[3], [cx(Pk[2])[0] - .4, cy - 3, 7.0, 25]);
  const pRocke = pk.patch(Pk[4], [cx(Pk[3])[0] - .4, cy - 3, 7.8, 25]);
  const caret = pk.box([0, cy, 1, 18.6], { background: '#e8e8e8' });
  const rocket = pk.rect(Pk[5], 'Rocket');
  const rocketHover = pk.box(rocket, Object.assign({}, HOVER_DARK, { borderRadius: '6px' }));
  const choose = pk.rect(Pk[5], 'ChooseButton');
  const chooseHover = pk.box(choose, HOVER_ACCENT);
  const TT = [69.55, 69.73, 69.9, 70.06, 70.24, 70.42];   // r o c k e t
  const icon = el('div', 'dicon newicon', desk.el, `<div class="dimg"><img src="${FRAMES_DIR}shortcut-ico-256.png" width="76" height="76" alt=""></div><div>Claude · work · api</div>`,
    { left: '34px', top: '330px' });
  const cur = Cursor(world.el, [820, 640], [
    [66.85, .75, dlg.at(S0, dot, .55, .6)],
    [68.0, .45, dlg.at(SP, 'More icons', .4, .6)],
    [70.55, .4, pk.at(Pk[5], rocket, .55, .6)],
    [71.1, .45, pk.at(Pk[5], choose, .45, .6)],
    [72.25, .6, dlg.at(SR, 'CreateButton', .45, .6)],
    [73.4, .7, [430, 560]],
    [74.55, .8, [122, 398]],
  ], [67.85, 68.75, 70.95, 71.75, 73.15], [66.6, 76.2]);
  const Fd = dlg.at(S0, [190, 540, 0, 0]), Fp = pk.at(Pk[0], [280, 170, 0, 0]), Fc = dlg.at(SR, [330, 600, 0, 0]);
  const keys = [
    { t: 66.5, S: 1, F: [960, 440] },
    { t: 66.8, S: 1, F: [960, 440] },
    { t: 67.6, S: 1.5, F: Fd, P: [900, 430] },
    { t: 68.75, S: 1.5, F: Fd, P: [900, 430] },
    { t: 69.45, S: 1.55, F: Fp, P: [960, 410] },
    { t: 71.85, S: 1.55, F: Fp, P: [960, 410] },
    { t: 72.55, S: 1.3, F: Fc, P: [1000, 430] },
    { t: 73.25, S: 1.3, F: Fc, P: [1000, 430] },
    { t: 74.1, S: 1, F: [960, 440] },
    { t: 74.4, S: 1, F: [960, 440] },
    { t: 75.9, S: 1.25, F: [0, 300], P: [0, 300] },
  ];
  return t => {
    world.cam(keys, t);
    const k = eout(prog(t, 66.5, .45)), gone = ease(prog(t, 73.3, .3));
    dlg.show(t, [[0, S0], [67.9, SP], [68.45, SM, .1], [68.95, SP, .1], [72.0, SR, .25], [72.82, SC, .1]]);
    dlg.pose(k * (1 - gone), lerp(.97, 1, k) * lerp(1, .94, gone));
    ring.style.opacity = hov(t, 67.6, 67.85) * (t < 68.1 ? 1 : 0);
    const kin = eout(prog(t, 68.9, .3)), kout = ease(prog(t, 71.85, .22));
    const n = TT.filter(x => t >= x).length;
    pk.show(t, [[0, Pk[0]], [TT[0], Pk[1], .05], [TT[1], Pk[2], .05], [TT[3], Pk[3], .05], [TT[5], Pk[4], .05], [70.98, Pk[5], .1]]);
    pk.pose(kin * (1 - kout), lerp(.96, 1, kin) * lerp(1, .97, kout));
    pRoc.style.opacity = n === 3 ? 1 : 0;
    pRocke.style.opacity = n === 5 ? 1 : 0;
    caret.style.opacity = n === 3 || n === 5 ? 1 : 0;
    caret.style.left = px(n === 3 ? cx(Pk[2])[0] + 6.6 : cx(Pk[3])[0] + 7.4);
    rocketHover.style.opacity = hov(t, 70.85, 70.95) * (t < 71.0 ? 1 : 0);
    chooseHover.style.opacity = hov(t, 71.5, 71.75);
    // The icon drops onto the desktop and settles.
    const drop = prog(t, 73.55, .55);
    icon.style.opacity = clamp(drop * 3);
    icon.style.transform = `translateY(${(1 - back(drop)) * -60}px) scale(${lerp(.6, 1, back(drop))})`;
    icon.style.background = `rgba(255,255,255,${(t > 73.6 ? .12 * (1 - prog(t, 74.2, .8)) : 0) + .1 * prog(t, 75.25, .12)})`;
    cur.update(t);
  };
}, { full: true });

// 12. Resume (76–82 s): the terminal scene from the first cut, 23 s later.
scene(76, 82, stage => {
  const term = Term(stage, { title: 'Claude · work', color: '#8FC1F0', x: 210, y: 190, w: 1500, h: 470, font: 31 });
  term.line(P(76.2), T(76.45, 'cr start work --previous ask', 16))
    .line(O(78.65, 'Last conversation here: 2 hours ago — "fix the login redirect bug"', 'hi'))
    .line(O(79.0, 'Resume it? [Y/n] ', 'hi'), T(79.75, 'Y', 10))
    .line(O(80.25, 'Starting Claude as work in C:\\src\\api. Resuming your conversation from 2 hours ago. This can take a few seconds...'));
  return t => {
    term.render(t);
    const k = eout(prog(t, 76, .5));
    term.el.style.transform = `translateY(${(1 - k) * 30}px)`;
  };
});

// 13. Conversations (82–87.5 s): hover a row, pick it, Continue, and it carries on as another profile.
scene(82, 87.5, stage => {
  const world = World(stage);
  const C = 'conversations:dark', RH = 'conversations-row-hover:dark', CH = 'conversations-continue-hover:dark';
  const win = Win(world.el, [C, RH, CH], ...MW);
  const ROW = [261.5, 232.5, 669, 32.5];   // "Yesterday 21:15 · work · C:\src\api" (rows are not in the manifest)
  const cont = win.rect(CH, 'Continue'), contAs = win.rect(C, 'Continue as');
  const x0 = contAs[0] - 4, x1 = cont[0] + cont[2] + 4;
  const unhover = win.patch(RH, [x0, cont[1] - 3, x1 - x0, cont[3] + 6]);
  const term = Term(world.el, { title: 'Claude · personal', color: '#F0B8A2', x: 300, y: 240, w: 1260, h: 330, font: 26 });
  term.el.style.background = '#0e0c0b';
  term.line(O(84.75, 'Continuing "Why does the health check time out behind the proxy?" as personal in C:\\src\\api...'))
    .line(O(85.4, ' '))
    .line(O(85.5, '✻ Welcome back! Picking up where work left off.', 'hi'));
  const cur = Cursor(world.el, [1500, 300], [
    [82.25, .7, win.at(C, ROW, .62, .55)],
    [83.45, .65, win.at(CH, 'Continue', .45, .55)],
  ], [83.25, 84.4], [82.1, 87.1]);
  const F = win.at(C, [700, 420, 0, 0]);
  const keys = [
    { t: 82, S: 1, F: [960, 440] },
    { t: 83.3, S: 1, F: [960, 440] },
    { t: 84.15, S: 1.25, F },
    { t: 84.6, S: 1.25, F },
    { t: 85.5, S: 1, F: [960, 440] },
  ];
  return t => {
    world.cam(keys, t);
    win.pose(1, lerp(.98, 1, eout(prog(t, 82, .5))));
    win.show(t, [[0, C], [82.95, RH, .1], [83.3, CH, .15]]);
    unhover.style.opacity = t < 83.3 ? 0 : 1 - prog(t, 84.08, .1);
    const kt = eout(prog(t, 84.55, .45));
    term.el.style.opacity = kt; term.el.style.transform = `translateY(${(1 - kt) * 24}px) scale(${lerp(.97, 1, kt)})`;
    term.render(t);
    cur.update(t);
  };
});

// 14. End card (87.5–94.5 s).
scene(87.5, 94.5, stage => {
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
    const k = back(prog(t, 87.6, .6));
    brand.style.opacity = clamp(prog(t, 87.6, .35)); brand.style.transform = `scale(${lerp(.85, 1, k)})`;
    [[l1, 88.2], [l2, 88.7], [l3, 89.3]].forEach(([e, at]) => {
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
