# Shortcut Icons Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Pick a picture and a colour for a desktop shortcut's icon. clauderoo composes it as an `.ico` in `~/.clauderoo/icons` and points the shortcut at it.

**Architecture:**
- 20 white picture SVGs are committed with pre-rendered transparent PNGs at 16/24/32/48/256 px, embedded in the Tray (Task 1).
- `ShortcutIcons` in the Tray composes the coloured two-square shape with a picture into a multi-size `.ico` using System.Drawing and the existing `IcoFile`, and caches it (Task 2).
- The dialog gains picture tiles, colour swatches and a preview (Task 3).
- Tasks 1 and 2 run in parallel: Task 2's tests use a fake picture loader. Task 3 follows.

**Tech Stack:** .NET 10, WinForms/System.Drawing, xUnit; headless Edge (dev-time only) to render the PNGs.

**Spec:** `docs/superpowers/specs/2026-12-01-shortcut-icons-design.md`

## Global Constraints

- **Picture ids, in order:** `rocket leaf cat coffee planet star bolt flame moon sun mountain wave flower music game book code bug gear heart`. Display names are the same words, capitalised.
- **Colours, in order,** given as id: hex (display name = capitalised id):
  - terracotta #D97757, ocean #3B82C4, forest #2F9E5B, plum #9B59B6, amber #E0A526
  - teal #1FA2A0, rose #D9577F, indigo #5865D9, slate #5B6B7F, lime #7DB534
  - coral #F06A5A, sky #3FB1E3, grape #6C4AB6, mustard #C99A1E, mint #38B58F
  - ruby #C0392B, cocoa #8B5E3C, magenta #C2459E, steel #46779B, graphite #3F4650
- **Sizes:** 16, 24, 32, 48 and 256.
- **Look reference:** `tools/shortcut-icons/drafts.py` (`PICS`, `COLORS`, `hybrid()`). In the 64-unit box:
  - back square at x18 y4, 42×42, rx9, 45 % opacity;
  - front square at x4 y18, 42×42, rx9;
  - picture transformed `translate(-7 7) scale(.9) translate(3.5 3.5)`.
- **Icon file:** `<ClauderooPaths.Root>\icons\<picture>-<colour>.ico`. Reuse it if it exists.
- **Default:** the clauderoo app icon, `(trayExe, 0)`. Shortcuts made with 0.5.0 are untouched.
- **No new NuGet dependencies.**

## Review Focus

1. An existing icons file that is locked or unreadable must not stop the shortcut being created. Fall back to the app icon and show a one-line note → test in Task 3.
2. The 16 px frame stays legible: no picture lost in anti-aliasing mush. Check by eye and record it in the report → Task 2.
3. Colour row disabled while the app icon is selected, and enabled with Terracotta on the first picture pick → test in Task 3.
4. Keyboard: tiles and swatches are tab/arrow-reachable with accessible names → test in Task 3.
5. Two shortcuts with the same picture and colour share one `.ico`; a deleted `.ico` is regenerated → test in Task 2.

---

### Task 1: Picture assets (runs in parallel with Task 2)

**Files:**
- Create: `src/Clauderoo.Tray/Icons/Shortcut/svg/<id>.svg` (20 files): white strokes and fills on a transparent background, viewBox 0 0 64 64, copied from `PICS` in `tools/shortcut-icons/drafts.py`.
- Create: `src/Clauderoo.Tray/Icons/Shortcut/png/<id>-<size>.png` (100 files): transparent, rendered from the SVGs.
- Create: `tools/shortcut-icons/render.ps1`. It regenerates the SVGs from `drafts.py` (or keeps them as the source of truth; say which) and renders the PNGs with headless Edge (`--headless --default-background-color=00000000 --screenshot --window-size=N,N`), at each size, with the picture drawn to fill the box as `hybrid()` would place it. Usage goes in a header comment.
- Modify: `src/Clauderoo.Tray/Clauderoo.Tray.csproj`: `<EmbeddedResource Include="Icons\Shortcut\png\*.png" LogicalName="Clauderoo.Tray.Icons.Shortcut.%(Filename)%(Extension)" />`
- Test: `tests/Clauderoo.Core.Tests/ShortcutIconAssetsTests.cs`

