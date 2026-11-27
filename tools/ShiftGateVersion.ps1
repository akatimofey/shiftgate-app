<#
.SYNOPSIS
  SemVer to Windows Installer version mapping of ShiftGate (dot-source this file).

.DESCRIPTION
  Windows Installer compares only major.minor.build (at most 255.255.65535); a fourth field is ignored for upgrades.
  The prerelease stage is therefore encoded in the build field:

      build = PATCH * 1000 + STAGE + N      STAGE: dev 0, alpha 100, beta 300, rc 500, stable 900; N: 1..99

  0.8.0-dev = 0.8.0, 0.8.0-alpha.1 = 0.8.101, 0.8.0-beta.1 = 0.8.301, 0.8.0-rc.2 = 0.8.502, 0.8.0 = 0.8.900,
  0.8.1 = 0.8.1900. The order of MSI versions equals the SemVer order. PATCH is limited to 64 (64 999 < 65 535) and
  MAJOR and MINOR to 99. Anything else is refused. Directory.Build.props computes FileVersion with the same formula.
#>

function ConvertTo-MsiVersion([string]$SemVer) {
    if ($SemVer -notmatch '^(0|[1-9][0-9]?)\.(0|[1-9][0-9]?)\.([0-9]|[1-5][0-9]|6[0-4])(?:-(dev|(alpha|beta|rc)\.([1-9][0-9]?)))?$') {
        throw "Version '$SemVer' is outside the ShiftGate scheme (MAJOR and MINOR 0..99, PATCH 0..64, suffix dev, alpha.N, beta.N, rc.N with N 1..99, or none)."
    }

    $major = [int]$Matches[1]; $minor = [int]$Matches[2]; $patch = [int]$Matches[3]
    $stage = if (-not $Matches[4]) { 900 }
    elseif ($Matches[4] -eq 'dev') { 0 }
    else { @{ alpha = 100; beta = 300; rc = 500 }[$Matches[5]] + [int]$Matches[6] }
    return "$major.$minor.$($patch * 1000 + $stage)"
}
