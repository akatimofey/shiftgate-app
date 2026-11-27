<#
.SYNOPSIS
  Screenshots of the real ChromeURLRouter.exe chooser (Standard/Minimal, light/dark, en/uk) for review.
.DESCRIPTION
  Copies a published app folder to a temp folder, writes a demo config.json WITHOUT rules (default Ask) and a
  settings.json per variant, starts the EXE with a demo URL so the chooser appears, captures the window and kills
  the process before anything is chosen. Chrome is never launched; the user's config is never read.
  Also reports how long the chooser takes to become visible.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$AppFolder,
    [string]$Output = (Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts\chooser-screens.png')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
if (-not ('RouterCapture' -as [type])) {
    Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class RouterCapture {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT rect, int size);
    public static RECT Bounds(IntPtr hwnd) { RECT r; DwmGetWindowAttribute(hwnd, 9, out r, Marshal.SizeOf(typeof(RECT))); return r; }
}
'@
}
[void][RouterCapture]::SetThreadDpiAwarenessContext([IntPtr]::new(-4))

$work = Join-Path ([IO.Path]::GetTempPath()) ('router-capture-' + [guid]::NewGuid().ToString('N'))
Copy-Item -LiteralPath $AppFolder -Destination $work -Recurse
Set-Content -LiteralPath (Join-Path $work 'config.json') -Encoding utf8 -Value @'
{"schemaVersion":4,"defaultTarget":"Ask","rules":[],
 "profiles":[{"id":"Personal","name":"Personal","color":"#375C41"},
             {"id":"Work","name":"Work","color":"#005C96","dataDirectory":"Chrome-Work"},
             {"id":"client-0123456789abcdef0123456789abcdef","name":"Client Alpha","color":"#A6192D"},
             {"id":"client-fedcba9876543210fedcba9876543210","name":"Client Beta","color":"#6B4FA0"}]}
'@

$variants = @(
    @{ Label = 'Standard · light · en'; Settings = '{"language":"en","theme":"light","chooserStyle":"standard","showNames":true}'; Url = 'https://docs.example.com/reports/2026/q3?token=demo' },
    @{ Label = 'Standard · dark · uk · look-alike'; Settings = '{"language":"uk","theme":"dark","chooserStyle":"standard","showNames":true}'; Url = 'https://xn--80ak6aa92e.com/login' },
    @{ Label = 'Minimal · light · en'; Settings = '{"language":"en","theme":"light","chooserStyle":"minimal","showNames":true}'; Url = 'https://reports.quarterly-review.docs.example.com/q3' },
    @{ Label = 'Minimal · dark · uk · icons only · Safe Links'; Settings = '{"language":"uk","theme":"dark","chooserStyle":"minimal","showNames":false,"showSafeLinksNote":false}'; Url = 'https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?url=https%3A%2F%2Fcode.example.dev%2Forg%2Fproject&locale=en-us' },
    @{ Label = 'Standard · light · en · Teams Safe Links'; Settings = '{"language":"en","theme":"light","chooserStyle":"standard","showNames":true}'; Url = 'https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?url=https%3A%2F%2Fcode.example.dev%2Forg%2Fproject&locale=en-us' }
)
$shots = @()
try {
    foreach ($v in $variants) {
        Set-Content -LiteralPath (Join-Path $work 'settings.json') -Encoding utf8 -Value $v.Settings
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $p = Start-Process -FilePath (Join-Path $work 'ChromeURLRouter.exe') -ArgumentList $v.Url -PassThru
        do { Start-Sleep -Milliseconds 5; $p.Refresh() } while (($p.MainWindowHandle -eq [IntPtr]::Zero -or -not [RouterCapture]::IsWindowVisible($p.MainWindowHandle)) -and $sw.ElapsedMilliseconds -lt 10000 -and -not $p.HasExited)
        $visible = $sw.ElapsedMilliseconds
        if ($p.HasExited) { throw "Router exited (code $($p.ExitCode)) before showing the chooser for: $($v.Label)" }
        Start-Sleep -Milliseconds 1200
        $r = [RouterCapture]::Bounds($p.MainWindowHandle)
        $bmp = New-Object System.Drawing.Bitmap ($r.Right - $r.Left), ($r.Bottom - $r.Top)
        $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($r.Left, $r.Top, 0, 0, $bmp.Size); $g.Dispose()
        Stop-Process -Id $p.Id -Force
        "{0,-48} visible after {1,4} ms, {2}x{3}" -f $v.Label, $visible, $bmp.Width, $bmp.Height
        $shots += @{ Label = $v.Label; Bitmap = $bmp }
    }
}
finally {
    Get-Process ChromeURLRouter -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$work*" } | Stop-Process -Force
    Start-Sleep -Milliseconds 500
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}

$gap = 32; $labelHeight = 40
[int]$width = ($shots | ForEach-Object { $_.Bitmap.Width } | Measure-Object -Sum).Sum + $gap * ($shots.Count + 1)
[int]$height = ($shots | ForEach-Object { $_.Bitmap.Height } | Measure-Object -Maximum).Maximum + $labelHeight + $gap * 2
$canvas = [System.Drawing.Bitmap]::new($width, $height)
$g = [System.Drawing.Graphics]::FromImage($canvas)
$g.Clear([System.Drawing.Color]::FromArgb(225, 225, 225))
$font = New-Object System.Drawing.Font 'Segoe UI Semibold', 13
$x = $gap
foreach ($shot in $shots) {
    $g.DrawString($shot.Label, $font, [System.Drawing.Brushes]::Black, $x, $gap - 6)
    $g.DrawImage($shot.Bitmap, $x, $gap + $labelHeight)
    $x += $shot.Bitmap.Width + $gap
    $shot.Bitmap.Dispose()
}
$g.Dispose(); $canvas.Save($Output, [System.Drawing.Imaging.ImageFormat]::Png); $canvas.Dispose()
"Saved $Output"
