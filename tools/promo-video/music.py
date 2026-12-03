"""Original background music for the clauderoo promo, synthesised from scratch (no samples, no third-party audio).

    python tools/promo-video/music.py [out.wav] [--seconds 94.5] [--end 87.5]

Writes a 48 kHz stereo 16-bit WAV. Structure follows the storyboard: pad-only hook (0-5 s), beat drops with the
title (5 s), fuller arrangement through the feature scenes, resolve and fade on the end card (--end, which defaults
to 7 s before the end).
Needs numpy only.
"""
import sys
import wave
import numpy as np

SR = 48000
BPM = 100.0
BEAT = 60.0 / BPM
BAR = 4 * BEAT

args = [a for a in sys.argv[1:] if not a.startswith("--")]
OUT = args[0] if args else "promo-music.wav"
SECONDS = 94.5
if "--seconds" in sys.argv:
    SECONDS = float(sys.argv[sys.argv.index("--seconds") + 1])
END = SECONDS - 7.0  # where the end card starts: the arrangement resolves to C and the drums drop out
if "--end" in sys.argv:
    END = float(sys.argv[sys.argv.index("--end") + 1])
N = int(SECONDS * SR)
t_all = np.arange(N) / SR
rng = np.random.default_rng(7)


def midi(n):
    return 440.0 * 2 ** ((n - 69) / 12)


# vi - IV - I - V in C, two bars each (Am, F, C, G), voiced warm and low.
CHORDS = [
    [57, 60, 64, 69],  # Am
    [53, 57, 60, 65],  # F
    [48, 55, 60, 64],  # C
    [55, 59, 62, 67],  # G
]
ROOTS = [45, 41, 36, 43]


