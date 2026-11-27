<#
.SYNOPSIS
  Writes SHA256SUMS.txt and an SPDX 2.3 SBOM next to a built MSI.

.DESCRIPTION
  SHA256SUMS.txt: "<sha256>  <file name>" for the MSI (sha256sum format). The SBOM lists the MSI, ShiftGate itself
  and the shipped third-party packages from tools/New-ThirdPartyNotices.ps1 (same classification and versions).
  The creation time is the commit time of HEAD, so a rebuild of the same commit writes the same SBOM for the same
  MSI. No network access.

.EXAMPLE
  pwsh -NoProfile -File tools\New-ReleaseManifest.ps1 -MsiPath artifacts\msi\ShiftGate-0.8.0-alpha.1-x64.msi -SemVer 0.8.0-alpha.1
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$MsiPath,
    [Parameter(Mandatory)][string]$SemVer
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repo = Split-Path $PSScriptRoot -Parent
$msi = (Resolve-Path -LiteralPath $MsiPath).Path
$folder = Split-Path $msi -Parent
$name = Split-Path $msi -Leaf
$hash = (Get-FileHash -LiteralPath $msi -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $folder 'SHA256SUMS.txt'), "$hash  $name`n", [Text.UTF8Encoding]::new($false))

$componentsPath = Join-Path $folder 'components.tmp.json'
try {
    & (Get-Process -Id $PID).Path -NoProfile -File (Join-Path $PSScriptRoot 'New-ThirdPartyNotices.ps1') -Check -ComponentsJson $componentsPath | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'THIRD_PARTY_NOTICES.txt does not match the resolved packages.' }
    $components = @(Get-Content -LiteralPath $componentsPath -Raw | ConvertFrom-Json)
}
finally { Remove-Item -LiteralPath $componentsPath -Force -ErrorAction SilentlyContinue }

$created = (& git -C $repo log -1 --format=%cI HEAD)
if ($LASTEXITCODE -ne 0) { throw 'git log failed.' }
$created = ([DateTimeOffset]::Parse($created)).UtcDateTime.ToString('yyyy-MM-ddTHH:mm:ssZ')

$packages = [Collections.Generic.List[object]]::new()
$packages.Add([ordered]@{
    SPDXID = 'SPDXRef-Package-msi'; name = $name; versionInfo = $SemVer; downloadLocation = 'NOASSERTION'; filesAnalyzed = $false
    checksums = @([ordered]@{ algorithm = 'SHA256'; checksumValue = $hash })
    licenseConcluded = 'NOASSERTION'; licenseDeclared = 'NOASSERTION'; copyrightText = 'NOASSERTION'
    comment = 'Windows Installer package of ShiftGate.'
})
$packages.Add([ordered]@{
    SPDXID = 'SPDXRef-Package-ShiftGate'; name = 'ShiftGate'; versionInfo = $SemVer; downloadLocation = 'NOASSERTION'; filesAnalyzed = $false
    licenseConcluded = 'NOASSERTION'; licenseDeclared = 'MIT'; copyrightText = 'Copyright (c) 2026 Anatolii Timofieiev'
    comment = 'ChromeURLRouter.exe and its configuration logic; see LICENSE.txt.'
})
$relationships = [Collections.Generic.List[object]]::new()
$relationships.Add([ordered]@{ spdxElementId = 'SPDXRef-DOCUMENT'; relationshipType = 'DESCRIBES'; relatedSpdxElement = 'SPDXRef-Package-msi' })
$relationships.Add([ordered]@{ spdxElementId = 'SPDXRef-Package-msi'; relationshipType = 'CONTAINS'; relatedSpdxElement = 'SPDXRef-Package-ShiftGate' })
$n = 0
foreach ($c in $components) {
    $n++
    $id = "SPDXRef-Package-$n"
    $packages.Add([ordered]@{
        SPDXID = $id; name = $c.id; versionInfo = $c.version; downloadLocation = "https://www.nuget.org/packages/$($c.id)/$($c.version)"; filesAnalyzed = $false
        licenseConcluded = 'NOASSERTION'; licenseDeclared = $(if ($c.license) { $c.license } else { 'NOASSERTION' })
        copyrightText = $(if ($c.copyright) { $c.copyright } else { 'NOASSERTION' })
        externalRefs = @([ordered]@{ referenceCategory = 'PACKAGE-MANAGER'; referenceType = 'purl'; referenceLocator = "pkg:nuget/$($c.id)@$($c.version)" })
        comment = "Ships in: $($c.ships). License texts: THIRD_PARTY_NOTICES.txt."
    })
    $parent = if ($c.ships -like 'the MSI package*') { 'SPDXRef-Package-msi' } else { 'SPDXRef-Package-ShiftGate' }
    $relationships.Add([ordered]@{ spdxElementId = $parent; relationshipType = 'CONTAINS'; relatedSpdxElement = $id })
}

$document = [ordered]@{
    spdxVersion = 'SPDX-2.3'; dataLicense = 'CC0-1.0'; SPDXID = 'SPDXRef-DOCUMENT'; name = "ShiftGate $SemVer"
    documentNamespace = "https://spdx.org/spdxdocs/shiftgate-$SemVer-$hash"
    creationInfo = [ordered]@{ created = $created; creators = @('Tool: ShiftGate tools/New-ReleaseManifest.ps1') }
    packages = $packages; relationships = $relationships
}
$sbom = Join-Path $folder ([IO.Path]::GetFileNameWithoutExtension($name) + '.spdx.json')
[IO.File]::WriteAllText($sbom, (ConvertTo-Json -Depth 6 -InputObject $document) + "`n", [Text.UTF8Encoding]::new($false))
Write-Host "SHA-256 $hash  $name"
Write-Host "SBOM $(Split-Path $sbom -Leaf) ($($packages.Count) packages)"
