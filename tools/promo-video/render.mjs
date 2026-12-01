// Renders tools/promo-video/promo.html to an MP4, frame by frame, with headless Edge and ffmpeg.
//
// Usage:
//   node tools/promo-video/render.mjs [--out <file>] [--from <s> --to <s>] [--fps 30]
//                                     [--frames <dir>] [--stills <s,s,...> --stills-dir <dir>]
//
//   --out     MP4 to write (default: ~/Documents/clauderoo-promo.mp4)
//   --from/--to  render only part of the timeline, for quick checks while iterating
//   --fps     frames per second (default 30)
//   --frames  where the numbered PNG frames go (default: <temp>/clauderoo-promo-frames); kept after the run
//   --stills  just capture these moments as PNGs into --stills-dir (default: the frames dir); no encode
//
// Needs Node 22+ (built-in WebSocket and fetch, no npm packages), Microsoft Edge, and ffmpeg on PATH.
// It starts its own Edge with a throwaway profile, closes only that Edge, and deletes the profile at the end.

import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const EDGE = 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe';
const here = path.dirname(fileURLToPath(import.meta.url));

const args = Object.fromEntries(process.argv.slice(2).reduce((acc, a, i, all) => {
  if (a.startsWith('--')) acc.push([a.slice(2), all[i + 1] && !all[i + 1].startsWith('--') ? all[i + 1] : 'true']);
  return acc;
}, []));
const fps = Number(args.fps ?? 30);
const out = path.resolve(args.out ?? path.join(os.homedir(), 'Documents', 'clauderoo-promo.mp4'));
const framesDir = path.resolve(args.frames ?? path.join(os.tmpdir(), 'clauderoo-promo-frames'));

const freePort = () => new Promise((res, rej) => {
  const s = net.createServer();
  s.listen(0, '127.0.0.1', () => { const p = s.address().port; s.close(() => res(p)); });
  s.on('error', rej);
});
const sleep = ms => new Promise(r => setTimeout(r, ms));

class CDP {
  constructor(url) {
    this.ws = new WebSocket(url);
    this.id = 0;
    this.pending = new Map();
    this.ws.onmessage = e => {
      const m = JSON.parse(e.data);
      const p = m.id && this.pending.get(m.id);
      if (!p) return;
      this.pending.delete(m.id);
      m.error ? p.rej(new Error(m.error.message)) : p.res(m.result);
    };
  }
  open() { return new Promise((res, rej) => { this.ws.onopen = res; this.ws.onerror = rej; }); }
  send(method, params = {}) {
    const id = ++this.id;
    this.ws.send(JSON.stringify({ id, method, params }));
    return new Promise((res, rej) => this.pending.set(id, { res, rej }));
  }
  async eval(expression) {
    const r = await this.send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
    if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description ?? r.exceptionDetails.text);
    return r.result.value;
  }
  close() { try { this.ws.close(); } catch { } }
}

async function main() {
  const port = await freePort();
  const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'clauderoo-promo-edge-'));
  const page = pathToFileURL(path.join(here, 'promo.html')).href + '?render';
  const edge = spawn(EDGE, [
    '--headless=new', `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`,
    '--window-size=1920,1080', '--hide-scrollbars', '--no-first-run', '--no-default-browser-check',
    '--disable-extensions', '--force-device-scale-factor=1', '--allow-file-access-from-files', page,
  ], { stdio: 'ignore' });
  let exited = false;
  edge.on('exit', () => { exited = true; });

  let cdp, browser;
  const started = Date.now();
  try {
    let target;
    for (let i = 0; i < 100 && !target; i++) {
      await sleep(200);
      try {
        const list = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
        target = list.find(t => t.type === 'page' && t.url.startsWith('file:'));
      } catch { }
    }
    if (!target) throw new Error('Edge did not come up');
    cdp = new CDP(target.webSocketDebuggerUrl);
    await cdp.open();
    await cdp.send('Emulation.setDeviceMetricsOverride', { width: 1920, height: 1080, deviceScaleFactor: 1, mobile: false });
    for (let i = 0; i < 100; i++) {
      if (await cdp.eval(`document.readyState === 'complete' && typeof window.renderAt === 'function'`)) break;
      await sleep(100);
    }
    await cdp.eval(`document.fonts.ready.then(() => Promise.all([...document.images].map(i => i.decode()))).then(() => true)`);
    const duration = await cdp.eval('window.DURATION');

    const shoot = async (t, file) => {
      await cdp.eval(`(renderAt(${t}), new Promise(r => requestAnimationFrame(() => r(true))))`);
      const { data } = await cdp.send('Page.captureScreenshot', { format: 'png', captureBeyondViewport: false });
      fs.writeFileSync(file, Buffer.from(data, 'base64'));
    };

    if (args.stills) {
      const dir = path.resolve(args['stills-dir'] ?? framesDir);
      fs.mkdirSync(dir, { recursive: true });
      for (const s of args.stills.split(',').map(Number)) {
        const f = path.join(dir, `still_${s.toFixed(2)}.png`);
        await shoot(s, f);
        console.log(f);
      }
      return;
    }

    const first = Math.round(Number(args.from ?? 0) * fps);
    const last = Math.min(Math.round(Number(args.to ?? duration) * fps), Math.round(duration * fps)) - 1;
    fs.rmSync(framesDir, { recursive: true, force: true });
    fs.mkdirSync(framesDir, { recursive: true });
    for (let i = first; i <= last; i++) {
      await shoot(i / fps, path.join(framesDir, `frame_${String(i).padStart(5, '0')}.png`));
      if ((i - first) % 150 === 0) console.log(`frame ${i}/${last} (${((Date.now() - started) / 1000).toFixed(0)} s)`);
    }
    const count = last - first + 1;
    console.log(`captured ${count} frames in ${((Date.now() - started) / 1000).toFixed(0)} s; encoding...`);

    fs.mkdirSync(path.dirname(out), { recursive: true });
    const ff = spawnSync('ffmpeg', [
      '-y', '-loglevel', 'error', '-framerate', String(fps), '-start_number', String(first),
      '-i', path.join(framesDir, 'frame_%05d.png'),
      '-f', 'lavfi', '-t', String(count / fps), '-i', 'anullsrc=channel_layout=stereo:sample_rate=48000',
      '-map', '0:v', '-map', '1:a', '-c:v', 'libx264', '-preset', 'slow', '-crf', '18', '-pix_fmt', 'yuv420p',
      '-r', String(fps), '-c:a', 'aac', '-b:a', '128k', '-shortest', '-movflags', '+faststart', out,
    ], { stdio: 'inherit' });
    if (ff.status !== 0) throw new Error('ffmpeg failed');
    console.log(`wrote ${out} in ${((Date.now() - started) / 1000).toFixed(0)} s total`);
  } finally {
    cdp?.close();
    // Close only the Edge we started: ask it politely over its own DevTools port, then end its process tree.
    try {
      const v = await (await fetch(`http://127.0.0.1:${port}/json/version`)).json();
      browser = new CDP(v.webSocketDebuggerUrl);
      await browser.open();
      browser.send('Browser.close').catch(() => { });
    } catch { }
    for (let i = 0; i < 50 && !exited; i++) await sleep(100);
    browser?.close();
    if (!exited) spawnSync('taskkill', ['/PID', String(edge.pid), '/T', '/F'], { stdio: 'ignore' });
    await sleep(500);
    try { fs.rmSync(profile, { recursive: true, force: true, maxRetries: 10, retryDelay: 300 }); } catch { }
  }
}

main().catch(e => { console.error(e); process.exit(1); });
