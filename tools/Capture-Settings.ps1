<#
.SYNOPSIS
  Screenshots of the real Settings window (each page, chosen theme/language) for review.
.DESCRIPTION
  Copies a published app folder to a temp folder with a demo config.json and settings.json, starts
  "ChromeURLRouter.exe --settings", switches pages through UI Automation (navigation items only), captures the
  window and closes the process. Nothing else is clicked: Chrome is never launched, the user's config is never read.
  -HistoryDemo turns Link History on and writes synthetic example.* links, encrypted exactly like the app does
  (DPAPI CurrentUser with the app entropy), into the temp folder only.
  -ManyProfiles adds four more demo clients to check that profile chips wrap to a new line.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$AppFolder,
    [string]$Language = 'en',
    [string]$Theme = 'light',
    [switch]$HistoryDemo,
    [switch]$ManyProfiles,
    [string]$Output = (Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts\settings-screens.png')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
if (-not ('SettingsCapture' -as [type])) {
    Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class SettingsCapture {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT rect, int size);
    public static RECT Bounds(IntPtr hwnd) { RECT r; DwmGetWindowAttribute(hwnd, 9, out r, Marshal.SizeOf(typeof(RECT))); return r; }
}
'@
}
[void][SettingsCapture]::SetThreadDpiAwarenessContext([IntPtr]::new(-4))

$work = Join-Path ([IO.Path]::GetTempPath()) ('router-settings-' + [guid]::NewGuid().ToString('N'))
Copy-Item -LiteralPath $AppFolder -Destination $work -Recurse
Set-Content -LiteralPath (Join-Path $work 'config.json') -Encoding utf8 -Value @'
{"schemaVersion":4,"defaultTarget":"Ask","rules":[
  {"domain":"example.com","target":"Personal","scope":"Exact"},
  {"domain":"mail.example.com","target":"Personal","scope":"Exact"},
  {"domain":"work.example.org","target":"Work","scope":"Subdomains"},
  {"domain":"hr.example.org","target":"Work","scope":"Exact"},
  {"domain":"alpha.example.net","target":"client-0123456789abcdef0123456789abcdef","scope":"Subdomains"},
  {"domain":"support.beta.example.io","target":"client-0123456789abcdef0123456789abcdef","scope":"Exact"},
  {"domain":"beta.example.io","target":"client-fedcba9876543210fedcba9876543210","scope":"Subdomains"},
  {"domain":"gamma.example.co","target":"client-00112233445566778899aabbccddeeff","scope":"Subdomains"}],
 "profiles":[{"id":"Personal","name":"Personal","color":"#375C41"},
             {"id":"Work","name":"Work","color":"#005C96","dataDirectory":"Chrome-Work"},
             {"id":"client-0123456789abcdef0123456789abcdef","name":"Client Alpha","color":"#A6192D"},
             {"id":"client-fedcba9876543210fedcba9876543210","name":"Client Beta","color":"#6B4FA0"},
             {"id":"client-00112233445566778899aabbccddeeff","name":"Client Gamma","color":"#8A5A00","archived":true}]}
