# Contributing to ShiftGate

Thank you for helping. ShiftGate is in a **feature freeze until v1.0**: we accept bug fixes, reliability, security, accessibility, localization, documentation and test improvements. New features are discussed in an issue first and may be scheduled after v1.0.

## Before you start

- Search existing issues and discussions. For security problems, do **not** open an issue: follow [SECURITY.md](SECURITY.md).
- Use only synthetic data: `*.example`, `*.test` and `*.invalid` domains, made-up profile names. Never paste real links (they can contain tokens), real configuration files, Link History, Chrome profile data, logs with URLs or screenshots of real environments.

## Development setup

- Windows 11 x64, .NET SDK 10.0.404 (pinned by `global.json`), Git.
- For Native AOT and the MSI: Visual Studio Build Tools with the MSVC toolset; WiX CLI 7.0.1 for ICE validation (`dotnet tool install --global wix --version 7.0.1`).
- Projects: `src/Router.Core` (platform-neutral rules, configuration, profiles), `src/Router.Windows` (Chrome launch, files, history, Windows integration), `src/Router.Desktop` (WinUI 3 app, the EXE), `tests/*`, `installer/` (WiX), `tools/` (MSI build and checks). Central Package Management with lock files; production code depends only on Microsoft platform packages, and new dependencies need discussion.

```powershell
dotnet restore ChromeUrlRouter.slnx --locked-mode
dotnet build ChromeUrlRouter.slnx -c Debug --no-restore
dotnet test --solution ChromeUrlRouter.slnx -c Debug --no-build
```

The default test suite only uses temporary folders and fakes. Tests marked `Explicit` touch the real machine (installed Chrome, policies, real profile folders, processes). Run them only in a disposable Windows VM: `dotnet test --solution ChromeUrlRouter.slnx --explicit only`.

Do not run the built EXE with a URL or `--self-test` on your own machine without a `config.json` next to it: it would use your real `%LOCALAPPDATA%\ChromeURLRouter` and open real Chrome.

## Building the installer

```powershell
pwsh -File tools\Build-Msi.ps1 -AcceptWixEula -NoUserConfigCheck -NoHostIdentityCheck
```

publishes the app (Native AOT), builds the MSI with WiX Toolset 7, runs the ICE validation and the static checks of `tools\Test-Msi.ps1`, and writes `SHA256SUMS.txt` and an SPDX SBOM next to the MSI.

WiX 7 binaries are distributed under the [WiX Open Source Maintenance Fee EULA](https://wixtoolset.org/osmf/) (ID `wix7`). The repository does not accept it on anyone's behalf: `-AcceptWixEula` states that **you** (or your organization) have read and accept it, and the build stops without it. If you use WiX as part of revenue-generating activities with annual gross revenue of US$10,000 or more, check whether the maintenance fee applies to you. A CI system that builds the MSI accepts it in the name of whoever operates that CI. Do not install development MSIs over a released version.

`THIRD_PARTY_NOTICES.txt` is generated from the resolved packages: after a dependency change run `pwsh -File tools\New-ThirdPartyNotices.ps1` and commit the result; the MSI build refuses an outdated file. Versions and release steps: [docs/RELEASING.md](docs/RELEASING.md).

## Rules for changes

- Small, focused pull requests with tests. Do not weaken assertions or skip tests to make a change pass.
- Keep compatibility identifiers unchanged: ProgID `ChromeURLRouter.Url`, registry keys, `ChromeURLRouter.exe`, `%LOCALAPPDATA%\ChromeURLRouter`, the DPAPI entropy and history format, mutex names, MSI UpgradeCode and component IDs, profile IDs and folders, AppUserModelIDs. Changing one needs a migration and rollback plan agreed in an issue.
- The original link must reach Chrome unchanged. No network calls, telemetry, logging of URLs, services or auto-start.
- Product code must stay Native AOT and trimming compatible; no reflection-based serialization; no new dependencies without discussion.
- UI text: English and Ukrainian (`UiStrings`), same placeholders, no long dashes (a test enforces it).
- Update `CHANGELOG.md` (Unreleased) and docs with the change.

## Workflow (GitHub Flow)

`main` is always releasable and is changed only through pull requests. There are no long-lived `develop` or release branches.

1. **Issue.** Describe the bug or change first (skip for typos).
2. **Branch** from an up-to-date `main`, named by type: `fix/`, `feature/`, `docs/`, `chore/` or `refactor/`, for example `fix/chooser-focus`.
   ```powershell
   git switch main
   git pull
   git switch -c fix/chooser-focus
   ```
3. **Change and test** locally with the commands above.
4. **Commit** small, self-contained steps with a short imperative subject ("Keep the chooser focused after a theme change") and sign off each commit (see below):
   ```powershell
   git add <files>
   git commit -s
   ```
5. **Push** the branch and open a pull request against `main`; link the issue (`Fixes #123`).
   ```powershell
   git push -u origin fix/chooser-focus
   ```
6. **Review and CI.** The [CI workflow](.github/workflows/ci.yml) restores locked dependencies, builds Release with warnings as errors and runs the unit and integration tests on Windows. It must pass before merging.
7. **Merge** with *Squash and merge*; the branch is deleted automatically.
8. **Release.** The maintainer tags releases from `main` and publishes them by hand ([docs/RELEASING.md](docs/RELEASING.md)).

## Pull request checklist

See the [pull request template](.github/pull_request_template.md). CI does not build the MSI; changes to the app or installer should also pass the MSI build locally.

## Developer Certificate of Origin

Contributions are accepted under the [Developer Certificate of Origin 1.1](https://developercertificate.org/) (DCO); there is no Contributor License Agreement. Sign off every commit with `git commit -s`, which adds a line such as:

    Signed-off-by: Your Name <your-address@users.noreply.github.com>

By signing off you certify the DCO for that commit: you wrote it or otherwise have the right to submit it under the project license. Use a name and address you are comfortable publishing; GitHub's no-reply address works.

## License of contributions

By contributing you agree that your contribution is licensed under the project license, the [MIT License](LICENSE).