def chord_at(sec):
    idx = int(sec // (2 * BAR)) % 4
    return idx


def lowpass_fast(x, cutoff):
    """One-pole low-pass y[k] = (1-a)·x[k] + a·y[k-1], vectorised per block.

    Within a block y[k] = a^k·(Σ_{j<=k} b·x[j]/a^j) + a^(k+1)·y_prev. The block length keeps a^len above 1e-9 so
    the 1/a^j factors stay well inside float64 range and precision.
    """
    a = float(np.exp(-2 * np.pi * cutoff / SR))
    b = 1 - a
    block = max(1, min(4096, int(np.log(1e-9) / np.log(a))))
    pw = a ** np.arange(block)            # a^0 .. a^(block-1)
    inv = 1.0 / pw
    y = np.empty_like(x)
    prev = 0.0
    for s in range(0, len(x), block):
        seg = x[s:s + block] * b
        n = len(seg)
        out = pw[:n] * np.cumsum(seg * inv[:n]) + (a * pw[:n]) * prev
        y[s:s + n] = out
        prev = out[-1]
    return y


def adsr(n, a, d, s, r):
    env = np.ones(n) * s
    na, nd, nr = int(a * SR), int(d * SR), int(r * SR)
    na = min(na, n)
    env[:na] = np.linspace(0, 1, na, endpoint=False)
    nd = min(nd, max(0, n - na))
    env[na:na + nd] = np.linspace(1, s, nd, endpoint=False)
    if nr > 0:
        nr = min(nr, n)
        env[-nr:] *= np.linspace(1, 0, nr)
    return env


def section_gain(sec):
    """How much of each layer plays at time sec: (pad, bass, arp, drums)."""
    if sec < 5.0:
        return 1.0, 0.0, 0.0, 0.0
    if sec < 10.0:
        return 1.0, 0.8, 0.0, 0.6
    if sec < END:
        return 1.0, 1.0, 1.0, 1.0
    return 1.0, 0.6, 0.4, 0.0


# ---------- pad: detuned saws, slow attack, low-passed ----------
pad = np.zeros(N)
seg_len = 2 * BAR
k = 0
while k * seg_len < SECONDS:
    start = k * seg_len
    n0 = int(start * SR)
    n = min(int(seg_len * SR) + int(0.6 * SR), N - n0)
    if n <= 0:
        break
    tt = np.arange(n) / SR
    idx = k % 4
    if start >= END:  # resolve to C on the end card
        idx = 2
    voice = np.zeros(n)
    for note in CHORDS[idx]:
        for det in (-0.08, 0.0, 0.08):
            f = midi(note) * 2 ** (det / 12)
            ph = (f * tt + rng.random()) % 1.0
            voice += (2 * ph - 1) * 0.6 + 0.4 * np.sin(2 * np.pi * f * tt)
    voice *= adsr(n, 1.2, 0.5, 0.85, 0.9)
    pad[n0:n0 + n] += voice
    k += 1
pad = lowpass_fast(lowpass_fast(pad, 1100), 1600)
pad /= np.max(np.abs(pad)) + 1e-9

# ---------- bass: round sine + a little saw, eighth-note pulse ----------
bass = np.zeros(N)
step = BEAT / 2
i = 0
while i * step < SECONDS:
    sec = i * step
    n0 = int(sec * SR)
    n = min(int(step * SR * 0.95), N - n0)
    if n <= 0:
        break
    idx = 2 if sec >= END else chord_at(sec)
    f = midi(ROOTS[idx])
    tt = np.arange(n) / SR
    tone = np.sin(2 * np.pi * f * tt) + 0.15 * np.sin(2 * np.pi * 2 * f * tt)
    accent = 1.0 if i % 2 == 0 else 0.7
    bass[n0:n0 + n] += tone * adsr(n, 0.005, 0.12, 0.55, 0.06) * accent
    i += 1
bass /= np.max(np.abs(bass)) + 1e-9

# ---------- arp: plucked triangle, sixteenths, with a dotted-eighth echo ----------
arp = np.zeros(N)
step = BEAT / 4
pattern = [0, 2, 1, 3, 2, 1, 3, 2]
i = 0
while i * step < SECONDS:
    sec = i * step
    n0 = int(sec * SR)
    n = min(int(0.35 * SR), N - n0)
    if n <= 0:
        break
    idx = 2 if sec >= END else chord_at(sec)
    note = CHORDS[idx][pattern[i % len(pattern)]] + 12
    f = midi(note)
    tt = np.arange(n) / SR
    ph = (f * tt) % 1.0
    tri = 4 * np.abs(ph - 0.5) - 1
    arp[n0:n0 + n] += tri * np.exp(-tt * 14) * (0.9 if i % 4 == 0 else 0.6)
    i += 1
arp = lowpass_fast(arp, 3800)
delay = int(BEAT * 0.75 * SR)
echo = np.zeros(N)
echo[delay:] = arp[:-delay] * 0.35
echo2 = np.zeros(N)
echo2[2 * delay:] = arp[:-2 * delay] * 0.15
arp = arp + echo + echo2
arp /= np.max(np.abs(arp)) + 1e-9

# ---------- drums: soft kick on 1 and 3 (and the "and" of 4), hats on offbeats, clap on 2 and 4 ----------
kick = np.zeros(N)
hats = np.zeros(N)
clap = np.zeros(N)
beat_i = 0
while beat_i * BEAT < SECONDS:
    sec = beat_i * BEAT
    pos = beat_i % 4
    n0 = int(sec * SR)
    if pos in (0, 2):
        n = min(int(0.32 * SR), N - n0)
        tt = np.arange(n) / SR
        f = 48 + 90 * np.exp(-tt * 28)
        phase = 2 * np.pi * np.cumsum(f) / SR
        kick[n0:n0 + n] += np.sin(phase) * np.exp(-tt * 9)
    if pos in (1, 3):
        n = min(int(0.18 * SR), N - n0)
        tt = np.arange(n) / SR
        noise = rng.standard_normal(n)
        clap[n0:n0 + n] += noise * np.exp(-tt * 22) * 0.6
    # offbeat hat
    h0 = int((sec + BEAT / 2) * SR)
    if h0 < N:
        n = min(int(0.06 * SR), N - h0)
        tt = np.arange(n) / SR
        noise = rng.standard_normal(n)
        hats[h0:h0 + n] += noise * np.exp(-tt * 70)
    beat_i += 1
hats = hats - lowpass_fast(hats, 6000)  # keep the hiss, drop the thud
clap = lowpass_fast(clap, 4500) - lowpass_fast(clap, 900)
for arr in (kick, hats, clap):
    arr /= np.max(np.abs(arr)) + 1e-9

# ---------- sidechain-style ducking of pad/arp by the kick ----------
duck = np.ones(N)
beat_i = 0
while beat_i * BEAT < SECONDS:
    if beat_i % 4 in (0, 2) and beat_i * BEAT >= 5.0:
        n0 = int(beat_i * BEAT * SR)
        n = min(int(BEAT * SR), N - n0)
        tt = np.arange(n) / SR
        duck[n0:n0 + n] = np.minimum(duck[n0:n0 + n], 1 - 0.35 * np.exp(-tt * 9))
    beat_i += 1

# ---------- arrangement gains (smoothed) ----------
g = np.array([section_gain(s) for s in np.arange(0, SECONDS, 0.01)])
def gain_curve(col):
    raw = np.interp(t_all, np.arange(0, SECONDS, 0.01), g[:, col])
    return lowpass_fast(raw, 2.0)
gp, gb, ga, gd = (gain_curve(c) for c in range(4))

mix_l = 0.38 * pad * duck * gp + 0.42 * bass * gb + 0.20 * arp * duck * ga + (0.55 * kick + 0.12 * hats + 0.16 * clap) * gd
mix_r = 0.38 * pad * duck * gp + 0.42 * bass * gb + 0.20 * arp * duck * ga + (0.55 * kick + 0.10 * hats + 0.16 * clap) * gd
# a little stereo width on the arp and hats
shift = int(0.012 * SR)
mix_r[shift:] += 0.06 * arp[:-shift] * ga[shift:]
mix_l[:-shift] += 0.04 * hats[shift:] * gd[:-shift]

stereo = np.stack([mix_l, mix_r], axis=1)
# fades: 1.5 s in, 4 s out
fade_in = np.clip(t_all / 1.5, 0, 1)
fade_out = np.clip((SECONDS - t_all) / 4.0, 0, 1)
stereo *= (fade_in * fade_out)[:, None]
# soft clip + normalise to about -1 dBFS peak
stereo = np.tanh(stereo * 1.4)
stereo *= 0.89 / (np.max(np.abs(stereo)) + 1e-9)

pcm = (stereo * 32767).astype(np.int16)
with wave.open(OUT, "wb") as w:
    w.setnchannels(2)
    w.setsampwidth(2)
    w.setframerate(SR)
    w.writeframes(pcm.tobytes())
print(f"wrote {OUT}: {SECONDS:.1f} s, {SR} Hz stereo")
