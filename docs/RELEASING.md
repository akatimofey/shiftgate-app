# Releasing

## Versions

ShiftGate uses [Semantic Versioning](https://semver.org/). The version is set in `Directory.Build.props` (`VersionPrefix`, `VersionSuffix`): `dev` for development builds, `alpha.N`, `beta.N`, `rc.N` for prereleases (N 1 to 99), empty for a release.

Windows Installer compares only the first three numeric fields (at most 255.255.65535), so the prerelease stage is encoded in the third one:

    MSI build = PATCH × 1000 + STAGE + N      STAGE: dev 0, alpha 100, beta 300, rc 500, release 900

| SemVer | MSI ProductVersion | FileVersion |
|---|---|---|
| 0.8.0-dev | 0.8.0 | 0.8.0.0 |
| 0.8.0-alpha.1 | 0.8.101 | 0.8.101.0 |
| 0.8.0-beta.1 | 0.8.301 | 0.8.301.0 |
| 0.8.0-rc.2 | 0.8.502 | 0.8.502.0 |
| 0.8.0 | 0.8.900 | 0.8.900.0 |
| 0.8.1 | 0.8.1900 | 0.8.1900.0 |

The MSI order equals the SemVer order, so every step upgrades the previous one and a downgrade is refused. PATCH is limited to 64 and MAJOR and MINOR to 99; MSBuild and `tools\Build-Msi.ps1` refuse anything outside the scheme. AssemblyVersion stays `MAJOR.MINOR.0.0`; the informational version (shown in About and printed by `--version`) is the SemVer plus the source commit. The ProductCode is derived from the UpgradeCode and the MSI version; the UpgradeCode never changes. `pwsh -File tools\Test-VersionMapping.ps1` checks the mapping.

A version number is never reused for different content once an MSI with it has been distributed: change the version before rebuilding.

## Building a release MSI

1. Set the version, update `CHANGELOG.md`, run the full test suite.
2. `pwsh -File tools\Build-Msi.ps1 -AcceptWixEula -NoUserConfigCheck -NoHostIdentityCheck` from a clean checkout of the release commit. `-AcceptWixEula` states that you accept the WiX Toolset v7 terms (see [CONTRIBUTING.md](../CONTRIBUTING.md#building-the-installer)).
3. The build publishes the app (Native AOT), runs the package self-test, checks that `THIRD_PARTY_NOTICES.txt` matches the resolved packages, installs `LICENSE.txt` and `THIRD_PARTY_NOTICES.txt` with the app, validates the MSI (ICE), runs `tools\Test-Msi.ps1` and writes, next to `artifacts\msi\ShiftGate-<SemVer>-x64.msi`:
   - `SHA256SUMS.txt` (`sha256sum` format),
   - `ShiftGate-<SemVer>-x64.spdx.json`, an SPDX 2.3 SBOM of the MSI, ShiftGate and the shipped third-party packages.
4. Acceptance on a disposable Windows machine before publishing (install, upgrade from the previous release, repair, uninstall, downgrade refusal).

## Before a stable release

A release without a prerelease suffix is published only after the acceptance above and every check below have passed on a disposable Windows machine, with the exact MSI that will be published. A check that could not be carried out counts as not passed, and the release notes say so.

- **Rollback of a cancelled installation.** Cancelling Setup while the installation is in progress rolls it back completely: no program files, shortcuts or registration are left, user data and Chrome profile folders are unchanged, and a new installation afterwards succeeds. Not verified for 0.8.0-alpha.1: in three attempts the installation finished before Cancel could be pressed.

## Publishing on GitHub

Releases are published by hand; CI never publishes.

1. Tag the commit the MSI was built from (its short hash is part of the informational version shown in About) with an annotated tag and push only that tag:
   ```powershell
   git tag -a v0.8.0-alpha.1 <commit> -m "ShiftGate 0.8.0-alpha.1"
   git push origin v0.8.0-alpha.1
   ```
2. Create the release from the tag with the MSI, `SHA256SUMS.txt` and the SBOM as assets; prereleases (`-alpha`, `-beta`, `-rc`) are marked as pre-release. Never upload the `.wixpdb`: it contains local build paths.
   ```powershell
   gh release create v0.8.0-alpha.1 --verify-tag --prerelease --title "ShiftGate 0.8.0-alpha.1" --notes-file <notes.md> `
       artifacts\msi\ShiftGate-0.8.0-alpha.1-x64.msi artifacts\msi\SHA256SUMS.txt artifacts\msi\ShiftGate-0.8.0-alpha.1-x64.spdx.json
   ```
3. Release notes state the test status honestly (what was and was not verified), known limitations, that the MSI is unsigned, and how to verify the checksum.
4. Move the version's entry in `CHANGELOG.md` from "unreleased" to the release date in a pull request.

## Signing

Local and pre-release builds are unsigned; Windows SmartScreen may warn, and users verify the SHA-256 instead. Code signing for releases is planned through a signing service for open-source projects; until then release notes state that the MSI is unsigned.
