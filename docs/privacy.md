# Privacy

ShiftGate sees every external link Windows hands to it, so it is designed to keep as little as possible.

## What ShiftGate does not do

- No network requests from ShiftGate's code. No telemetry, analytics, tracking, crash upload or update check.
- No service, background process, scheduled task or auto-start. It runs only while routing a link or while Settings is open.
- Links are never written to log files, error messages or diagnostics. Error dialogs describe the reason without the link.
- The default browser, Chrome policies and other security settings are never changed.

## What ShiftGate stores, and where

| Data | Location | Contains links? |
|---|---|---|
| Rules and profiles (`config.json`) | `%LOCALAPPDATA%\ChromeURLRouter` | domains you entered, no full links |
| Appearance and privacy settings (`settings.json`) | same | no |
| Link History (optional, off by default) | `history\<profile>\<yyyy-MM>.dat` | yes, encrypted |
| Icons, shortcut state (`windows-integration.json`) | same | no |

Uninstalling keeps this folder; delete it to remove everything.

## Link History

- Off until you turn it on. Stored per profile and calendar month, each file encrypted with Windows DPAPI for your Windows account.
- Retention, which you choose in General: **12 months** (default) or **until the profile is removed**. With 12 months, entries older than 12 months are removed automatically from history files that ShiftGate can read and validate. You can clear the history of one profile or all history at any time with **Clear history**.
- **Remove sensitive URL data** (on by default for new installations) stores new links without query string, fragment and embedded credentials. The host and path remain and may themselves be sensitive. For Safe Links only the destination domain is stored, and such entries cannot be reopened.
- Turning the option on can also sanitize links that are already stored; this cannot be undone. Deleted or rewritten data may still be recoverable from the disk by forensic tools (SSD, shadow copies).

### History files that cannot be read

ShiftGate never deletes or rewrites data just because it cannot read it. A history file can be unreadable or fail validation when, for example, it was encrypted under another Windows account or installation, it was written by a newer ShiftGate version, it is damaged, or it is temporarily locked by another program. Copies set aside after damage (`*.unreadable-*`) belong here too.

For such files:

- automatic removal after 12 months and **Remove sensitive URL data** do not apply, so they may still contain full links;
- the **History** page in Settings shows how many there are: "… saved history files could not be read or checked. Automatic deletion after 12 months and the removal of sensitive data do not apply to them, and they may contain full links. To delete them, use Clear history.";
- **Clear history** (for one profile or all profiles), turning history off with deletion, and removing a profile together with its history delete them. Only files in ShiftGate's own history format inside the profile's history folder are deleted; nothing is followed through links or junctions.

### When new links are not saved

If this month's history file of a profile contains data that cannot be read or comes from a newer version, ShiftGate does not add new entries to it, because saving would rewrite data it could not validate. Links still open normally. The **History** page names the affected profiles: "New links are not being saved for … : this month's history file contains data that could not be read." Saving resumes after you clear that profile's history, or with the next month's file.

### When sanitizing existing links is incomplete

If you turn on **Remove sensitive URL data** and choose to sanitize existing links, files that cannot be read, validated or rewritten are left unchanged. The setting still applies to all new links. ShiftGate then never reports the run as complete; it says that the skipped files may still contain full links and that **Clear history** deletes them, for example: "Sanitized … history files. … files could not be processed and were left unchanged; they may still contain full links. To delete them, use Clear history."

### Limits

DPAPI does not protect against programs running under your Windows account or against administrators. History combines links of several profiles in one folder of your Windows account, which weakens the separation between profiles compared to keeping it off. The footer of the Link history page says "Readable links kept for 12 months"; files that cannot be read are covered above.

## Limits of browser environment separation

Separate Chrome environments keep cookies, sessions, cache, extensions and saved passwords apart. They do not create separate Windows security contexts:

- all profiles run as the same Windows user and can access the same files;
- device identity, network, VPN, Windows sign-in and SSO tokens can be shared;
- links are visible to the operating system and security software in process command lines;
- administrators and endpoint security tools can see everything.

Use separate Windows accounts or devices if your work requires real isolation, and follow your employer's policies.

## Third-party components

ShiftGate bundles Microsoft Windows App SDK runtime files. Their behaviour, including diagnostic data, is governed by Microsoft's license terms and your Windows diagnostic data settings. Google Chrome and Windows keep their own browsing history and logs independently of ShiftGate.

## Development and tests

The build and test tools (.NET SDK, Microsoft.Testing.Platform) have their own telemetry, which the project's CI disables (`DOTNET_CLI_TELEMETRY_OPTOUT`, `TESTINGPLATFORM_TELEMETRY_OPTOUT`). This does not affect the installed application.
