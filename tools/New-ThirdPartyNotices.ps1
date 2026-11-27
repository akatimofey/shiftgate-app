<#
.SYNOPSIS
  Writes THIRD_PARTY_NOTICES.txt from the packages that actually ship in the app and the MSI.

.DESCRIPTION
  Reads the resolved packages of src/Router.Desktop (packages.lock.json and the runtime packs in
  obj/project.assets.json) and of installer/ (packages.lock.json). Every package must be classified below as shipped
  (with where it ends up) or as build-only; an unclassified package stops the script, so a new dependency cannot
  ship without a notice. For each shipped package the license and notice files are copied verbatim from the local
  NuGet package folder; identical texts are printed once. Versions come from the lock files, nothing is downloaded.

  Run after a restore (dotnet restore or build). tools/Build-Msi.ps1 runs it with -Check: the committed
  THIRD_PARTY_NOTICES.txt must equal the generated text, and the file is installed next to ChromeURLRouter.exe.

.PARAMETER OutputPath
  Where to write. Default: THIRD_PARTY_NOTICES.txt in the repository root.

.PARAMETER Check
  Do not write; exit 1 if OutputPath differs from the generated text.

.PARAMETER ComponentsJson
  Also write the shipped components (id, version, SPDX license or null, where it ships) as JSON, for the SBOM
  (tools/New-ReleaseManifest.ps1).

.EXAMPLE
  pwsh -NoProfile -File tools\New-ThirdPartyNotices.ps1
#>
[CmdletBinding()]
param(
    [string]$OutputPath,
    [switch]$Check,
    [string]$ComponentsJson
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repo = Split-Path $PSScriptRoot -Parent
if (-not $OutputPath) { $OutputPath = Join-Path $repo 'THIRD_PARTY_NOTICES.txt' }
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }

$appCode = 'ChromeURLRouter.exe (compiled in by Native AOT)'
$sdkFiles = 'Windows App SDK files next to ChromeURLRouter.exe'
$msi = 'the MSI package (installer user interface and custom action, not installed)'
# Id -> where it ships and which files hold its license and notices. Build = used to build only, nothing ships.
$classification = [ordered]@{
    'Microsoft.NETCore.App.Runtime.win-x64'           = @{ Ships = "${appCode}: .NET runtime libraries"; Files = @('LICENSE.TXT', 'THIRD-PARTY-NOTICES.TXT') }
    'Microsoft.NETCore.App.Runtime.NativeAOT.win-x64' = @{ Ships = "${appCode}: .NET Native AOT runtime"; Files = @('LICENSE.TXT', 'THIRD-PARTY-NOTICES.TXT') }
    'runtime.win-x64.Microsoft.DotNet.ILCompiler'     = @{ Ships = "${appCode}: Native AOT compiler support code"; Files = @('THIRD-PARTY-NOTICES.TXT'); License = 'MIT' }
    'Microsoft.Windows.SDK.NET.Ref'                   = @{ Ships = "${appCode}: C#/WinRT projections of the Windows SDK"; Files = @(); License = 'Windows SDK license terms, https://aka.ms/WinSDKLicenseURL' }
    'Microsoft.WindowsAppSDK.Base'                    = @{ Ships = $sdkFiles; Files = @('license.txt', 'NOTICE.txt') }
    'Microsoft.WindowsAppSDK.Foundation'              = @{ Ships = $sdkFiles; Files = @('license.txt') }
    'Microsoft.WindowsAppSDK.InteractiveExperiences'  = @{ Ships = $sdkFiles; Files = @('license.txt') }
    'Microsoft.WindowsAppSDK.WinUI'                   = @{ Ships = $sdkFiles; Files = @('license.txt', 'NOTICE.txt') }
    'Microsoft.Web.WebView2'                          = @{ Ships = 'WebView2Loader.dll and Microsoft.Web.WebView2.Core.dll next to ChromeURLRouter.exe'; Files = @('LICENSE.txt', 'NOTICE.txt') }
    'WixToolset.UI.wixext'                            = @{ Ships = $msi; Files = @('OSMFEULA.txt'); License = 'Microsoft Reciprocal License (MS-RL), https://opensource.org/license/ms-rl; binary release under the Open Source Maintenance Fee EULA below' }
    'WixToolset.Util.wixext'                          = @{ Ships = $msi; Files = @('OSMFEULA.txt'); License = 'Microsoft Reciprocal License (MS-RL), https://opensource.org/license/ms-rl; binary release under the Open Source Maintenance Fee EULA below' }
    'Microsoft.DotNet.ILCompiler'                     = @{ Build = $true }
    'Microsoft.NET.ILLink.Tasks'                      = @{ Build = $true }
    'Microsoft.Windows.SDK.BuildTools'                = @{ Build = $true }
    'Microsoft.Windows.SDK.BuildTools.MSIX'           = @{ Build = $true }
    # Downloaded by the SDK for every win-x64 restore; the app references neither framework.
    'Microsoft.AspNetCore.App.Runtime.win-x64'        = @{ Build = $true }
    'Microsoft.WindowsDesktop.App.Runtime.win-x64'    = @{ Build = $true }
}

function Get-LockPackages([string]$path) {
    $lock = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
    foreach ($framework in $lock.dependencies.PSObject.Properties) {
        foreach ($p in $framework.Value.PSObject.Properties) {
            if ($p.Value.type -ne 'Project') { [pscustomobject]@{ Id = $p.Name; Version = $p.Value.resolved } }
        }
    }
}

$found = @{}
$sources = @(
    (Join-Path $repo 'src\Router.Desktop\packages.lock.json'),
    (Join-Path $repo 'installer\packages.lock.json'))
