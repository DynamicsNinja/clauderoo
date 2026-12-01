<#
.SYNOPSIS
  Regenerates the shortcut-icon picture assets (SVG sources and transparent PNGs).

.DESCRIPTION
  SOURCE OF TRUTH: PICS in tools/shortcut-icons/drafts.py. This script regenerates
  src/Clauderoo.Tray/Icons/Shortcut/svg/<id>.svg from it (the SVGs are derived, do not hand-edit),
  then renders src/Clauderoo.Tray/Icons/Shortcut/png/<id>-<size>.png for sizes 16, 24, 32, 48, 256
  with headless Edge on a transparent background.

  PNG CONTRACT (the composer depends on this):
    Each PNG contains ONLY the white picture on a transparent background. It is a square image of
    side <size>. The picture is ALREADY POSITIONED where it belongs on the clauderoo two-square
    icon: the hybrid() transform  translate(-7 7) scale(.9) translate(3.5 3.5)  in the 64-unit box
    is baked in. So the composer draws the two coloured squares (back x18 y4 42x42 rx9 at 45 %
    opacity, front x4 y18 42x42 rx9, scaled from 64 units to the canvas) and then simply draws the
    PNG at (0, 0, size, size) over the whole canvas at 1:1. No further scaling or offset.
    The plain SVGs are the untransformed 64x64 pictures.

  Usage:  pwsh/powershell -File tools/shortcut-icons/render.ps1
  Needs:  python (3.x) and Microsoft Edge at the path below.
#>
$ErrorActionPreference = 'Stop'
$edge = 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$svgDir = Join-Path $root 'src\Clauderoo.Tray\Icons\Shortcut\svg'
$pngDir = Join-Path $root 'src\Clauderoo.Tray\Icons\Shortcut\png'
$drafts = Join-Path $PSScriptRoot 'drafts.py'
$sizes = 16, 24, 32, 48, 256
$transform = 'translate(-7 7) scale(.9) translate(3.5 3.5)'
New-Item -ItemType Directory -Force $svgDir, $pngDir | Out-Null

# 1. SVGs from drafts.py (only its definitions; the rest of the file builds an HTML page).
$py = @'
import sys, pathlib
src = pathlib.Path(sys.argv[1]).read_text(encoding="utf-8")
ns = {}
exec(src.split("def circle_pic")[0].replace("import sys", ""), ns)
out = pathlib.Path(sys.argv[2])
for name, body in ns["PICS"]:
    (out / (name.lower() + ".svg")).write_text(
        '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64" width="64" height="64">' + body + '</svg>\n',
        encoding="utf-8")
'@
$pyFile = Join-Path ([IO.Path]::GetTempPath()) 'clauderoo-gensvg.py'
Set-Content $pyFile $py -Encoding utf8
& python -I $pyFile $drafts $svgDir
if ($LASTEXITCODE -ne 0) { throw 'SVG generation failed' }

# 2. PNGs.
Add-Type -AssemblyName System.Drawing
$tmp = Join-Path ([IO.Path]::GetTempPath()) 'clauderoo-render'
$profileDir = Join-Path ([IO.Path]::GetTempPath()) 'clauderoo-edge-profile'  # own profile: never touches the user's running Edge
New-Item -ItemType Directory -Force $tmp | Out-Null
try {
foreach ($svg in Get-ChildItem $svgDir -Filter *.svg) {
    $id = $svg.BaseName
    $inner = (Get-Content $svg.FullName -Raw) -replace '^<svg[^>]*>', '' -replace '</svg>\s*$', ''
    foreach ($n in $sizes) {
        # Thicker strokes at small sizes so 16/24 px stay legible (3.2 units is under 1 px at 16 px).
        # The CSS rule below deliberately overrides EVERY element's own stroke-width (optical sizing per output size),
        # so a stroke-width written into an SVG is ignored here.
        $sw = switch ($n) { 16 { 5.2 } 24 { 4 } default { 3.2 } }
        $html = "<!doctype html><html><style>path,circle,ellipse,rect{stroke-width:$sw}</style><body style=`"margin:0;background:transparent;overflow:hidden`">" +
                "<svg xmlns=`"http://www.w3.org/2000/svg`" viewBox=`"0 0 64 64`" width=`"$n`" height=`"$n`" style=`"display:block`">" +
                "<g transform=`"$transform`">$inner</g></svg></body></html>"
        $page = Join-Path $tmp "$id-$n.html"
        $shot = Join-Path $tmp "$id-$n.png"
        Set-Content $page $html -Encoding utf8
        Remove-Item $shot -ErrorAction SilentlyContinue
        # Edge enforces a minimum window width, so shoot a 512 window and crop the top-left n x n.
        & $edge --headless --disable-gpu --user-data-dir=$profileDir --hide-scrollbars --force-device-scale-factor=1 `
            --default-background-color=00000000 --window-size=512,512 "--screenshot=$shot" `
            ([Uri]$page).AbsoluteUri | Out-Null
        $deadline = (Get-Date).AddSeconds(20)
        while (-not (Test-Path $shot) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 100 }
        # The file can appear before Edge has finished writing it: retry loading it (bounded) instead of a fixed sleep.
        $full = $null
        for ($try = 0; $try -lt 50 -and -not $full; $try++) {
            try { $full = [Drawing.Bitmap]::FromFile($shot) }
            catch { Start-Sleep -Milliseconds 100 }
        }
        if (-not $full) { throw "Could not load the screenshot $shot" }
        $crop = $full.Clone((New-Object Drawing.Rectangle 0, 0, $n, $n), [Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $full.Dispose()
        $crop.Save((Join-Path $pngDir "$id-$n.png"), [Drawing.Imaging.ImageFormat]::Png)
        $crop.Dispose()
    }
    Write-Host "rendered $id"
}
}
finally {
    # Temp files only; never touches any running Edge.
    Remove-Item $tmp, $profileDir, $pyFile -Recurse -Force -ErrorAction SilentlyContinue
}
