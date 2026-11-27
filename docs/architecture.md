# Architecture overview

ShiftGate is a .NET 10 desktop application for Windows, compiled with Native AOT and using WinUI 3 (Windows App SDK, unpackaged, self-contained). It has no service and no background process: Windows starts `ChromeURLRouter.exe` for each external link, and it exits after handing the link to Chrome.

## Solution layout

| Project | Role |
|---|---|
| `src/Router.Core` | Platform-neutral logic: configuration (schema, validation), profiles, URL policy, host normalization, Safe Links recognition, rule engine, Link History sanitization |
| `src/Router.Windows` | Windows layer behind interfaces: Chrome discovery and Authenticode check, Chrome policy guard, profile folder isolation, config and settings stores, Link History (DPAPI), command line, installer commands, shortcuts and shell integration, localization, inter-process locks |
| `src/Router.Desktop` | `ChromeURLRouter.exe`: entry point, chooser and Settings in WinUI 3, native error dialogs |
| `tests/*` | xUnit v3 on Microsoft.Testing.Platform: Core and Windows unit tests with temporary folders and fakes, integration tests of the real EXE in headless modes |
| `installer/` | WiX 7 per-user MSI |

## Link flow

1. Windows runs the registered command `"ChromeURLRouter.exe" "%1"`.
2. The command line accepts exactly one argument; a link is never interpreted as a switch.
3. The configuration is loaded (fail closed if invalid). `UrlPolicy` accepts only absolute `http`/`https` links without credentials, control characters or excessive length.
4. The rule engine picks a profile by host (for Safe Links, by the inner address). Without a rule, the chooser appears.
5. `ChromeLauncher` locates Chrome (App Paths, Program Files, per-user locations), verifies Google's Authenticode signature, checks the Chrome `UserDataDir` policy and that the profile folder path contains no junctions or symbolic links, then starts `chrome.exe --user-data-dir=<folder> -- <original link>` with an argument list (no shell).
6. If Link History is on, the entry is stored after the launch; a history failure never blocks the link.

## Data

`%LOCALAPPDATA%\ChromeURLRouter\`: `config.json` (rules and profiles, versioned schema; only schema 4 is read), `settings.json` (appearance, privacy), `history\<profile>\<yyyy-MM>.dat` (DPAPI-encrypted, optional), `icons\`, `shortcuts\`, `windows-integration.json`. Writes are atomic (temporary file and replace) and serialized between processes by named mutexes. A `config.json` next to the EXE takes precedence (used by tests and the installer's staging checks).

Chrome data stays in Chrome's folders under `%LOCALAPPDATA%\Google\`; ShiftGate never copies, moves or deletes it.

## Installer

Per-user MSI in `%LOCALAPPDATA%\Programs\Chrome URL Router`. Deferred custom actions run the installed EXE: `--package-self-test` (no user data), `--legacy-check` (refuses to take over a different existing registration), `--init-config` (creates a minimal configuration only if none exists). Major upgrades remove the previous version inside the same transaction, so a failed upgrade rolls back. Registration writes 14 values under `HKCU\Software\Classes` and `HKCU\Software\Clients`; the default browser (UserChoice) is never written.

## Compatibility identifiers

The project was formerly called Chrome URL Router. The EXE name, data folder, install folder, ProgID `ChromeURLRouter.Url`, registry keys, DPAPI entropy, mutex names and MSI UpgradeCode keep that name so existing installations keep working; renaming them requires a migration.
