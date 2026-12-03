# Modern UI gate: single-file publish, start time, size, and a real WPF window

Task 2 of [the plan](2026-12-02-modern-ui.md), measured on 2026-12-02 on Windows 11 build 26200 (one machine, on battery,
energy saver off, transparency effects on), .NET 10.0.15.

The limits (Global Constraints): a start-time increase over 30%, or a zip-size increase over 5 MB, needs a written reason.

**Result: both are within the limits**, once WPF starts after the tray icon is up instead of in `Main` (see Start time).
After fix round 1: zip +2.51 MB, start +17.2% (main 849 ms, branch 995 ms), with WPF warmed up 1.5 s after the icon.

## Final measurement (Task 18, the finished new look)

Measured on 2026-12-02 on the same machine, .NET 10, with the README's commands: `dotnet publish src\Clauderoo.Cli` and
`src\Clauderoo.Tray`, each with `-c Release -r win-x64 -p:PublishSingleFile=true --self-contained false -p:Version=0.9.0`,
into one folder, and `cr.exe` a copy of `clauderoo.exe`. `main` (`ee5d2f5`) was built in a temporary `git worktree`, which
was removed afterwards. Both limits hold, so no reason is needed.

| | main | feat/modern-ui | change | limit |
|---|---|---|---|---|
| zip (as release.yml makes it) | 1,272,233 bytes (1.21 MB) | 3,845,760 bytes (3.67 MB) | **+2.45 MB** | 5 MB |
| clauderoow.exe | 1,219,683 bytes | 8,065,843 bytes | +6.5 MB | |
| clauderoo.exe, cr.exe | 834,653 bytes each | 835,165 bytes each | +512 bytes | |
| start time to the tray icon (median of 10) | **449 ms** | **533 ms** | **+18.7%** | 30% |

Runs (ms, after one uncounted warm-up run each, alternating): main 477, 449, 451, 434, 432, 438, 466, 427, 442, 482;
branch 517, 567, 496, 542, 533, 553, 517, 535, 521, 531.

- The start time is the milliseconds from the process start to the first idle of the message loop after the tray icon
  is up, as in Task 2, on a throwaway home with no profiles and the launcher hotkey off. The numbers are lower than
  Task 2's (718 and 871) because the machine was quieter, not because of a code change; the same-session comparison is
  what counts. The measuring switch only ever existed in the branch; the main build got the same switch and the same
  `TrayContext` parameter uncommitted, in the temporary worktree, for the timing only. The zip was measured from the
  unchanged main.
- The branch's WPF warm-up (1.5 s after the icon) doesn't count, as before.
- The gate's fixtures are gone: `GateSwitches` (`--measure-start`, `--sample-window`), `Wpf/SampleWindow`, the publish
  test and the gate-only screenshot code. The sections above describe them as they were. `TrayContext` still takes an
  `isolatedHome`, because the tray tests run a real tray on a throwaway home with it.

## How it was measured

