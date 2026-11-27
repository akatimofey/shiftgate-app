<#
.SYNOPSIS
  Checks the SemVer to MSI version mapping (tools/ShiftGateVersion.ps1) and that Directory.Build.props agrees with it.

.DESCRIPTION
  Pure checks, no build output needed except for the last group: monotonic order along the release sequence,
  Windows Installer field limits, refusal of versions outside the scheme, upgrade from the last internal builds
  (0.7.x), and the FileVersion/AssemblyVersion that MSBuild computes for a few suffixes (dotnet msbuild -getProperty).

.EXAMPLE
  pwsh -NoProfile -File tools\Test-VersionMapping.ps1
#>
[CmdletBinding()]
param([switch]$SkipMsBuild)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'ShiftGateVersion.ps1')

$script:failures = 0
$script:passed = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) { $script:passed++; Write-Host "  PASS  $name" }
    else { $script:failures++; Write-Host "  FAIL  $name $detail" }
}

function Compare-MsiVersion([string]$a, [string]$b) {
    # Windows Installer: the first three fields, numerically.
    $x = [int[]]($a -split '\.')[0..2]; $y = [int[]]($b -split '\.')[0..2]
    for ($i = 0; $i -lt 3; $i++) { if ($x[$i] -ne $y[$i]) { return [Math]::Sign($x[$i] - $y[$i]) } }
    return 0
}

$expected = [ordered]@{
    '0.8.0-dev' = '0.8.0'; '0.8.0-alpha.1' = '0.8.101'; '0.8.0-alpha.2' = '0.8.102'; '0.8.0-alpha.99' = '0.8.199'
    '0.8.0-beta.1' = '0.8.301'; '0.8.0-rc.1' = '0.8.501'; '0.8.0-rc.2' = '0.8.502'; '0.8.0' = '0.8.900'
    '0.8.1-alpha.1' = '0.8.1101'; '0.8.1-rc.1' = '0.8.1501'; '0.8.1' = '0.8.1900'; '0.8.64' = '0.8.64900'
    '0.9.0-alpha.1' = '0.9.101'; '1.0.0-rc.1' = '1.0.501'; '1.0.0' = '1.0.900'; '99.99.64' = '99.99.64900'
}
foreach ($entry in $expected.GetEnumerator()) {
    $actual = ConvertTo-MsiVersion $entry.Key
    Check "$($entry.Key) -> $($entry.Value)" ($actual -eq $entry.Value) "actual $actual"
}

# Release order: dev < alpha < beta < rc < stable < next patch, and every value within Windows Installer limits.
$sequence = @($expected.Keys | Where-Object { $_ -ne '99.99.64' })
$monotonic = $true
for ($i = 1; $i -lt $sequence.Count; $i++) {
    if ((Compare-MsiVersion (ConvertTo-MsiVersion $sequence[$i - 1]) (ConvertTo-MsiVersion $sequence[$i])) -ge 0) { $monotonic = $false; Write-Host "    order: $($sequence[$i - 1]) !< $($sequence[$i])" }
}
Check 'MSI versions strictly increase along the release sequence' $monotonic
$limits = @($expected.Values | Where-Object { $f = [int[]]($_ -split '\.'); $f[0] -gt 255 -or $f[1] -gt 255 -or $f[2] -gt 65535 })
Check 'all MSI versions within 255.255.65535' ($limits.Count -eq 0)

# Upgrade from the internal builds (0.7.<commit count>; the owner's 0.7.75, local builds up to 0.7.9x) and from
# the largest possible 0.7 value.
foreach ($old in '0.7.75', '0.7.94', '0.7.65535') {
    Check "0.8.0-alpha.1 upgrades $old" ((Compare-MsiVersion (ConvertTo-MsiVersion '0.8.0-alpha.1') $old) -gt 0)
}
Check '0.8.0-dev is below 0.8.0-alpha.1 (a dev build never replaces a prerelease)' ((Compare-MsiVersion '0.8.0' (ConvertTo-MsiVersion '0.8.0-alpha.1')) -lt 0)

foreach ($bad in '0.8.65', '0.8.0-alpha.0', '0.8.0-alpha.100', '0.8.0-alpha', '0.8.0-preview.1', '0.8.0-rc.1+abc', '100.0.0', '0.08.0', '0.8', 'v0.8.0', '0.8.0-dev.1', '') {
    $refused = $false
    try { [void](ConvertTo-MsiVersion $bad) } catch { $refused = $true }
    Check "refuses '$bad'" $refused
}

if (-not $SkipMsBuild) {
    $project = Join-Path (Split-Path $PSScriptRoot -Parent) 'src\Router.Windows\Router.Windows.csproj'
    foreach ($case in @(@{ Suffix = 'alpha.1'; File = '0.8.101.0' }, @{ Suffix = 'rc.2'; File = '0.8.502.0' }, @{ Suffix = ''; File = '0.8.900.0' }, @{ Suffix = 'dev'; File = '0.8.0.0' })) {
        $json = & dotnet msbuild $project -nologo "-p:VersionSuffix=$($case.Suffix)" -getProperty:FileVersion -getProperty:AssemblyVersion -getProperty:Version | Out-String
        $values = $json | ConvertFrom-Json
        $ok = $LASTEXITCODE -eq 0 -and $values.Properties.FileVersion -eq $case.File -and $values.Properties.AssemblyVersion -eq '0.8.0.0' -and
            $values.Properties.FileVersion -eq ((ConvertTo-MsiVersion $values.Properties.Version) + '.0')
        Check "MSBuild suffix '$($case.Suffix)': FileVersion $($case.File), AssemblyVersion 0.8.0.0" $ok "got $($values.Properties.FileVersion) / $($values.Properties.AssemblyVersion)"
    }

    $null = & dotnet msbuild $project -nologo '-p:VersionSuffix=alpha.100' -t:ShiftGateCheckVersion 2>&1
    Check 'MSBuild refuses a prerelease number above 99' ($LASTEXITCODE -ne 0)
}

Write-Host "Result: $script:passed passed, $script:failures failed"
if ($script:failures -gt 0) { exit 1 }
exit 0
