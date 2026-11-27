<#
.SYNOPSIS
  Generates the ShiftGate brand assets from one geometry: the application icon (src/Router.Desktop/Assets/AppIcon.ico,
  file name kept for compatibility), the SVG source and PNG assets in assets/branding. Deterministic, local only,
  no downloads, no dependencies beyond System.Drawing.

.DESCRIPTION
  Mark: a six-speed H-pattern gear selector (owner's reference, 26.11.2026). Graphite tile, light grey gate (three
  slots joined by the neutral bar), orange accent for the selected route (neutral centre to the right slot, up to the
  knob). 256-unit design grid, the same coordinates
  in the SVG and in every bitmap; at 24 px and below strokes and the knob are slightly heavier so the mark stays
  legible. The icons of the user's browser environments are separate and not touched.

.PARAMETER PreviewFolder
  Optional folder for PNG previews of every icon size (review only, not committed).
#>
[CmdletBinding()]
param(
    [string]$PreviewFolder
)

$ErrorActionPreference = 'Stop'
$repo = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) '..'
$repo = [IO.Path]::GetFullPath($repo)
$iconPath = Join-Path $repo 'src\Router.Desktop\Assets\AppIcon.ico'
# High-resolution PNG for large in-app images (About): an ICO frame scaled up in WinUI looks blurred.
$logoPath = Join-Path $repo 'src\Router.Desktop\Assets\AppLogo.png'
$branding = Join-Path $repo 'assets\branding'
Add-Type -AssemblyName System.Drawing

$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256
$Graphite1 = '#3A3F45'; $Graphite2 = '#1F2226'; $Gate = '#C8CDD3'; $Accent = '#FF7A1A'
# Design grid 256: tile 8..248 (radius 0.22 of the tile), slots x 68, 128 and 188 from y 64 to 192, neutral bar y 128.
$Slots = @(68, 128, 188); $Top = 64; $Bottom = 192; $Neutral = 128; $Centre = 128; $Right = 188

function ConvertTo-Color([string]$hex) { [System.Drawing.ColorTranslator]::FromHtml($hex) }
function New-RoundedRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}
function Get-Metrics([int]$size) {
    $small = $size -le 24
    return @{ Stroke = $(if ($small) { 30.0 } else { 24.0 }); Knob = $(if ($small) { 36.0 } else { 30.0 }) }
}

# Draws the mark into a square of $px pixels at ($x0, $y0) of an existing Graphics.
function Draw-Mark([System.Drawing.Graphics]$g, [single]$x0, [single]$y0, [single]$px, [int]$metricsSize) {
    $k = $px / 256.0
    $m = Get-Metrics $metricsSize
    $margin = [single](8 * $k); $tile = [single](240 * $k)
    $rect = New-Object System.Drawing.RectangleF(($x0 + $margin), ($y0 + $margin), $tile, $tile)
    $path = New-RoundedRect ($x0 + $margin) ($y0 + $margin) $tile $tile ([single](52.8 * $k))
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, (ConvertTo-Color $Graphite1), (ConvertTo-Color $Graphite2), [single]45)
    $g.FillPath($brush, $path)
    # Thin lighter rim: keeps the tile edge visible on a dark taskbar.
    $rim = New-Object System.Drawing.Pen((ConvertTo-Color '#5A6068'), [single][Math]::Max(1.0, 4 * $k))
    $g.DrawPath($rim, $path)
    $rim.Dispose()
    function P([double]$x, [double]$y) { New-Object System.Drawing.PointF(($x0 + $x * $k), ($y0 + $y * $k)) }
    $width = [single]($m.Stroke * $k)
    foreach ($color in @($Gate, $Accent)) {
        $pen = New-Object System.Drawing.Pen((ConvertTo-Color $color), $width)
        $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round; $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
        if ($color -eq $Gate) {
            foreach ($x in $Slots) { $g.DrawLine($pen, (P $x $Top), (P $x $Bottom)) }
            $g.DrawLine($pen, (P $Slots[0] $Neutral), (P $Right $Neutral))
        }
        else {
            $g.DrawLines($pen, [System.Drawing.PointF[]]@((P $Centre $Neutral), (P $Right $Neutral), (P $Right $Top)))
        }
        $pen.Dispose()
    }
    $r = [single]($m.Knob * $k); $c = P $Right $Top
    $knob = New-Object System.Drawing.SolidBrush((ConvertTo-Color $Accent))
    $g.FillEllipse($knob, $c.X - $r, $c.Y - $r, 2 * $r, 2 * $r)
    $knob.Dispose(); $brush.Dispose(); $path.Dispose()
}
function New-Canvas([int]$w, [int]$h) {
    $bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    $g.Clear([System.Drawing.Color]::Transparent)
    return @{ Bitmap = $bmp; Graphics = $g }
}

