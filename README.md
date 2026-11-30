<p align="center">
  <img src="assets/branding/shiftgate-social.png" width="720" alt="ShiftGate: Every link in the right gear. Browser and profile selector for Windows">
</p>

<p align="center">
  <a href="https://github.com/akatimofey/shiftgate-app/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/akatimofey/shiftgate-app/actions/workflows/ci.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/akatimofey/shiftgate-app/releases"><img alt="Latest release" src="https://img.shields.io/github/v/release/akatimofey/shiftgate-app?include_prereleases&sort=semver&label=release"></a>
  <a href="LICENSE"><img alt="License" src="https://img.shields.io/github/license/akatimofey/shiftgate-app"></a>
  <img alt="Platform: Windows x64" src="https://img.shields.io/badge/platform-Windows%20x64-0078D4">
</p>

<p align="center">
  <b>English</b> · <a href="README.uk.md">Українська</a> · <a href="README.ru.md">Русский</a>
</p>

<p align="center">
  <a href="https://github.com/akatimofey/shiftgate-app/releases">Download</a> ·
  <a href="#quick-start">Quick start</a> ·
  <a href="docs/configuration.md">Configuration</a> ·
  <a href="docs/privacy.md">Privacy</a> ·
  <a href="docs/faq.md">FAQ</a>
</p>

**ShiftGate** opens every external link in the right Chrome environment. Click a link in Outlook, Teams, Slack or a PDF, and ShiftGate sends it to the browser profile it belongs to: work links to Work, client portals to that client, everything else to Personal or to a quick chooser.

> [!NOTE]
> **Alpha pre-release.** `0.8.0-alpha.2` is the current public build. It runs on Windows 11 x64 with Google Chrome Stable (Windows 10 version 2004 or later is expected to work but has not been tested). The installer is **not code-signed** yet. Expect rough edges and please report them.

<!-- Demo GIF (docs/media/shiftgate-demo.gif) is added in a follow-up pull request, see docs/media/README.md. -->

## Why ShiftGate?

If you work for several clients, or keep work and personal browsing apart, you probably run separate browser environments, each with its own sign-ins, cookies, extensions and bookmarks. Windows, however, knows only one default browser. A link from another app opens wherever the last Chrome window happened to be, and you end up signing in to a client portal with the wrong account or copying links between windows.

**Why Chrome profiles alone are not enough.** Chrome's own profiles share one user data folder, and Chrome decides which profile receives an external link, usually the last one used. There is no rule that says "links to this domain always open in that profile". ShiftGate adds that rule in front of Chrome, and each of its profiles is a **separate Chrome environment** (its own `--user-data-dir`) with its own cookies, sessions, extensions and taskbar identity.

## Key features

- **Automatic routing by domain.** Exact or subdomain rules, matched at DNS label boundaries; the longest matching domain wins. A route tester shows where a link would open without opening it.
- **Chooser for everything else.** Links without a rule show a small chooser: Standard (names and address) or Minimal (icons only, number keys). Open once, or pin the domain to a profile in one step. Lookalike domains are flagged.
- **Microsoft Safe Links aware.** The address inside an Outlook or Teams Safe Links wrapper selects the profile, while Chrome still receives the original wrapped link, so the Safe Links check is never skipped.
- **Profile management.** Personal (your standard Chrome folder) plus any number of profiles, each with a readable folder `%LOCALAPPDATA%\Google\Chrome-<Name>`, a colour and an icon. Lock, archive, rename. Removing a profile never deletes its browser data.
- **Taskbar and shortcuts.** Desktop and Start menu shortcuts carry the taskbar identity Chrome actually uses for each profile, so every profile groups and pins separately.
- **Optional Link History.** Off by default; per profile, encrypted with Windows DPAPI, retention of 12 months or until the profile is removed, and an option to store links without query, fragment and credentials.
- **Fail closed.** If Chrome is missing or not signed by Google, a profile folder is a junction, a Chrome policy manages the data folder, or the configuration is invalid, the link is not opened and you see why.
- **Light footprint.** Per-user MSI, no administrator rights, no service, no background process, no auto-start. English and Ukrainian, light and dark themes.