**Interfaces:**
- Produces: embedded resources named `Clauderoo.Tray.Icons.Shortcut.<id>-<size>.png` for every id × size.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact] public void EveryPictureAndSize_IsEmbedded_TransparentWithWhite()
// for each id × size: Assembly.GetManifestResourceStream(...) not null; loads as Bitmap; Width == Height == size;
// pixel (0,0) has A == 0; at least one pixel has A > 200 and R,G,B > 230
```

- [ ] **Step 2: Run it to verify it fails.** Run `dotnet test tests/Clauderoo.Core.Tests --filter FullyQualifiedName~ShortcutIconAssetsTests` and expect FAIL.

- [ ] **Step 3: Write the SVGs and script, render the PNGs, and add the csproj entry.** Look at the 256 px and 16 px renders yourself (Read the PNG) and note in the report whether 16 px reads.

- [ ] **Step 4: Run the test to verify it passes.**

- [ ] **Step 5: Commit** `feat: shortcut icon pictures (SVG sources and rendered PNGs)`

### Task 2: `ShortcutIcons` composer and cache (runs in parallel with Task 1)

**Files:**
- Create: `src/Clauderoo.Tray/ShortcutIcons.cs`
- Modify: `src/Clauderoo.Core/DesktopShortcut.cs`. `Write` gains `string? iconPath = null`; null means `(trayExe, 0)` as today, otherwise `(iconPath, 0)`.
- Test: `tests/Clauderoo.Core.Tests/ShortcutIconsTests.cs`, plus a case in `DesktopShortcutTests.cs`.

**Interfaces:**
- Produces: `internal static class ShortcutIcons` with:
  - `IReadOnlyList<(string Id, string Name)> Pictures` and `IReadOnlyList<(string Id, string Name, Color Color)> Colors`, exactly as in Global Constraints;
  - `int[] Sizes = [16, 24, 32, 48, 256]`;
  - `Bitmap Render(string picture, string colour, int size, Func<string, int, Bitmap> loadPicture)`;
  - `byte[] ComposeIco(string picture, string colour, Func<string, int, Bitmap> loadPicture)`, one PNG frame per size via `IcoFile.Write`;
  - `string EnsureIcon(ClauderooPaths paths, string picture, string colour, Func<string, int, Bitmap>? loadPicture = null)`. It returns the path, writes through `AtomicFile.WriteAllBytes` when missing, and reuses the file when present. Null `loadPicture` means "load the embedded PNG" (`Clauderoo.Tray.Icons.Shortcut.<id>-<size>.png`).
  - Unknown picture or colour ids throw `ArgumentException`.

- [ ] **Step 1: Write the failing tests** (`loadPicture` fake = a white 50 %-size square centred on transparent)

```csharp
[Fact] public void Lists_MatchSpec()               // 20 pictures, 20 colours, exact ids/order; colours[1] == ("ocean","Ocean",#3B82C4)
[Fact] public void Render_FrontSquareIsTheColour() // Render("code","ocean",256,fake): pixel at front square's lower-left inner area ≈ #3B82C4 (±3 per channel)
[Fact] public void Render_BackSquareIsTranslucent()// pixel in back square's upper-right area: same hue, alpha between 90 and 140
[Fact] public void Render_CornerTransparent()      // (0,255) A == 0 or near; (255,0) A == 0
[Fact] public void ComposeIco_HasFiveSizes()       // IcoFile.Read(bytes) widths == [16,24,32,48,256]
[Fact] public void EnsureIcon_PathAndReuse()       // TempHome: path == Root\icons\code-ocean.ico; second call doesn't rewrite (LastWriteTime unchanged)
[Fact] public void EnsureIcon_RegeneratesDeleted() // delete file → EnsureIcon recreates it
[Fact] public void UnknownIds_Throw()              // ("nope","ocean") and ("code","nope") → ArgumentException
// DesktopShortcutTests
[Fact] public void Write_WithIconPath_UsesIt()     // Read(lnk).IconPath == given icon path, IconIndex 0; Write without it still gives trayExe
```

- [ ] **Step 2: Run them to verify they fail.** Run `dotnet test tests/Clauderoo.Core.Tests --filter "FullyQualifiedName~ShortcutIconsTests|FullyQualifiedName~DesktopShortcutTests"` and expect a compile failure.

- [ ] **Step 3: Implement.**
  - Use `Graphics` with `SmoothingMode.AntiAlias`, `InterpolationMode.HighQualityBicubic` and `PixelOffsetMode.HighQuality`.
  - Build rounded rectangles with `GraphicsPath` arcs.
  - Scale the 64-unit geometry to `size`. The picture bitmap for that size is drawn into the rect `hybrid()` implies: x -7…57 scaled by .9 about the front square.
  - At 16 and 24 px, keep or drop the back square, whichever reads better by eye, and say which in the report.

- [ ] **Step 4: Run the tests to verify they pass,** then run the full `dotnet test`.

- [ ] **Step 5: Commit** `feat: compose coloured shortcut icons and point shortcuts at them`

### Task 3: Icon row in the shortcut dialog (after Tasks 1 and 2, and after the VS Code terminal work is merged)

**Files:**
- Modify: `src/Clauderoo.Tray/ShortcutDialog.cs`, `src/Clauderoo.Tray/ProfilesForm.cs` (passes `ClauderooPaths`), `README.md`, `CHANGELOG.md`
- Test: `tests/Clauderoo.Core.Tests/ShortcutDialogTests.cs`

**Interfaces:**
- Consumes: `ShortcutIcons.Pictures`, `Colors`, `Render`, `EnsureIcon` (Task 2); `DesktopShortcut.Write(..., iconPath)`.
- Produces:
  - Dialog ctor gains `ClauderooPaths paths` and an optional `Func<string, string, string>? ensureIcon` seam (picture, colour → path). By default it calls `ShortcutIcons.EnsureIcon(paths, …)`.
  - Test hooks:
    - `internal string? PictureForTest { get; set; }`: null means the app icon;
    - `internal string ColourForTest { get; set; }`;
    - `internal bool ColoursEnabledForTest`;
    - `internal IReadOnlyList<string> IconTileNamesForTest`: accessible names, in order, with "clauderoo" first;
    - `internal IReadOnlyList<string> ColourNamesForTest`.

Layout:
- An **Icon** label row.
- A tile strip: the app-icon tile, then 20 picture tiles, each rendered at a DPI-scaled ~28 px from `ShortcutIcons.Render` in neutral grey `#8A8F98` (as in the draft).
- A swatch strip of 20 round colour buttons.
- A 64 px preview (`Render` in the chosen colour, or the app icon) to the right.
- Tiles and swatches are focusable buttons with `AccessibleName`, and arrow keys move within a strip.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Icon_DefaultsToAppIcon_ColoursDisabled()   // PictureForTest == null; ColoursEnabledForTest == false
[Fact] public void PickingPicture_EnablesColours_Terracotta()  // PictureForTest = "code" → enabled, ColourForTest == "terracotta"
[Fact] public void Tiles_And_Swatches_HaveNames()              // IconTileNamesForTest == ["clauderoo", "Rocket", ... "Heart"]; ColourNamesForTest[1] == "Ocean"
[Fact] public void Create_WithPicture_UsesComposedIcon()       // fake ensureIcon returns a temp .ico path; Read(lnk).IconPath == that path
[Fact] public void Create_AppIcon_UsesTrayExe()                // PictureForTest null → IconPath == trayExe
[Fact] public void Create_IconFails_FallsBackToAppIcon_WithNote() // ensureIcon throws IOException → .lnk created with trayExe icon; ErrorForTest or result mentions "icon"
```

- [ ] **Step 2: Run them to verify they fail.** Run `dotnet test tests/Clauderoo.Core.Tests --filter FullyQualifiedName~ShortcutDialogTests` and expect a compile failure.

- [ ] **Step 3: Implement.** On fallback, the shortcut is still created. The dialog closes OK and `CreatedPath` is set. ProfilesForm's result line reads `Made a desktop shortcut: <file> (with the clauderoo icon: couldn't save the chosen one).`

- [ ] **Step 4: Run the tests to verify they pass,** then run the full `dotnet test`.

- [ ] **Step 5: Docs**
  - README Features "Desktop shortcut…" text: add ", with your choice of 20 pictures in 20 colours for its icon".
  - README: a note in the uninstall row that `--purge` also removes `~/.clauderoo/icons`, so shortcuts made with a picked icon lose it.
  - CHANGELOG `[Unreleased]` › `### Added`: "**Shortcut icons.** Pick one of 20 pictures in one of 20 colours for a desktop shortcut's icon, so several shortcuts are easy to tell apart."

- [ ] **Step 6: Commit** `feat: pick a picture and colour for a desktop shortcut's icon`
