# Changelog

All notable changes to ShiftGate are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses [Semantic Versioning](https://semver.org/) ([docs/RELEASING.md](docs/RELEASING.md)).

## [Unreleased]

## [0.8.0-alpha.2] - 2026-11-29

Second public pre-release (MSI ProductVersion 0.8.102).

### Fixed
- An imported profile icon looked blurred in Edit profile: WinUI shows only the 16 px frame of an .ico with PNG-encoded frames, so ShiftGate now shows the frame that fits the display size and scaling. The imported file is stored unchanged.
- After saving a new profile icon or choosing Use generated icon, ShiftGate asks Windows to refresh the icon file and that profile's own shortcuts (desktop, Start menu, taskbar pin), which could keep showing the previous image. Icon paths, shortcuts and taskbar identities stay the same; no global icon cache reset. The Windows integration status is refreshed after Save.

### Added
- Continuous integration on Windows for pull requests and `main`: locked restore, Release build with warnings as errors, unit and integration tests.
- README in Ukrainian and Russian; a capture guide for README screenshots and animations ([docs/media/README.md](docs/media/README.md)).
- Tests for the ownership boundaries of Clear history with named profile IDs.

### Changed
- An imported profile icon is shown in Browser profiles, the Standard and Minimal chooser and the Test a link result; profiles with a generated icon keep the colour square with the initial. Icons load in the background, so the chooser never waits for them.
- Personal shows the icon of the installed Google Chrome in the same places, read at run time from the trusted `chrome.exe` (no Chrome logo ships with ShiftGate); the colour square stays when Chrome or its icon is not available.
- CONTRIBUTING describes the GitHub Flow workflow and the Developer Certificate of Origin sign-off.
- Code of Conduct reports go through GitHub's Report content to the repository admins.
- RELEASING lists the checks required before a stable release, starting with the rollback of a cancelled installation.

## [0.8.0-alpha.1] - 2026-11-29

First public pre-release (MSI ProductVersion 0.8.101).

### Added
- Domain-based routing of external HTTP/HTTPS links to separate Google Chrome environments (exact and subdomain rules, longest match wins).
- Chooser for links without a rule, with lookalike-domain warnings and "always open here" rules.
- Microsoft Safe Links support: the inner address selects the environment, Chrome receives the original link.
- Settings: routing rules with route tester, browser profiles as separate Chrome environments (create, colour, lock, archive), Windows integration (shortcuts with the real taskbar identity, icons), Link History, General, About.
- Optional, encrypted Link History (off by default) with retention and "Remove sensitive URL data". History files are validated before use; files that cannot be read are never deleted or rewritten automatically, the History page lists them and when new links are not being saved, and Clear history deletes them. The History page reads each history file once for both the list and this check.
- Safe Links wrappers with an ambiguous destination (several, empty or malformed `url` parameters) always show the chooser.
- English and Ukrainian, light and dark themes.
- Per-user MSI with upgrade, repair, uninstall and rollback; default browser is chosen by the user in Windows Settings. `LICENSE.txt` and `THIRD_PARTY_NOTICES.txt` are installed with the app; each MSI comes with `SHA256SUMS.txt` and an SPDX SBOM.

### Notes
- Configuration schema 4 is the only format read. A profile other than Personal and the generated client profiles must name its own Chrome folder (`dataDirectory`); see [docs/configuration.md](docs/configuration.md#files).
- Internal builds before this release used versions 0.7.x; the MSI upgrades them. Their configuration may need the adaptation described in the release notes before it is accepted.
- Internal identifiers (`ChromeURLRouter.exe`, `%LOCALAPPDATA%\ChromeURLRouter`, ProgID `ChromeURLRouter.Url`) are kept from the project's former name for compatibility.

[Unreleased]: https://github.com/akatimofey/shiftgate-app/compare/v0.8.0-alpha.2...HEAD
[0.8.0-alpha.2]: https://github.com/akatimofey/shiftgate-app/releases/tag/v0.8.0-alpha.2
[0.8.0-alpha.1]: https://github.com/akatimofey/shiftgate-app/releases/tag/v0.8.0-alpha.1
