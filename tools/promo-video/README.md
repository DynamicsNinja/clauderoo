# Promo video

The ~80 s clauderoo promo video, built from an HTML timeline and rendered frame by frame.

- `promo.html` + `promo.js`: the timeline. `window.renderAt(seconds)` draws the frame for that moment from `t` alone (no timers), so every frame comes out the same each time. It uses the README screenshots in `docs/images/` and the shortcut-icon art from `tools/shortcut-icons/drafts.py`.
- `render.mjs`: starts headless Edge with its own temp profile, calls `renderAt(i / fps)` and takes a screenshot for each frame, then encodes the frames with ffmpeg (H.264, yuv420p, CRF 18, plus a silent AAC stereo track you can replace with music).

## Watch it

Open `promo.html` in a browser. It plays in a loop, scaled to the window, with a control bar at the bottom (play/pause, scrubber, jump to scene 1–11). Space pauses. Add `#t=33` to the URL to open paused at 33 s.

## Render

Needs Node 22+, Microsoft Edge and ffmpeg on PATH. There are no npm packages.

```
node tools/promo-video/render.mjs                         # full video to ~/Documents/clauderoo-promo.mp4
node tools/promo-video/render.mjs --out promo.mp4 --from 28 --to 36    # one scene
node tools/promo-video/render.mjs --stills 3.8,16,33 --stills-dir out  # a few PNGs, no video
```

The PNG frames go to `%TEMP%\clauderoo-promo-frames` (change it with `--frames <dir>`). A full render takes a few minutes. Don't commit frames or the MP4.

To add music later: `ffmpeg -i clauderoo-promo.mp4 -i music.mp3 -map 0:v -map 1:a -c:v copy -c:a aac -shortest out.mp4`.

## Music

`music.py` synthesises the original background track (numpy only, no samples or third-party audio), timed to the
storyboard: pad-only hook, beat with the title at 5 s, full arrangement through the features, resolve and fade on the
end card.

```powershell
python tools/promo-video/music.py promo-music.wav --seconds 80
ffmpeg -i clauderoo-promo-silent.mp4 -i promo-music.wav -map 0:v -map 1:a -c:v copy `
  -af "loudnorm=I=-16:TP=-1.5:LRA=7" -c:a aac -b:a 192k -shortest -movflags +faststart clauderoo-promo.mp4
```
