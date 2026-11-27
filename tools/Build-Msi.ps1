<#
.SYNOPSIS
  Builds the ShiftGate MSI (formerly Chrome URL Router; v0.7, docs/installation.md). Developer tool: end users need neither PowerShell nor
  .NET SDK nor WiX.

.DESCRIPTION
  1. Native AOT publish of src/Router.Desktop to artifacts\app-aot (skip with -SkipPublish).
  2. Staging in artifacts\msi-stage: the publish output without PDBs, plus LICENSE.txt (from LICENSE) and
     THIRD_PARTY_NOTICES.txt, which must match tools\New-ThirdPartyNotices.ps1 for the resolved packages. Refuses
     user data (config.json, settings.json, seed.json, windows-integration.json, history, icons, shortcuts, *.dat)
     instead of silently dropping it.
     The staged EXE must pass --package-self-test (the check the MSI runs; it touches no file).
  3. AppFiles.wxs: one component per folder with an HKCU key path (per-user ICE38) and RemoveFolder (ICE64);
     ids are derived from the relative path, so they are stable between builds.
  3b. Installer bitmaps (M5): the WiX UI banner (493x58) and dialog background (493x312) drawn from
     src\Router.Desktop\Assets\AppIcon.ico into artifacts\msi-obj, so the standard WiX dialogs show the app icon.
  4. MSI version from the SemVer in Directory.Build.props (tools/ShiftGateVersion.ps1): build = PATCH*1000 + STAGE + N
     (dev 0, alpha 100, beta 300, rc 500, stable 900), so 0.8.0-alpha.1 is 0.8.101. Windows Installer compares only
     the first three fields. The EXE FileVersion must be the same number + ".0", otherwise the build stops.
     ProductCode is derived from UpgradeCode and version: a rebuild of the same version keeps its ProductCode, so it
     cannot be installed twice side by side. A version is never reused for different content once distributed.
  5. dotnet build installer\Router.Installer.wixproj (WiX 7).
  6. ICE validation (all ICEs except ICE91, see Router.Installer.wixproj). WiX copies File.Language from each file's
     version resource. A few Windows App SDK files list correct languages that ICE03 rejects (its LCID table predates
     gd-GB, mi-NZ, ug-CN) or more languages than the column holds. For exactly the rows ICE03 reports, File.Language
     becomes the first language of the list, or 0 (neutral) for a single language unknown to ICE03; it only matters
     when two files have the same version. Then the database is validated again (ICE60 requires a language, so the
     column is never emptied) and must pass. Any other ICE message fails the build.
  7. tools\Test-Msi.ps1.
  8. tools\New-ReleaseManifest.ps1: SHA256SUMS.txt and <msi name>.spdx.json next to the MSI.

.PARAMETER AcceptWixEula
  Required. States that the person running the build has read and accepts the WiX Toolset v7 terms (Open Source
  Maintenance Fee EULA, ID wix7, https://wixtoolset.org/osmf/). Acceptance is personal to whoever builds; the
  owner's acceptance (M-D1) does not cover other contributors or CI. Without it the build stops before WiX runs.

.PARAMETER DenylistPath
  Optional local file of strings that must not occur in the staged files or the MSI (one per line, # comments).
  Passed to Test-Msi; the strings are never printed. Keep the file outside the repository.

.PARAMETER NoUserConfigCheck
  Skip scanning for rule domains from the current user's config.json. All other MSI checks still run.

.PARAMETER NoHostIdentityCheck
  Skip scanning for the current user name and profile path. All other MSI checks still run.

.EXAMPLE
  pwsh -File tools\Build-Msi.ps1 -AcceptWixEula

.EXAMPLE
  pwsh -File tools\Build-Msi.ps1 -AcceptWixEula -NoUserConfigCheck -NoHostIdentityCheck
#>
[CmdletBinding()]
param(
    [switch]$AcceptWixEula,
    [string]$DenylistPath,
    [switch]$SkipPublish,
    [switch]$SkipTests,
    [switch]$NoUserConfigCheck,
    [switch]$NoHostIdentityCheck
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $AcceptWixEula) {
    throw ('Building the MSI uses WiX Toolset v7, whose terms (OSMF EULA, ID wix7, https://wixtoolset.org/osmf/) must be ' +
        'accepted by the person or organization running the build. Read them and pass -AcceptWixEula to accept.')
}
if ($DenylistPath -and -not (Test-Path -LiteralPath $DenylistPath -PathType Leaf)) { throw 'The denylist file does not exist.' }
. (Join-Path $PSScriptRoot 'ShiftGateVersion.ps1')

$UpgradeCode = '5CB3617A-1E14-4FEF-BE8C-4416C3805A02'
$repo = Split-Path $PSScriptRoot -Parent
$publish = Join-Path $repo 'artifacts\app-aot'
$stage = Join-Path $repo 'artifacts\msi-stage'
$work = Join-Path $repo 'artifacts\msi-obj'
$output = Join-Path $repo 'artifacts\msi'

function New-StableId([string]$prefix, [string]$text) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $hash = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text.ToLowerInvariant())) } finally { $sha.Dispose() }
    return $prefix + (-join ($hash[0..7] | ForEach-Object { $_.ToString('x2') }))
}

