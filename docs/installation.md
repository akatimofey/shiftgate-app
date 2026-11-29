# Installation

## Requirements

- Windows 11 x64 (Windows 10 version 2004 or later is expected to work but not yet tested).
- Google Chrome Stable, installed per-machine or per-user. ShiftGate verifies that `chrome.exe` is signed by Google.
- No administrator rights: ShiftGate installs for the current user only.

## Install

1. Download `ShiftGate-<version>-x64.msi` and `SHA256SUMS.txt` from the [Releases](https://github.com/akatimofey/shiftgate-app/releases) page.
2. Verify the file:
   ```powershell
   (Get-FileHash .\ShiftGate-<version>-x64.msi -Algorithm SHA256).Hash
   ```
   The value must match the line in `SHA256SUMS.txt`.
3. Run the MSI. Pre-releases may be unsigned: Windows SmartScreen can show "Windows protected your PC". Only continue (More info → Run anyway) if the checksum matched.
4. At the end, Setup reminds you to choose the default browser.
5. Open **Settings → Apps → Default apps**, search for **ShiftGate**, and set it for **HTTP** and **HTTPS** (Windows may also offer `.htm`/`.html`; ShiftGate only registers for HTTP and HTTPS links). ShiftGate never changes this setting by itself.
6. Open **ShiftGate** from the Start menu to add browser profiles and rules ([configuration.md](configuration.md)).

Silent installation (for scripted setups): `msiexec /i ShiftGate-<version>-x64.msi /qn`. The default browser still has to be chosen by the user in Windows Settings.

## Upgrade and repair

Run a newer MSI: the previous version is replaced in one transaction and your rules, profiles, settings and Link History are kept. Installing an older version over a newer one is refused. Repair is available in **Settings → Apps → Installed apps → ShiftGate → Modify** (or by running the same MSI again).

## Uninstall

**Settings → Apps → Installed apps → ShiftGate → Uninstall**. The program files, shortcut and registration are removed. Your data in `%LOCALAPPDATA%\ChromeURLRouter` (rules, settings, Link History, icons) and all Chrome profile folders are **kept**. Delete that folder manually if you want to remove everything. If ShiftGate was your default browser, choose another one in Default apps afterwards.

## Where things are

| What | Where |
|---|---|
| Program | `%LOCALAPPDATA%\Programs\Chrome URL Router` (name kept for compatibility) |
| Data | `%LOCALAPPDATA%\ChromeURLRouter` |
| Chrome profile folders | `%LOCALAPPDATA%\Google\Chrome\User Data` (Personal) and `%LOCALAPPDATA%\Google\Chrome-<Name>` for profiles created in ShiftGate |
| Installer log (when troubleshooting) | `msiexec /i ShiftGate-<version>-x64.msi /l*v "%TEMP%\shiftgate-install.log"`; review it before sharing, it contains paths of your computer |