<!-- Screenshots (docs/media/*.png) are added in a follow-up pull request, see docs/media/README.md. -->

## How it works

![Animated diagram of ShiftGate link routing: a link from any app reaches ShiftGate, the default browser for HTTP and HTTPS. If a rule matches the link's domain, Chrome opens it in that profile automatically (example: Work); otherwise the chooser asks, once or always (example: Client).](docs/media/shiftgate-routing-flow.en.svg)

1. **You choose ShiftGate as the default browser** for HTTP and HTTPS in Windows Settings. ShiftGate never changes that setting itself.
2. **Windows hands each link to ShiftGate.** It validates the link (HTTP/HTTPS only) and looks up the host in your rules.
3. **A rule matches:** Chrome starts with that profile's data folder and receives the **original link unchanged**, as a single argument, without a shell. **No rule:** the chooser appears (or your default profile is used, if you set one).
4. **ShiftGate exits.** Nothing keeps running in the background.

## Download & installation

1. Download `ShiftGate-<version>-x64.msi` and `SHA256SUMS.txt` from [Releases](https://github.com/akatimofey/shiftgate-app/releases).
2. Verify the checksum: `(Get-FileHash .\ShiftGate-<version>-x64.msi -Algorithm SHA256).Hash` must match the line in `SHA256SUMS.txt`.
3. Run the MSI. Because pre-releases are unsigned, SmartScreen may show "Windows protected your PC"; continue (More info → Run anyway) only if the checksum matched.
4. Open **Settings → Apps → Default apps**, find **ShiftGate** and set it for **HTTP** and **HTTPS**.

Upgrade, repair, uninstall and file locations: [docs/installation.md](docs/installation.md).

## Quick start

1. Open **ShiftGate** from the Start menu.
2. **Browser profiles:** add a profile, for example *Work*. ShiftGate creates the folder `Chrome-Work`; open the profile once and sign in to your work accounts in that Chrome window.
3. **Routing rules:** add `work.example.com` → *Work* with scope *Subdomains*. Paste a link into **Test a link** to check it.
4. Click a link to `https://work.example.com/` in any app: it opens in *Work*. A link to a domain without a rule shows the chooser.
5. Optional: create shortcuts in the **Windows integration** section of each profile (Browser profiles) and pin them with the standard taskbar menu.

All options: [docs/configuration.md](docs/configuration.md). Problems: [docs/troubleshooting.md](docs/troubleshooting.md).

## Privacy & security

- ShiftGate's code makes **no network requests** and contains **no telemetry, analytics or update checks**. It runs only while routing a link or while Settings is open.
- Links are never written to logs, error messages or diagnostics. The only place a link can be stored is **Link History**, and only after you turn it on. History files are encrypted for your Windows account; files that cannot be read are never deleted silently, and **Clear history** removes them.
- The original link always reaches Chrome unchanged. ShiftGate does not unwrap Safe Links, bypass IT policies or change security settings.
- **Separate browser environments are not a security boundary.** They keep cookies, sessions, cache and extensions apart, but all profiles run under the same Windows account, on the same device and network. Use separate Windows accounts, virtual machines or managed devices when you need real isolation or your employer requires it.

Details and limits: [docs/privacy.md](docs/privacy.md). Report vulnerabilities privately: [SECURITY.md](SECURITY.md).

## System requirements

| | |
|---|---|
| OS | Windows 11 x64 (tested). Windows 10 version 2004 or later is expected to work but not yet tested. |
| Browser | Google Chrome Stable, per-machine or per-user installation |
| Rights | Standard user; the MSI installs for the current user only |

## Build from source

Requires Windows 10/11 x64, the .NET SDK pinned in `global.json` and, for Native AOT and the MSI, Visual Studio Build Tools with MSVC.

```powershell
dotnet restore ChromeUrlRouter.slnx --locked-mode
dotnet build ChromeUrlRouter.slnx -c Release --no-restore
dotnet test --solution ChromeUrlRouter.slnx -c Release --no-build
```

The default test suite uses synthetic data and temporary folders only. Building the MSI uses WiX Toolset 7, whose binaries come under the WiX Open Source Maintenance Fee EULA; whoever builds accepts it for themselves ([CONTRIBUTING.md](CONTRIBUTING.md#building-the-installer), [docs/RELEASING.md](docs/RELEASING.md)). Architecture overview: [docs/architecture.md](docs/architecture.md).

Internal identifiers such as `ChromeURLRouter.exe` and `%LOCALAPPDATA%\ChromeURLRouter` come from the project's former name and are kept for compatibility with existing installations.

## Contributing

Bug reports, fixes, documentation, translations and tests are welcome. ShiftGate is in a **feature freeze until v1.0**; new features are discussed in an issue first. The workflow (GitHub Flow, branch names, DCO sign-off) is in [CONTRIBUTING.md](CONTRIBUTING.md). Please use only synthetic links and data in issues and pull requests.

[Support](SUPPORT.md) · [Security policy](SECURITY.md) · [Code of conduct](CODE_OF_CONDUCT.md) · [Changelog](CHANGELOG.md)

## Roadmap

- **Now (alpha):** collect feedback on the first public build; complete the Windows acceptance of upgrade, repair, uninstall and rollback.
- **Before v1.0:** code-signed installer, build provenance, performance measurements, documentation with screenshots.
- **After v1.0:** ideas collected in issues during the feature freeze, for example support for other browsers.

## License

ShiftGate is licensed under the [MIT License](LICENSE). Third-party components and their terms: [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt) (also installed with the app).

Google Chrome is a trademark of Google LLC. Windows is a trademark of Microsoft Corporation. ShiftGate is an independent project and is not affiliated with or endorsed by Google or Microsoft.

<p align="center">Built by a Ukrainian developer. Designed for everyone.<br>© 2026 Anatolii Timofieiev</p>
