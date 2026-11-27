<p align="center">
  <img src="assets/branding/shiftgate-512.png" width="120" alt="ShiftGate logo: a six-speed gear gate">
</p>

<h1 align="center">ShiftGate</h1>
<p align="center"><b>Every link in the right gear.</b><br>Browser &amp; Profile Selector for Windows</p>

<p align="center">
  <a href="../../releases">Download</a> ·
  <a href="docs/installation.md">Install</a> ·
  <a href="docs/configuration.md">Configure</a> ·
  <a href="docs/privacy.md">Privacy</a> ·
  <a href="docs/faq.md">FAQ</a>
</p>

> **Status:** pre-release (`0.8.0-alpha.1`). Windows 11 x64 (tested; Windows 10 version 2004 or later is expected to work but not yet tested), Google Chrome Stable. Feedback welcome, see [SUPPORT.md](SUPPORT.md).

## The problem

If you work for several clients or keep work and personal browsing apart, you probably run separate browser environments: each with its own sign-ins, cookies, extensions and bookmarks. Windows, however, only knows one default browser. A link clicked in Outlook, Teams, Slack or a PDF opens wherever the last window happened to be, and you end up signing in to a client portal with the wrong account or pasting links between windows.

ShiftGate sits in front of Chrome as your default browser and opens every external link in the environment it belongs to.

## Why Chrome profiles alone are not enough here

Chrome profiles inside one user data directory are convenient, but Chrome decides which profile receives an external link (usually the last used one). ShiftGate works with **separate Chrome environments**: each environment is a different `--user-data-dir`, so cookies, sessions, extensions and policies stay apart, and each environment gets its own taskbar identity. ShiftGate then routes each link to the right environment by its domain.

## How it works

1. **Domain rules.** You map domains to environments: `docs.example.com` → *Client A*, `example.org` and its subdomains → *Personal*. Matching uses DNS label boundaries (`a.example.com` matches a rule for `example.com`; `badexample.com` does not), and the longest matching domain wins.
2. **Chooser.** Links without a rule show a small chooser (unless you set a default environment). Pick an environment once, or pin the choice as a new rule. The chooser flags lookalike domains, and a Safe Links wrapper whose inner address cannot be read, is nested or looks like another domain always goes to the chooser.
3. **Launch.** ShiftGate starts the signed Google Chrome with the selected environment and passes the **original link unchanged**, including Microsoft Safe Links wrappers, so Safe Links still checks it. For Safe Links, the rule is chosen by the address inside the wrapper.
4. **Fail closed.** If Chrome is missing or not signed by Google, an environment folder is a junction, a Chrome policy manages the user data directory, or the configuration is invalid, the link is not opened and you see why.

## Features

- Rule editor with a route tester, exact and subdomain rules.
- **Browser profiles** (in ShiftGate each one is a separate Chrome environment): Personal (your standard Chrome folder) and any number of further profiles, each with its own folder, colour and icon; lock and archive; removing an entry never deletes browser data.
- Windows integration: desktop and Start menu shortcuts with the environment's real taskbar identity, so every environment groups and pins separately.
- Optional **Link History** per profile, off by default, encrypted with Windows DPAPI, with a retention you choose (12 months for readable files, or until the profile is removed) and an option to store links without query, fragment and credentials. Files that cannot be read are never deleted silently: Settings shows them and **Clear history** removes them ([details](docs/privacy.md#history-files-that-cannot-be-read)).
- English and Ukrainian, light and dark themes.
- Per-user MSI: no administrator rights, no services, no background process, no auto-start.

## Privacy, in plain terms

- ShiftGate's code makes **no network requests** and contains **no telemetry, tracking or analytics**. It is not running unless Windows hands it a link or you open Settings.
- Links are not written to logs or error messages. The only place a link can be stored is Link History, and only after you turn it on.
- Windows components bundled with the app (Windows App SDK) follow Microsoft's terms and your Windows diagnostic data settings. Google Chrome and Windows keep their own histories and logs.
- Details and limits: [docs/privacy.md](docs/privacy.md).

## What ShiftGate is not

Separate browser environments keep **browser state** apart: cookies, sessions, cache, extensions. They are **not** an operating-system security boundary. All environments run under the same Windows account, can read the same files, share the same device, network and SSO state, and are visible to administrators and security software. Use separate Windows accounts, virtual machines or managed devices when you need real isolation or when your employer requires it.

## Install

Download `ShiftGate-<version>-x64.msi` from [Releases](../../releases), verify its SHA-256 against `SHA256SUMS.txt`, run it, then choose **ShiftGate** for HTTP and HTTPS in **Settings → Apps → Default apps**. ShiftGate never changes your default browser itself. Step by step: [docs/installation.md](docs/installation.md).

## Build from source

Requires Windows 10/11 x64, .NET SDK 10.0.404 and, for Native AOT and the MSI, Visual Studio Build Tools with MSVC.

```powershell
dotnet restore ChromeUrlRouter.slnx --locked-mode
dotnet build ChromeUrlRouter.slnx -c Release --no-restore
dotnet test --solution ChromeUrlRouter.slnx -c Release --no-build
```

The default test suite uses synthetic data and temporary folders only. Building the MSI (`tools\Build-Msi.ps1 -AcceptWixEula`) uses WiX Toolset 7, whose binaries are provided under the WiX Open Source Maintenance Fee EULA; whoever builds accepts it for themselves, see [CONTRIBUTING.md](CONTRIBUTING.md#building-the-installer) and [docs/RELEASING.md](docs/RELEASING.md).

Internal identifiers such as `ChromeURLRouter.exe` and `%LOCALAPPDATA%\ChromeURLRouter` come from the project's former name and are kept for compatibility with existing installations.

## Contributing, security, support

[CONTRIBUTING.md](CONTRIBUTING.md) · [SECURITY.md](SECURITY.md) (please report vulnerabilities privately) · [SUPPORT.md](SUPPORT.md) · [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md) · [CHANGELOG.md](CHANGELOG.md)

## License

ShiftGate is licensed under the [MIT License](LICENSE). Third-party components and their terms: [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt) (also installed next to `ChromeURLRouter.exe`).

Google Chrome is a trademark of Google LLC. Windows is a trademark of Microsoft Corporation. ShiftGate is an independent project and is not affiliated with or endorsed by Google or Microsoft.

<p align="center">Built by a Ukrainian developer. Designed for everyone.<br>© 2026 Anatolii Timofieiev</p>