# --- ICO -------------------------------------------------------------------------------------------------------
$frames = foreach ($size in $sizes) {
    $c = New-Canvas $size $size
    Draw-Mark $c.Graphics 0 0 $size $size
    $ms = New-Object System.IO.MemoryStream
    $c.Bitmap.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($PreviewFolder) {
        New-Item -ItemType Directory -Force $PreviewFolder | Out-Null
        $c.Bitmap.Save((Join-Path $PreviewFolder "icon-$size.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    }
    $c.Graphics.Dispose(); $c.Bitmap.Dispose()
    [pscustomobject]@{ Size = $size; Bytes = $ms.ToArray() }
}
# ICO container with PNG-compressed frames (Windows Vista and later, incl. the resource compiler).
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter($out)
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
    $dim = if ($f.Size -ge 256) { 0 } else { $f.Size }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$f.Bytes.Length); $w.Write([uint32]$offset)
    $offset += $f.Bytes.Length
}
foreach ($f in $frames) { $w.Write($f.Bytes) }
$w.Flush()
[System.IO.File]::WriteAllBytes($iconPath, $out.ToArray())
Write-Output "Wrote $iconPath ($($out.Length) bytes, sizes: $($sizes -join ', '))"

# --- SVG source (same geometry) --------------------------------------------------------------------------------
New-Item -ItemType Directory -Force $branding | Out-Null
$svg = @"
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="256" height="256" role="img" aria-label="ShiftGate">
  <title>ShiftGate</title>
  <defs>
    <linearGradient id="tile" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0" stop-color="$Graphite1"/>
      <stop offset="1" stop-color="$Graphite2"/>
    </linearGradient>
  </defs>
  <rect x="8" y="8" width="240" height="240" rx="52.8" fill="url(#tile)" stroke="#5A6068" stroke-width="4"/>
  <g fill="none" stroke-width="24" stroke-linecap="round" stroke-linejoin="round">
    <path d="M$($Slots[0]) $($Top)V$($Bottom)M$($Slots[1]) $($Top)V$($Bottom)M$($Slots[2]) $($Top)V$($Bottom)M$($Slots[0]) $($Neutral)H$($Right)" stroke="$Gate"/>
    <path d="M$($Centre) $($Neutral)H$($Right)V$($Top)" stroke="$Accent"/>
  </g>
  <circle cx="$($Right)" cy="$($Top)" r="30" fill="$Accent"/>
</svg>
"@
[IO.File]::WriteAllText((Join-Path $branding 'shiftgate.svg'), ($svg -replace "`r`n", "`n"), (New-Object Text.UTF8Encoding $false))

# --- PNG assets: icon 512, social preview 1280x640 (GitHub) ----------------------------------------------------
$c = New-Canvas 512 512
Draw-Mark $c.Graphics 0 0 512 512
$c.Bitmap.Save((Join-Path $branding 'shiftgate-512.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$c.Bitmap.Save($logoPath, [System.Drawing.Imaging.ImageFormat]::Png)
$c.Graphics.Dispose(); $c.Bitmap.Dispose()
$c = New-Canvas 1024 1024
Draw-Mark $c.Graphics 0 0 1024 1024
$c.Bitmap.Save((Join-Path $branding 'shiftgate-1024.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$c.Graphics.Dispose(); $c.Bitmap.Dispose()

$c = New-Canvas 1280 640
$g = $c.Graphics
$g.Clear((ConvertTo-Color '#1B1E22'))
Draw-Mark $g 120 192 256 256
$white = New-Object System.Drawing.SolidBrush((ConvertTo-Color '#F2F4F6'))
$grey = New-Object System.Drawing.SolidBrush((ConvertTo-Color '#AEB4BB'))
$orange = New-Object System.Drawing.SolidBrush((ConvertTo-Color $Accent))
$title = New-Object System.Drawing.Font('Segoe UI Semibold', 96, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$slogan = New-Object System.Drawing.Font('Segoe UI', 40, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$short = New-Object System.Drawing.Font('Segoe UI Semibold', 30, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$g.DrawString('ShiftGate', $title, $white, 430, 196)
$g.DrawString('Every link in the right gear.', $slogan, $grey, 436, 322)
$g.DrawString('Browser & profile selector for Windows', $short, $orange, 438, 392)
$c.Bitmap.Save((Join-Path $branding 'shiftgate-social.png'), [System.Drawing.Imaging.ImageFormat]::Png)
foreach ($o in $white, $grey, $orange, $title, $slogan, $short) { $o.Dispose() }
$g.Dispose(); $c.Bitmap.Dispose()
Write-Output "Wrote $branding (shiftgate.svg, shiftgate-512.png, shiftgate-1024.png, shiftgate-social.png) and $logoPath"