function New-NameGuid([string]$name) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $hash = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($name)) } finally { $sha.Dispose() }
    $bytes = [byte[]]$hash[0..15]
    $bytes[7] = ($bytes[7] -band 0x0F) -bor 0x50   # name-based GUID (version 5 layout)
    $bytes[8] = ($bytes[8] -band 0x3F) -bor 0x80   # RFC 4122 variant
    return ([guid]::new($bytes)).ToString('B').ToUpperInvariant()
}

function New-ProductCode([string]$version) { return New-NameGuid "ChromeURLRouter.ProductCode|$UpgradeCode|$version" }

# Folder components keep one GUID for the life of the product (WiX cannot derive one for a component with files and a
# registry key path). Their file sets may change between versions: the major upgrade removes the old version
# completely before installing the new one, so no component is shared between versions.
function New-ComponentGuid([string]$relative) { return New-NameGuid ("ChromeURLRouter.Component|$UpgradeCode|" + $relative.ToLowerInvariant()) }

function Get-Escaped([string]$text) { return [Security.SecurityElement]::Escape($text) }

# 1. Publish
if (-not $SkipPublish) {
    Write-Host 'Publish (Native AOT)'
    & dotnet publish (Join-Path $repo 'src\Router.Desktop') -c Release -r win-x64 --self-contained true -o $publish
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }
}
$exe = Join-Path $publish 'ChromeURLRouter.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "No published ChromeURLRouter.exe in $publish." }

