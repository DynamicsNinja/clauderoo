# Shortcut icons

## Intent
When making a desktop shortcut, pick its icon the way Chrome and Edge let you pick a profile icon. That makes a
desktop with several clauderoo shortcuts easy to tell apart, for example one colour per profile and one picture per project.

## Goals
- The **Create desktop shortcut** dialog gets an **Icon** row:
  - The first tile is the clauderoo app icon, which is the default and gives exactly today's shortcut.
  - It is followed by the 20 pictures from the approved drafts: Rocket, Leaf, Cat, Coffee, Planet, Star, Bolt, Flame, Moon, Sun, Mountain, Wave, Flower, Music, Game, Book, Code, Bug, Gear, Heart.
- A colour row with the 20 colours from the drafts is enabled once a picture is picked:
  - Terracotta #D97757, Ocean #3B82C4, Forest #2F9E5B, Plum #9B59B6, Amber #E0A526,
  - Teal #1FA2A0, Rose #D9577F, Indigo #5865D9, Slate #5B6B7F, Lime #7DB534,
  - Coral #F06A5A, Sky #3FB1E3, Grape #6C4AB6, Mustard #C99A1E, Mint #38B58F,
  - Ruby #C0392B, Cocoa #8B5E3C, Magenta #C2459E, Steel #46779B, Graphite #3F4650.
  - When a picture is first picked, the colour defaults to Terracotta.
- A 64 px **preview** of the chosen icon sits next to the rows.
- **Look (direction C):** the clauderoo two-square shape in the chosen colour, with the back square at 45 % opacity. The white picture sits on the front square. The approved drafts are the reference (`tools/shortcut-icons/drafts.py` → `PICS`, `COLORS`, `hybrid()`).
- Shortcuts made with 0.5.0 are untouched.

## Non-goals
- No custom or uploaded images, no colour picker beyond the 20, and no changing the icon of an existing shortcut. To change one, make it again.
- No icon choice for the CLI. It has no shortcut command.

## Anti-goals
- A shortcut whose icon disappears after an upgrade or a reinstall.
- A noticeably bigger download.

## Approaches
- **A. White pictures embedded, coloured at create time (picked).** 20 pictures × the ICO sizes are embedded as transparent white PNGs. On Create, clauderoo composes the coloured shape with the picture and writes an `.ico`.
- B. Ship all 400 finished `.ico` files. This bloats the download.
- C. Render SVG at runtime with Svg.NET. This adds the app's first third-party dependency for 20 fixed pictures.

The user picked A.

## Design (calls made by Claude; open to correction)
- **Sources.**
  - The 20 picture SVGs are committed under `src/Clauderoo.Tray/Icons/Shortcut/svg/`: white strokes on a transparent background, 64×64 viewBox, copied from the drafts.
  - Pre-rendered PNGs at 16, 24, 32, 48 and 256 px go under `…/Shortcut/png/` as embedded resources.
  - A small committed script under `tools/` re-renders the PNGs from the SVGs. The builder chooses the renderer, e.g. headless Edge or a Python lib, and documents the command in the script.
- **Composition** happens in the Tray, using System.Drawing with anti-aliasing at each ICO size:
  - draw the back square at 45 % opacity, then the front square;
  - draw the picture PNG for that size, scaled into the front square as in `hybrid()`;
  - save the sizes as one `.ico` with PNG-compressed entries (reuse or extend the existing `IcoFile`).
  - At 16 and 24 px, the builder may drop the back square or enlarge the picture if it doesn't read. Judge by eye and say what was chosen.
- **Storage.**
  - The icon is written to `~/.clauderoo/icons/<picture>-<colour>.ico` (lower-case ids, e.g. `code-ocean.ico`) through `ClauderooPaths`.
  - An existing file is reused, and a missing one is regenerated.
  - Uninstall keeps `~/.clauderoo` unless `--purge`; README notes that purge removes the icons and shortcuts then show a blank icon.
- **Writing the shortcut.** `DesktopShortcut.Write` gets an optional icon path. It defaults to `(trayExe, 0)`, as today.
- **Dialog.**
  - Picture tiles and colour swatches are keyboard-reachable and have accessible names (`"Code"`, `"Ocean"`).
  - The colour row is disabled while the app icon tile is selected.
  - The dialog keeps its current fixed-dialog, auto-size behaviour.

## Left to the builder
- The PNG renderer used once at dev time, and the exact tile and swatch sizes at DPI scaling.
- Tests:
  - the composed `.ico` contains the five sizes;
  - the right colour pixel at the front square's corner area;
  - the file name scheme;
  - reuse of an existing file;
  - dialog defaults (app icon, colour row disabled);
  - picking a picture enables colours with Terracotta selected;
  - Create writes a `.lnk` whose icon location is the composed `.ico`;
  - the app-icon choice still gives `(trayExe, 0)`.
- README (Folders/Features line) and a CHANGELOG `[Unreleased]` entry.
