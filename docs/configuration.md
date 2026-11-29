# Configuration

Everything is configured in **ShiftGate Settings** (Start menu → ShiftGate). Changes are saved immediately; most can be undone from the confirmation message.

## Browser profiles

A *browser profile* in ShiftGate is a separate Chrome environment with its own user data folder.

- **Personal** is your standard Chrome folder. It cannot be removed, archived or renamed.
- **Add profile** creates a new profile with a readable folder `%LOCALAPPDATA%\Google\Chrome-<Name>`. The folder name stays the same if you rename the profile later.
- Open a new profile once from Settings to let Chrome finish its first run; until then links for it are not opened.
- **Lock** protects a profile from removal, archiving and renaming. **Archive** keeps it but routes its links to the chooser instead.
- Removing a profile from ShiftGate never deletes its Chrome folder.

## Routing rules

| Field | Meaning |
|---|---|
| Domain | a host such as `docs.example.com` (no scheme, path or port) |
| Scope | **Exact**: only this host. **Subdomains**: the host and all its subdomains, matched at label boundaries |
| Profile | where matching links open |

The longest matching domain wins: with `example.com` → Personal (Subdomains) and `docs.example.com` → Client A (Exact), `https://docs.example.com/x` opens in Client A and `https://www.example.com/` in Personal. Rules match the host only, never the path or query.

**Test a link** shows which rule and profile a link would use, without opening it. **Unknown links** (no rule) go to the chooser by default; you can choose a default profile instead.

## Chooser

Shows the profiles as buttons (Standard style) or icons only (Minimal style, set in General). Press a profile to open the link once, or use the pin option to open this domain there from now on (creates a rule). `Esc` cancels; the link is not opened. Warnings appear for lookalike domains and for Microsoft Safe Links.

## Microsoft Safe Links

Links wrapped by Outlook or Teams Safe Links are routed by the address inside the wrapper, while Chrome receives the original wrapped link so the Safe Links check still happens. If the inner address cannot be read, is not an `http`/`https` DNS name, is wrapped again, or looks like another domain, the chooser appears.

## Windows integration

For each profile ShiftGate can create desktop and Start menu shortcuts and an icon. The shortcut carries the taskbar identity that Chrome actually uses for that profile's window, read from a running window, so each profile groups and pins separately. Pin with the standard Windows taskbar menu; ShiftGate does not modify the taskbar.

**Profile icon.** Every profile except Personal has an icon, set in Browser profiles → Edit: generated from the profile colour and initials, or an `.ico` file you import (PNG- or BMP-encoded frames, up to 1 MB). The imported file is copied unchanged to `%LOCALAPPDATA%\ChromeURLRouter\icons`. Shortcuts use the icon. An imported icon is also shown in Browser profiles, the chooser (Standard and Minimal) and the Test a link result, at the frame that fits the display size and scaling; profiles with a generated icon show their colour square with the initial there, as does any icon that cannot be read. **Use generated icon** switches back. After you save a new icon, ShiftGate asks Windows to refresh the icon of that profile's shortcuts; the shortcuts and the icon path stay the same. Chrome windows that are not started from a pinned shortcut show Chrome's own icon. Personal shows the icon of the installed Google Chrome in the same places, read from the `chrome.exe` that ShiftGate opens links with; if Chrome is not found or its icon cannot be read, Personal shows its colour square.

## Link History

Off by default. When on, each opened link is stored per profile, encrypted for your Windows account. Retention: 12 months (default) or until the profile is removed; it applies to history files that ShiftGate can read and validate. **Remove sensitive URL data** (on by default for new installations) stores links without query, fragment and credentials; Safe Links then store only the destination domain.

The History page shows a notice when some history files cannot be read or checked (retention and sanitizing do not apply to them, and they may contain full links) or when new links are not being saved for a profile because this month's file contains data that cannot be read. **Clear history** deletes such files. See [privacy.md](privacy.md#history-files-that-cannot-be-read).

## General

Language (English, Українська), theme (system, light, dark), chooser style and names, Safe Links note, Link History switch.

## Files

Settings are stored in `%LOCALAPPDATA%\ChromeURLRouter\config.json` and `settings.json`. Editing them by hand is not supported; an invalid `config.json` stops routing (links are not opened) until it is fixed or restored from a backup.

`config.json` uses schema 4, the only format ShiftGate reads; files of earlier schemas are refused, not converted. Each profile has an `id` that never changes, also when the profile is renamed:

| Profile ID | Chrome folder |
|---|---|
| `Personal` | `%LOCALAPPDATA%\Google\Chrome\User Data` (fixed, never a `dataDirectory`) |
| `client-` and 32 hexadecimal digits (created by **Add profile**) | its `dataDirectory`, for example `Chrome-ClientA`, or `%LOCALAPPDATA%\Google\Chrome-Clients\<id>` for profiles without one |
| a *named* ID: ASCII letters and digits, starting with a letter, at most 40 characters | its `dataDirectory`, which it must have |

A named ID cannot be `Ask` or `Personal` in any letter case, nor a Windows device name such as `CON`, `NUL`, `COM1` or `LPT1`. A `dataDirectory` is `Chrome-` followed by 1 to 40 ASCII letters or digits (optionally `-2` to `-999`) and always lies directly under `%LOCALAPPDATA%\Google`. IDs are unique ignoring letter case, and no two profiles may use the same folder. ShiftGate never derives a Chrome folder from a profile's name.

An example with synthetic values is in [examples/config.demo.json](../examples/config.demo.json).