# 2. Stage
$forbidden = @('config.json', 'settings.json', 'seed.json', 'windows-integration.json')
$forbiddenFolders = @('history', 'icons', 'shortcuts')
foreach ($item in Get-ChildItem -LiteralPath $publish -Recurse -Force) {
    if ((-not $item.PSIsContainer -and ($forbidden -contains $item.Name -or $item.Extension -eq '.dat')) -or
        ($item.PSIsContainer -and $forbiddenFolders -contains $item.Name)) {
        throw "The publish folder contains user data or a data folder ($($item.Name)); refusing to package it."
    }
}
if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
Copy-Item -LiteralPath $publish -Destination $stage -Recurse
Get-ChildItem -LiteralPath $stage -Recurse -File -Filter '*.pdb' | Remove-Item -Force
# License and third-party notices are installed next to the EXE. The committed notices must be current.
& (Get-Process -Id $PID).Path -NoProfile -File (Join-Path $PSScriptRoot 'New-ThirdPartyNotices.ps1') -Check
if ($LASTEXITCODE -ne 0) { throw 'THIRD_PARTY_NOTICES.txt does not match the resolved packages.' }
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination (Join-Path $stage 'LICENSE.txt')
Copy-Item -LiteralPath (Join-Path $repo 'THIRD_PARTY_NOTICES.txt') -Destination (Join-Path $stage 'THIRD_PARTY_NOTICES.txt')
$stageRoot = (Resolve-Path -LiteralPath $stage).Path.TrimEnd('\')

# The staged EXE must pass the same package self-test the MSI runs (M3). It reads and writes no file, so running
# it here touches neither the staging folder nor any user data. Never run --init-config here: without a
# config.json beside the EXE it would resolve to the developer's own %LOCALAPPDATA%\ChromeURLRouter.
$selfTest = [Diagnostics.ProcessStartInfo]::new((Join-Path $stageRoot 'ChromeURLRouter.exe'))
$selfTest.UseShellExecute = $false
$selfTest.RedirectStandardOutput = $true
$selfTest.ArgumentList.Add('--package-self-test')
$process = [Diagnostics.Process]::Start($selfTest)
try {
    $stdout = $process.StandardOutput
    try {
        # Drain stdout while the process runs and use one deadline for both exit and end-of-stream.
        $readOutput = $stdout.ReadToEndAsync()
        $completed = [Threading.Tasks.Task]::WaitAll(@($process.WaitForExitAsync(), $readOutput), 60000)
        if (-not $completed) {
            if (-not $process.HasExited) { $process.Kill() }
            throw 'The staged EXE did not finish --package-self-test in 60 s.'
        }

        $selfTestOutput = $readOutput.GetAwaiter().GetResult().Trim()
        if ($process.ExitCode -ne 0) { throw "The staged EXE failed --package-self-test (exit $($process.ExitCode)): $selfTestOutput" }
        Write-Host "Staged EXE: $selfTestOutput"
    }
    finally { $stdout.Dispose() }
}
finally { $process.Dispose() }

# 3. AppFiles.wxs
function Write-DirectoryTree([System.Text.StringBuilder]$sb, [string]$path, [int]$indent) {
    foreach ($dir in Get-ChildItem -LiteralPath $path -Directory | Sort-Object Name) {
        $relative = $dir.FullName.Substring($stageRoot.Length + 1)
        [void]$sb.AppendLine((' ' * $indent) + "<Directory Id=`"$(New-StableId 'd_' $relative)`" Name=`"$(Get-Escaped $dir.Name)`">")
        Write-DirectoryTree $sb $dir.FullName ($indent + 2)
        [void]$sb.AppendLine((' ' * $indent) + '</Directory>')
    }
}
$sb = [System.Text.StringBuilder]::new()
[void]$sb.AppendLine('<?xml version="1.0" encoding="utf-8"?>')
[void]$sb.AppendLine('<!-- Generated by tools/Build-Msi.ps1 from artifacts\msi-stage. Do not edit. -->')
[void]$sb.AppendLine('<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">')
[void]$sb.AppendLine('  <Fragment>')
[void]$sb.AppendLine('    <DirectoryRef Id="INSTALLFOLDER">')
Write-DirectoryTree $sb $stageRoot 6
[void]$sb.AppendLine('    </DirectoryRef>')
[void]$sb.AppendLine('    <ComponentGroup Id="AppFiles">')
$folders = @($stageRoot) + @(Get-ChildItem -LiteralPath $stageRoot -Directory -Recurse | Sort-Object FullName | ForEach-Object { $_.FullName })
$fileCount = 0
foreach ($folder in $folders) {
    $relative = if ($folder -eq $stageRoot) { '' } else { $folder.Substring($stageRoot.Length + 1) }
    $directoryId = if ($relative -eq '') { 'INSTALLFOLDER' } else { New-StableId 'd_' $relative }
    $componentId = New-StableId 'c_' ('folder|' + $relative)
    $files = @(Get-ChildItem -LiteralPath $folder -File | Sort-Object Name)
    [void]$sb.AppendLine("      <Component Id=`"$componentId`" Directory=`"$directoryId`" Guid=`"$(New-ComponentGuid $relative)`">")
    [void]$sb.AppendLine("        <RegistryValue Root=`"HKCU`" Key=`"Software\ChromeURLRouter\Installer\Components`" Name=`"$componentId`" Type=`"integer`" Value=`"1`" KeyPath=`"yes`" />")
    if ($relative -ne '') {
        [void]$sb.AppendLine("        <RemoveFolder Id=`"$(New-StableId 'r_' $relative)`" On=`"uninstall`" />")
    }
    foreach ($file in $files) {
        $fileRelative = $file.FullName.Substring($stageRoot.Length + 1)
        [void]$sb.AppendLine("        <File Id=`"$(New-StableId 'f_' $fileRelative)`" Source=`"$(Get-Escaped $file.FullName)`" />")
        $fileCount++
    }
    [void]$sb.AppendLine('      </Component>')
}
[void]$sb.AppendLine('    </ComponentGroup>')
[void]$sb.AppendLine('  </Fragment>')
[void]$sb.AppendLine('</Wix>')
New-Item -ItemType Directory -Force -Path $work | Out-Null
$appFiles = Join-Path $work 'AppFiles.wxs'
[IO.File]::WriteAllText($appFiles, $sb.ToString(), [Text.UTF8Encoding]::new($false))

# 3b. Installer bitmaps from the app icon (standard WiX UI sizes; 24-bit BMP as the MSI Bitmap control expects).
Add-Type -AssemblyName System.Drawing
function New-InstallerBitmap([string]$path, [int]$width, [int]$height, [int]$iconSize, [int]$iconX, [int]$iconY, [string]$panelColor, [int]$panelWidth) {
    $iconPath = Join-Path $repo 'src\Router.Desktop\Assets\AppIcon.ico'
    $icon = [System.Drawing.Icon]::new($iconPath, 256, 256)
    $source = $icon.ToBitmap()
    $bitmap = [System.Drawing.Bitmap]::new($width, $height, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.Clear([System.Drawing.Color]::White)
        if ($panelWidth -gt 0) {
            $brush = [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml($panelColor))
            $graphics.FillRectangle($brush, 0, 0, $panelWidth, $height)
            $brush.Dispose()
        }
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $graphics.DrawImage($source, [System.Drawing.Rectangle]::new($iconX, $iconY, $iconSize, $iconSize))
        $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Bmp)
    }
    finally { $graphics.Dispose(); $bitmap.Dispose(); $source.Dispose(); $icon.Dispose() }
}
$bannerBmp = Join-Path $work 'Banner.bmp'
$dialogBmp = Join-Path $work 'Dialog.bmp'
# Banner: title text of the dialog on the left, icon on the right. Dialog: left panel (the standard WiX text starts
# at 135 dialog units, about 180 px) with the icon; the right side stays white for the text.
New-InstallerBitmap $bannerBmp 493 58 40 443 9 '#FFFFFF' 0
New-InstallerBitmap $dialogBmp 493 312 104 30 64 '#24282D' 164

# 4. Version and ProductCode
$versionInfo = (Get-Item -LiteralPath $exe).VersionInfo
$appVersion = $versionInfo.ProductVersion
$semVer = ($appVersion -split '\+', 2)[0]
$msiVersion = ConvertTo-MsiVersion $semVer
if ($versionInfo.FileVersion -ne "$msiVersion.0") {
    throw "EXE FileVersion '$($versionInfo.FileVersion)' does not match MSI version $msiVersion.0 for $semVer (Directory.Build.props)."
}
$productCode = New-ProductCode $msiVersion
$dirty = [bool](& git -C $repo status --porcelain --untracked-files=no)
if ($dirty) { Write-Warning "Uncommitted changes: this MSI ($msiVersion) has the same version and ProductCode as a clean build of HEAD." }

# 5. Build
Write-Host "MSI $msiVersion (app $appVersion), $fileCount files"
if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output -Recurse -Force }
& dotnet build (Join-Path $repo 'installer\Router.Installer.wixproj') -c Release -o $output -p:AcceptEula=wix7 `
    "-p:ProductVersion=$msiVersion" "-p:ProductCode=$productCode" "-p:AppFilesWxs=$appFiles" "-p:BannerBmp=$bannerBmp" "-p:DialogBmp=$dialogBmp"
if ($LASTEXITCODE -ne 0) { throw "MSI build failed with exit code $LASTEXITCODE." }
# One culture (en-US, installer\Strings.en-US.wxl): WiX writes the package into a culture folder.
$cultureOutput = Join-Path $output 'en-US'
$built = Join-Path $cultureOutput 'ShiftGate.msi'
$msi = Join-Path $output "ShiftGate-$semVer-x64.msi"
Move-Item -LiteralPath $built -Destination $msi
Move-Item -LiteralPath (Join-Path $cultureOutput 'ShiftGate.wixpdb') -Destination ([IO.Path]::ChangeExtension($msi, '.wixpdb'))
if (@(Get-ChildItem -LiteralPath $cultureOutput -Force).Count -eq 0) { Remove-Item -LiteralPath $cultureOutput }

# 6. ICE validation
function Invoke-Validation {
    $lines = @(& wix msi validate -acceptEula wix7 -sice ICE91 $msi 2>&1 | ForEach-Object { "$_" })
    return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Lines = $lines }
}
$first = Invoke-Validation
$languageRows = @()
$other = @()
foreach ($line in $first.Lines) {
    if ($line -match 'ICE03: .*Table: File, Column: Language, Key\(s\): (f_[0-9a-f]{16})') { $languageRows += $Matches[1] }
    elseif ($line -match '\b(error|warning)\b') { $other += $line }
}
if ($other.Count -gt 0) { $other | ForEach-Object { Write-Host $_ }; throw 'ICE validation failed.' }
$languageRows = @($languageRows | Sort-Object -Unique)
if ($languageRows.Count -gt 0) {
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $database = $installer.OpenDatabase($msi, 1)
    foreach ($row in $languageRows) {
        $read = $database.OpenView("SELECT ``Language`` FROM ``File`` WHERE ``File`` = '$row'")
        [void]$read.Execute(); $record = $read.Fetch(); $current = $record.StringData(1); [void]$read.Close()
        [void][Runtime.InteropServices.Marshal]::ReleaseComObject($read)
        $replacement = if ($current.Contains(',')) { ($current -split ',')[0] } else { '0' }
        $view = $database.OpenView("UPDATE ``File`` SET ``Language`` = '$replacement' WHERE ``File`` = '$row'")
        [void]$view.Execute(); [void]$view.Close()
        [void][Runtime.InteropServices.Marshal]::ReleaseComObject($view)
    }
    [void]$database.Commit()
    [void][Runtime.InteropServices.Marshal]::ReleaseComObject($database)
    [void][Runtime.InteropServices.Marshal]::ReleaseComObject($installer)
    $view = $null; $read = $null; $record = $null; $database = $null; $installer = $null
    [GC]::Collect(); [GC]::WaitForPendingFinalizers()
    Write-Host "File.Language adjusted for $($languageRows.Count) files rejected by ICE03"
}
$second = Invoke-Validation
if ($second.ExitCode -ne 0 -or @($second.Lines | Where-Object { $_ -match '\b(error|warning)\b' }).Count -gt 0) {
    $second.Lines | ForEach-Object { Write-Host $_ }
    throw "ICE validation failed (exit code $($second.ExitCode))."
}
Write-Host 'ICE validation passed (all ICEs except ICE91)'
Write-Host "Built $msi"

if (-not $SkipTests) {
    # Separate process: no COM handle of this script keeps the database open.
    $testArgs = @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'Test-Msi.ps1'),
        '-MsiPath', $msi, '-StageDir', $stage, '-ExpectedVersion', $msiVersion, '-ExpectedProductCode', $productCode)
    if ($NoUserConfigCheck) { $testArgs += '-NoUserConfigCheck' }
    if ($NoHostIdentityCheck) { $testArgs += '-NoHostIdentityCheck' }
    if ($DenylistPath) { $testArgs += @('-DenylistPath', $DenylistPath) }
    & (Get-Process -Id $PID).Path @testArgs
    if ($LASTEXITCODE -ne 0) { throw "Test-Msi failed with exit code $LASTEXITCODE." }
}

# 8. SHA256SUMS.txt and SPDX SBOM next to the MSI
& (Get-Process -Id $PID).Path -NoProfile -File (Join-Path $PSScriptRoot 'New-ReleaseManifest.ps1') -MsiPath $msi -SemVer $semVer
if ($LASTEXITCODE -ne 0) { throw 'Release manifest failed.' }
