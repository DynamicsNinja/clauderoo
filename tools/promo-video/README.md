# Promo video

The ~94 s clauderoo promo video, built from an HTML timeline and rendered frame by frame.

- `promo.html` + `promo.js`: the timeline. `window.renderAt(seconds)` draws the frame for that moment from `t` alone (no timers), so every frame comes out the same each time. The UI scenes are a live product demo built from the app's real state frames: a Windows pointer on eased paths with a hover before every click and a click ripple, typing frame by frame, key caps for the shortcuts, a gentle camera, and windows that float with shadows over the backdrop or a mock Windows 11 desktop.
- `frames/`: the state frames (PNG at 2x on transparent, plus `frames.json` with each frame's size in DIP and the anchor rectangles of its controls). They are generated, and git-ignored.
- `render.mjs`: starts headless Edge with its own temp profile, calls `renderAt(i / fps)` and takes a screenshot for each frame, then encodes the frames with ffmpeg (H.264, yuv420p, CRF 18, plus a silent AAC stereo track you can replace with music).

## Make the frames

From the repo root:

```
dotnet run --project tools/Screenshots -- --promo tools/promo-video/frames
```

Run it again whenever the UI changes. The timeline reads the anchors from `frames.json`, so the pointer follows controls that move. A few rectangles that the manifest doesn't name (the Folders tab, the conversation row, the tray tile) are written in `promo.js` next to the scene that uses them.

## Watch it

`promo.js` loads `frames/frames.json`, which a browser only allows from a page served over http (or from Edge started with `--allow-file-access-from-files`, as `render.mjs` does). So serve the folder and open the page:

```
python -m http.server 8000 -d tools/promo-video        # then open http://localhost:8000/promo.html
```

It plays in a loop, scaled to the window, with a control bar at the bottom (play/pause, scrubber, jump to scene 1–14). Space pauses. Add `#t=46` to the URL to open paused at 46 s.

## Render

Needs Node 22+, Microsoft Edge and ffmpeg on PATH. There are no npm packages.

```
node tools/promo-video/render.mjs --out clauderoo-promo-silent.mp4      # the full video (default: ~/Documents/clauderoo-promo.mp4)
node tools/promo-video/render.mjs --out promo.mp4 --from 42.5 --to 48.5  # one scene
node tools/promo-video/render.mjs --stills 29.6,46.2,70.3 --stills-dir out   # a few PNGs, no video
```

The PNG frames go to `%TEMP%\clauderoo-promo-frames` (change it with `--frames <dir>`). A full render takes several minutes. Don't commit frames or the MP4.

## Music

`music.py` synthesises the original background track (numpy only, no samples or third-party audio), timed to the
storyboard: pad-only hook, beat with the title at 5 s, full arrangement through the features, resolve and fade on the
end card (`--end`, by default 7 s before the end).

```powershell
python tools/promo-video/music.py promo-music.wav --seconds 94.5 --end 87.5
ffmpeg -i clauderoo-promo-silent.mp4 -i promo-music.wav -map 0:v -map 1:a -c:v copy `
  -af "loudnorm=I=-16:TP=-1.5:LRA=7" -c:a aac -b:a 192k -shortest -movflags +faststart clauderoo-promo.mp4
```

If you change the timeline's length, pass the new `--seconds` (and `--end`, where the end card starts) to `music.py`.