foreach ($p in $sources | ForEach-Object { Get-LockPackages $_ }) { $found[$p.Id] = $p.Version }
$assets = Join-Path $repo 'src\Router.Desktop\obj\project.assets.json'
if (-not (Test-Path -LiteralPath $assets)) { throw 'Run dotnet restore first (src\Router.Desktop\obj\project.assets.json is missing).' }
foreach ($framework in (Get-Content -LiteralPath $assets -Raw | ConvertFrom-Json).project.frameworks.PSObject.Properties) {
    foreach ($d in @($framework.Value.downloadDependencies)) {
        if ($d.version -notmatch '^\[([^,\]]+), *\1\]$') { throw "Unexpected version range for $($d.name)." }
        $found[$d.name] = $Matches[1]
    }
}

$unclassified = @($found.Keys | Where-Object { -not $classification.Contains($_) } | Sort-Object)
if ($unclassified.Count -gt 0) { throw "Unclassified packages (add them to tools\New-ThirdPartyNotices.ps1): $($unclassified -join ', ')" }
$missing = @($classification.Keys | Where-Object { -not $classification[$_].ContainsKey('Build') -and -not $found.ContainsKey($_) })
if ($missing.Count -gt 0) { throw "Shipped packages no longer resolved: $($missing -join ', '). Update the classification." }

$sb = [Text.StringBuilder]::new()
$nl = "`n"
[void]$sb.Append('ShiftGate third-party notices' + $nl + $nl)
[void]$sb.Append('ShiftGate includes or is built with the components below. Their license and notice texts follow, copied' + $nl)
[void]$sb.Append('from the packages listed. ShiftGate''s own license is in LICENSE.txt. Generated by' + $nl)
[void]$sb.Append('tools/New-ThirdPartyNotices.ps1 from the resolved package versions; do not edit by hand.' + $nl + $nl)
[void]$sb.Append('Components' + $nl + '==========' + $nl + $nl)

$texts = [ordered]@{}
$components = [Collections.Generic.List[object]]::new()
$shipped = @($classification.Keys | Where-Object { -not $classification[$_].ContainsKey('Build') })
foreach ($id in $shipped) {
    $entry = $classification[$id]
    $version = $found[$id]
    $folder = Join-Path $packages (Join-Path $id.ToLowerInvariant() $version.ToLowerInvariant())
    $nuspec = Join-Path $folder ($id.ToLowerInvariant() + '.nuspec')
    if (-not (Test-Path -LiteralPath $nuspec)) { throw "Package $id $version is not in the local NuGet folder; restore first." }
    [xml]$meta = Get-Content -LiteralPath $nuspec -Raw
    $metadata = $meta.package.metadata
    $copyright = if ($metadata.PSObject.Properties.Name -contains 'copyright') { [string]$metadata.copyright } else { '' }
    $license = if ($entry.ContainsKey('License')) { $entry.License }
    elseif ($metadata.PSObject.Properties.Name -contains 'license' -and $metadata.license.type -eq 'expression') { [string]$metadata.license.'#text' }
    else { 'see the license text below' }

    $refs = @()
    foreach ($file in $entry.Files) {
        $path = Join-Path $folder $file
        if (-not (Test-Path -LiteralPath $path)) { throw "Package $id $version has no $file." }
        $text = ([IO.File]::ReadAllText($path) -replace "`r`n", "`n").TrimEnd() + "`n"
        $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($text)))
        if (-not $texts.Contains($hash)) { $texts[$hash] = [pscustomobject]@{ Number = $texts.Count + 1; Text = $text; Packages = [Collections.Generic.List[string]]::new() } }
        $texts[$hash].Packages.Add("$id $version ($file)")
        $refs += "[$($texts[$hash].Number)]"
    }

    $spdx = if ($license -eq 'MIT') { 'MIT' } elseif ($license.StartsWith('Microsoft Reciprocal License')) { 'MS-RL' } else { $null }
    $components.Add([ordered]@{ id = $id; version = $version; license = $spdx; ships = $entry.Ships; copyright = $copyright })
    [void]$sb.Append("$id $version" + $nl)
    [void]$sb.Append("  Ships in: $($entry.Ships)" + $nl)
    [void]$sb.Append("  License: $license" + $nl)
    if ($copyright) { [void]$sb.Append("  Copyright: $copyright" + $nl) }
    if ($refs.Count -gt 0) { [void]$sb.Append("  Texts: $($refs -join ' ')" + $nl) }
    [void]$sb.Append($nl)
}

foreach ($t in $texts.Values) {
    $title = "[$($t.Number)] " + ($t.Packages -join '; ')
    [void]$sb.Append(('=' * 78) + $nl + $title + $nl + ('=' * 78) + $nl + $nl + $t.Text + $nl)
}

$result = $sb.ToString()
if ($ComponentsJson) {
    [IO.File]::WriteAllText($ComponentsJson, (ConvertTo-Json -Depth 4 -InputObject @($components)), [Text.UTF8Encoding]::new($false))
}
if ($Check) {
    if (-not (Test-Path -LiteralPath $OutputPath)) { Write-Host 'THIRD_PARTY_NOTICES.txt is missing.'; exit 1 }
    $current = [IO.File]::ReadAllText($OutputPath)
    if ($current -ne $result) { Write-Host 'THIRD_PARTY_NOTICES.txt is out of date; run tools\New-ThirdPartyNotices.ps1.'; exit 1 }
    Write-Host "THIRD_PARTY_NOTICES.txt is current ($($shipped.Count) components, $($texts.Count) texts)."
    exit 0
}

[IO.File]::WriteAllText($OutputPath, $result, [Text.UTF8Encoding]::new($false))
Write-Host "Wrote $OutputPath ($($shipped.Count) components, $($texts.Count) texts)."