'@
if ($ManyProfiles) {
    $configPath = Join-Path $work 'config.json'
    $extra = @('Client Delta|#0E7C86|client-a0000000000000000000000000000001', 'Client Epsilon|#B4009E|client-a0000000000000000000000000000002',
               'Client Zeta|#5C6B00|client-a0000000000000000000000000000003', 'Client Eta with a long name|#2D7D9A|client-a0000000000000000000000000000004') |
        ForEach-Object { $n, $c, $i = $_ -split '\|'; ",{""id"":""$i"",""name"":""$n"",""color"":""$c""}" }
    $json = (Get-Content -LiteralPath $configPath -Raw).TrimEnd()
    Set-Content -LiteralPath $configPath -Encoding utf8 -Value ($json.Substring(0, $json.Length - 2) + ($extra -join '') + ']}')
}Set-Content -LiteralPath (Join-Path $work 'settings.json') -Encoding utf8 -Value ("{""language"":""$Language"",""theme"":""$Theme"",""chooserStyle"":""minimal"",""showNames"":true,""historyEnabled"":$(if ($HistoryDemo) { 'true' } else { 'false' })}")
if ($HistoryDemo) {
    Add-Type -AssemblyName System.Security
    $entropy = [Text.Encoding]::UTF8.GetBytes('ChromeURLRouter.LinkHistory.v1')
    $now = [DateTimeOffset]::UtcNow
    $demo = @(
        @('Personal', 2, 'https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?url=https%3A%2F%2Fcode.example.dev%2Forg%2Fproject&locale=en-us'),
        @('Personal', 5, 'https://news.example.com/world/2026/11/25/story'),
        @('Personal', 70, 'https://mail.example.com/inbox?folder=1'),
        @('Work', 12, 'https://work.example.org/wiki/onboarding'),
        @('Work', 95, 'https://hr.example.org/leave/request?id=42'),
        @('Work', 1500, 'https://work.example.org/dashboard'),
        @('client-0123456789abcdef0123456789abcdef', 30, 'https://alpha.example.net/projects/q4-plan'),
        @('client-0123456789abcdef0123456789abcdef', 1550, 'https://support.beta.example.io/tickets/1234'),
        @('client-fedcba9876543210fedcba9876543210', 3000, 'https://beta.example.io/reports/weekly'),
        @('client-00112233445566778899aabbccddeeff', 4400, 'https://gamma.example.co/archive/2026'),
        @('client-99999999999999999999999999999999', 5800, 'https://old-client.example.dev/portal'))
    foreach ($group in ($demo | Group-Object { $_[0] })) {
        $entries = @($group.Group | ForEach-Object { @{ t = $now.AddMinutes(-$_[1]).ToUnixTimeMilliseconds(); u = $_[2] } } | Sort-Object { $_.t })
        $json = ConvertTo-Json -Compress -Depth 4 @{ v = 1; profile = $group.Name; entries = $entries }
        $bytes = [Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($json), $entropy, 'CurrentUser')
        $dir = Join-Path $work ('history\' + $group.Name)
        New-Item -ItemType Directory -Force $dir | Out-Null
        [IO.File]::WriteAllBytes((Join-Path $dir ($now.UtcDateTime.ToString('yyyy-MM') + '.dat')), $bytes)
    }
}

$shots = @()
$p = Start-Process -FilePath (Join-Path $work 'ChromeURLRouter.exe') -ArgumentList '--settings' -PassThru
try {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do { Start-Sleep -Milliseconds 100; $p.Refresh() } while ($p.MainWindowHandle -eq [IntPtr]::Zero -and $sw.ElapsedMilliseconds -lt 15000 -and -not $p.HasExited)
    if ($p.HasExited) { throw "Settings exited with code $($p.ExitCode)" }
    Start-Sleep -Milliseconds 1500
    $window = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
    $items = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
    $nav = @($items | Where-Object { $_.Current.ClassName -eq 'Microsoft.UI.Xaml.Controls.NavigationViewItem' })
    if ($nav.Count -eq 0) { $nav = @($items) }
    foreach ($item in $nav) {
        $name = $item.Current.Name
        $pattern = $null
        if ($item.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pattern)) { $pattern.Select() }
        elseif ($item.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) { $pattern.Invoke() }
        Start-Sleep -Milliseconds 1200
        [void][SettingsCapture]::SetForegroundWindow($p.MainWindowHandle)
        Start-Sleep -Milliseconds 300
        $r = [SettingsCapture]::Bounds($p.MainWindowHandle)
        $bmp = New-Object System.Drawing.Bitmap ($r.Right - $r.Left), ($r.Bottom - $r.Top)
        $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($r.Left, $r.Top, 0, 0, $bmp.Size); $g.Dispose()
        "{0,-28} {1}x{2}" -f $name, $bmp.Width, $bmp.Height
        $shots += @{ Label = $name; Bitmap = $bmp }
    }
}
finally {
    if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }
    Start-Sleep -Milliseconds 800
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}

$scale = if ($shots.Count -gt 3) { 0.5 } else { 0.62 }; $gap = 24; $labelHeight = 34
[int]$width = ($shots | ForEach-Object { [int]($_.Bitmap.Width * $scale) } | Measure-Object -Sum).Sum + $gap * ($shots.Count + 1)
[int]$height = ($shots | ForEach-Object { [int]($_.Bitmap.Height * $scale) } | Measure-Object -Maximum).Maximum + $labelHeight + $gap * 2
$canvas = [System.Drawing.Bitmap]::new($width, $height)
$g = [System.Drawing.Graphics]::FromImage($canvas)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g.Clear([System.Drawing.Color]::FromArgb(225, 225, 225))
$font = New-Object System.Drawing.Font 'Segoe UI Semibold', 12
$x = $gap
foreach ($shot in $shots) {
    $w = [int]($shot.Bitmap.Width * $scale); $h = [int]($shot.Bitmap.Height * $scale)
    $g.DrawString($shot.Label, $font, [System.Drawing.Brushes]::Black, $x, $gap - 8)
    $g.DrawImage($shot.Bitmap, $x, $gap + $labelHeight, $w, $h)
    $x += $w + $gap
    $shot.Bitmap.Dispose()
}
$g.Dispose(); $canvas.Save($Output, [System.Drawing.Imaging.ImageFormat]::Png); $canvas.Dispose()
"Saved $Output"