- **Builds.** `main` at `ee5d2f5` (release 0.9.0), in a temporary `git worktree`, and `feat/modern-ui` with this task's
  changes. Both were published with the README's commands, `-c Release -r win-x64 -p:PublishSingleFile=true
  --self-contained false`, both projects into one folder, with `-p:Version=0.9.0`. `cr.exe` is a copy of `clauderoo.exe`.
- **Zip.** As release.yml makes it: `Compress-Archive` of clauderoo.exe, cr.exe, clauderoow.exe, LICENSE and README.md.
  (Windows PowerShell 5.1 here; the release job runs pwsh 7, so the absolute sizes may differ a little. The comparison
  uses the same tool for both.)
- **Start time.** `clauderoow --measure-start <home>` (GateSwitches). It starts the real tray, `TrayContext` and all, on a
  throwaway home in `%TEMP%` (a config with no profiles and the launcher hotkey off), and when the message loop first goes
  idle after the tray icon is up, writes the milliseconds since the process was created (`Process.StartTime`) and exits.
  - main has no such switch, so the worktree got the same switch and the same `TrayContext` parameter, uncommitted, and
    was published again for the timing only. The zip was measured from the unchanged main.
  - Runs alternate main and branch, after one warm-up run each that isn't counted. Warm, not cold from disk: the file
    cache can't be flushed without admin rights.
  - The switch runs before the single-instance mutex, never on the user's `%USERPROFILE%\.clauderoo` (it accepts only a
    folder in the temp directory), keeps its Windows Terminal fragment in that folder, and doesn't listen for `--manage`
    or `cr upgrade`'s restart. Setting `USERPROFILE` isn't enough: `ClauderooPaths.ForCurrentUser()` asks Windows for the
    profile folder and ignores it.

## Zip size

| | main | branch | change |
|---|---|---|---|
| zip | 1,272,225 bytes (1.21 MB) | 3,773,979 bytes (3.60 MB) | **+2.50 MB** |
| clauderoow.exe | 1,219,683 bytes | 7,827,763 bytes | +6.6 MB |
| clauderoo.exe, cr.exe | 834,653 bytes each | 834,653 bytes each | none |

Within the 5 MB limit. Almost all of it is WPF-UI 4.3.0 (Wpf.Ui.dll and its resources) bundled into clauderoow.exe: WPF
itself is part of the Windows Desktop runtime the app already needs, so it isn't bundled.

## Start time (until the tray icon is up)

Median of the counted runs, in milliseconds:

| WPF started | main | branch | change |
|---|---|---|---|
| in `Main`, as Task 1 left it (5 runs) | 758 | 1484 | **+96%: over the limit** |
| on the first WPF window (5 runs) | 706 | 859 | +21.7% |
| on the first WPF window (5 runs, again) | 726 | 911 | +25.5% |
| on the first WPF window (9 runs) | **718** | **871** | **+21.3%** |

All runs of the 9-run set: main 775, 726, 717, 718, 721, 715, 714, 704, 761; branch 824, 886, 871, 862, 840, 891, 832,
932, 918.

**What changed.** Starting WPF in `Main` (WPF's `Application`, WPF-UI's dictionaries, our tokens and styles) cost about
700 ms before the icon appeared. As the plan allows, `Program.StartWpf` now only sets the saved theme
(`ThemeService.Apply`, which does nothing else while there's no WPF application), and `WpfHost.ShowModeless` and
`ShowDialog` start WPF on first use, as they already did through `EnsureStarted`.

**What's left, about 150 ms.** An experiment build without the `ThemeService.Apply` call in `Main` measured 803 ms
against main's 726 ms in the same session (+11%). So:
- about 100 ms is `ThemeService.Apply` touching `System.Windows.Application.Current`, which loads PresentationFramework.
  Storing the setting without touching WPF types (a small change in ThemeService.cs, not made here) would remove it;
- the rest, about 50 to 80 ms, is the larger exe and the WPF references themselves.

## The first WPF window

**Fix round 1: WPF is warmed up 1.5 s after the tray icon is up** (a one-shot timer in TrayContext calling
`WpfHost.EnsureStarted`; `TrayContext.WpfWarmUpDelayMs`, 0 turns it off). Measured on the published exe with
`--measure-start <home> --first-window 3000 [--no-warm-up]`: the real tray on a throwaway home, then, 3 s after the icon,
SampleWindow is opened off screen, timed from the call to `ContentRendered`, then a second one (5 counted runs each,
after a warm-up run):

| | first window | second window |
|---|---|---|
| with the warm-up | **856 ms** (779 to 916) | about 265 ms |
| without it | **1390 ms** (1349 to 1431) | about 265 ms |

Start time to the icon, measured again (9 runs, same session): **main 849 ms, branch 995 ms, +17.2%**. The warm-up
happens after the icon is up, so it doesn't count.

So the warm-up saves about 530 ms, but **the first window still costs about 600 ms more than later ones** (BAML, WPF-UI's
control templates, JIT, the first render). For an instant flyout, Task 3 could also build (and lay out, off screen) the
flyout itself during the warm-up, or a throwaway window with the same controls.

The text below is the original measurement, before the warm-up.

From process start to the sample window's `ContentRendered`, with WPF starting lazily: 1717 to 1872 ms over 6 runs (no
`TrayContext` in this mode). So **the first WPF window pays about 1 s** for WPF and WPF-UI to start. That matters for the
flyout, which must open "instantly" on the first click. Options for Task 3:
1. Start WPF when the tray goes idle shortly after the icon is up (a one-shot `Application.Idle` handler or a 1 to 2 s
   timer calling `WpfHost.EnsureStarted`). The icon's start time stays as measured, and the first click is fast. The UI
   thread is busy for about 0.7 s at that moment.
2. Keep it fully lazy and accept a slow first open.

Also: **a window must not be constructed before WPF has started.** Its `StaticResource` references (Styles.xaml) need the
application's resources at construction, so `new SampleWindow()` before `EnsureStarted` threw. Fixed in round 1: every
window derives from `ClauderooWindow` (a WPF-UI `FluentWindow`), whose constructor calls `WpfHost.EnsureStarted()`
before the derived InitializeComponent. A reflection test checks that every Window in the Tray assembly derives from it.

## A real WPF window under the WinForms loop

`clauderoow --sample-window light|dark` (GateSwitches) shows `Wpf/SampleWindow.xaml`, a WPF-UI `FluentWindow` that uses
every Styles.xaml key, from `Application.Run(ApplicationContext)`, through `WpfHost.ShowModeless`.

**Keyboard: works.** The test hook posts WM_KEYDOWN and WM_KEYUP for `A`, `B`, `C`, Tab and `X` to the window's own HWND,
so they go through the WinForms message loop, which has to hand them to WPF. The result in both themes: the first text
box reads `abc` and the second `x`, so the characters arrive (TranslateMessage makes the WM_CHARs) and Tab moves focus.
- **Control:** with `--no-interop` (the window shown with `Show()`, without `ElementHost.EnableModelessKeyboardInterop`),
  both boxes stay empty and the switch exits 3. So the check catches the problem the interop solves.
- From outside the process too: a driver script posted `Q` to the window's HWND during `--hold`, and the second box
  read `xq`.
- One thing learnt: keys posted all at once arrive out of order. TranslateMessage queues each WM_CHAR behind what is
  already posted, so the Tab is handled before the characters. The hook posts one key at a time. Real typing isn't
  affected.

**Mica: applied, but it can't be told apart from its fallback on this machine.**
- After `ShowModeless`, `DwmGetWindowAttribute(DWMWA_SYSTEMBACKDROP_TYPE)` reads 2 (Mica, DWMSBT_MAINWINDOW), in both
  themes. The window's background is transparent, and WPF-UI's FluentWindow extends the frame into the client area.
- A screen capture of the active, foreground window shows a flat #f3f3f3 (Light) or #202020 (Dark) behind the content.
  That isn't our Bg token (Dark's Bg is #0f1115), so DWM is drawing the backdrop.
- A control: a bare WPF window from PowerShell (no WPF-UI, no WinForms) with the frame extended and the same attribute
  set shows the same flat #202020. The same window with Acrylic (3) shows the windows behind it, blurred.
- The user's wallpaper is a solid #111111 picture. Mica tints the wallpaper, so over a flat grey it's a flat colour that
  matches the fallback. I didn't change the wallpaper to prove it, because it's the user's setting.
- To show that a material does render from the WinForms-hosted window, the sample was also run with
  `--backdrop acrylic`. DWM reads 3, and the capture shows the desktop behind it, blurred and tinted, in both themes.
- So: the window is set up exactly as a Mica window should be, and a WPF window hosted from WinForms renders a DWM
  material. Mica itself wasn't seen to tint, because there's nothing to tint here. It's worth a look on a machine with a
  colourful wallpaper.

**WPF-UI's ApplicationThemeManager does reset the first window's backdrop.** The first WPF window becomes
`Application.MainWindow`. On a theme switch, `ThemeService.Refresh` calls `ApplicationThemeManager.Apply(theme,
WindowBackdropType.None, ...)`, and that sets the main window's backdrop to none. A `ThemeService.Changed` handler
subscribed before WpfHost's reads DWMSBT 1 (none) at that point. WpfHost's own handler then puts it back. After the switch
it reads 2 (Mica), or 3 (Acrylic) for an Acrylic window, the background is transparent, and `WindowBackdropType` matches
the request. The end state is right, but the main window may flash without its material for a frame on a theme change.
A later task could avoid it by passing the window's backdrop, or by keeping `Application.MainWindow` null.

## Screenshots

`dotnet run --project tools/Screenshots -- --wpf <folder>` renders each WPF window with `ShootWpf`, in both themes, at
100%, 150% and 200% (RenderTargetBitmap at 96, 144 and 192 dpi), as `<name>-light.png`, `<name>-light@150.png`,
`<name>-light@200.png` and the same for dark. It refuses docs/images until T18.
- `ShootWpf` shows the window on the plain bg token (Backdrop.None), because RenderTargetBitmap can't capture Mica or
  Acrylic. It captures the client area, including a FluentWindow's title bar, but not the DWM frame or shadow.
- The six sample pictures (560×600, 840×900 and 1120×1200) were looked at. There's no clipping at any scale.
- Fix round 1: the avatar follows the mockup (Light: a circle with one letter, 28 px, or 44 px with
  `local:Avatar.Size="Large"`; Dark: a 10 or 14 px rounded square with no letter), and "Start with Windows" is a
  `ToggleRow`, now a WPF-UI ToggleSwitch row. The switch's "on" colour in Dark is WPF-UI's light accent variant (a peach,
  from our #d9734a): WPF-UI's own control template, not one of our styles.

## Test

`PublishedTray_StartsAndShowsSampleWindow_InBothThemes` (WpfFoundationTests, `[Trait("Category","Publish")]`) publishes
the tray single-file to a temp folder and runs `--sample-window light` and `dark`. Each must exit 0 within 15 s, which
needs the typed text to arrive. It runs only with `CLAUDEROO_PUBLISH_TEST=1`, and passed (18 s). It's skipped otherwise.
Since fix round 1 it publishes from a copy of `src` (without bin and obj) in its temp folder, so it never touches the
shared obj folders. A global `BaseIntermediateOutputPath` was tried first and doesn't work: Core and Tray then share one
obj folder, and the files in the real `obj` folders get compiled as sources (duplicate assembly attributes).

## Other findings

- **Quitting the tray crashes at exit, on main too.** `Program.Main` disposes the `TrayContext` with `using`, and by
  then it has already been disposed once (the crash's stack is the `using`'s Dispose, and the poller's token source is
  already disposed: WinForms disposes the context when its thread exits). The second `Dispose` throws in `UsagePoller.Dispose`
  (`CancellationTokenSource.Cancel` after `Dispose`), so the process ends with an unhandled ObjectDisposedException
  (exit code 0xE0434352, and about 5 s of Windows Error Reporting). The first measuring runs hit it on both builds. The
  measuring switch no longer disposes twice. **Fixed in fix round 1** (its own commit, so it can go to main):
  TrayContext.Dispose and UsagePoller.Dispose are safe to call twice, and Main no longer has the `using` (a test shows
  Application.Run disposes the context).
- **The measuring tray doesn't touch the user's environment or credentials** (checked in fix round 1). Of the
  `IEnvStore` uses, only `SetDefault`, rename and uninstall write, and the measuring tray, with no profiles and no
  auto-switch, does none of them. The other uses (`Status`, Doctor, init) only read `CLAUDE_CONFIG_DIR`. To be sure, the
  isolated tray now gets an in-memory `MemoryEnvStore` instead of `WindowsEnvStore`, so it reads and writes nothing in
  the user's environment. Credentials are files in each profile's folder; the throwaway home has no profiles, and
  nothing in the tray uses the Windows credential store. The rest was already isolated: paths, the log and the Windows
  Terminal fragment are in the throwaway home; the named manage and restart events aren't opened; the launcher hotkey
  is off in its config. The update check (after 60 s) and the running-sessions count (after 15 s) never start, because
  the measurement exits sooner.
