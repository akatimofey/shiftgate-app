# Security Policy

## Supported versions

| Version | Supported |
|---|---|
| Latest stable release | yes |
| Latest pre-release (alpha, beta, RC) | best effort |
| Older versions and development builds | no |

## Reporting a vulnerability

Please report vulnerabilities **privately** through GitHub: **Security → Report a vulnerability** in this repository (private vulnerability reporting). Do not open a public issue.

Include: affected version, Windows version, steps to reproduce with **synthetic** data, and impact. Never include real links, tokens, configuration files, Link History or Chrome profile data.

We aim to acknowledge reports within 7 days and to agree on a disclosure timeline with you. This is a volunteer project; there is no bug bounty.

## Scope

In scope: link routing and argument handling, Chrome discovery and signature checks, profile folder isolation checks, configuration and settings parsing, Link History storage and DPAPI use, the installer and its custom actions, Windows registration.

Out of scope: vulnerabilities in Google Chrome, Windows or Microsoft components (report them to the vendor), attacks that require administrator rights or code already running as the same Windows user, and social engineering.

## Security model in short

- ShiftGate passes the original link to `chrome.exe` as a single argument without a shell, after validating that it is an `http`/`https` URL without credentials or control characters.
- It refuses to launch Chrome that is not signed by Google, an environment folder that is a junction or symbolic link, or a Chrome policy that manages the user data directory.
- Link History (off by default) is encrypted with DPAPI for the current Windows user. DPAPI does not protect against other processes running as the same user or against administrators.
- Browser environments separate browser state, not Windows security contexts. See [docs/privacy.md](docs/privacy.md).

Release artifacts come with SHA-256 checksums (`SHA256SUMS.txt`) and an SPDX SBOM. Release installers are built by hand and are not code-signed yet; code signing and build provenance attestations are planned before v1.0.
