# Troubleshooting

| Message or symptom | Cause | What to do |
|---|---|---|
| Links still open in another browser | ShiftGate is not the default for HTTP/HTTPS | Settings → Apps → Default apps → ShiftGate → set HTTP and HTTPS |
| "Google Chrome was not found. Install Chrome and try again." | Chrome Stable is not installed in a known location | install Google Chrome Stable |
| "Google Chrome was found, but its digital signature could not be verified." | `chrome.exe` is not signed by Google or the file is damaged | reinstall Chrome from google.com; do not replace `chrome.exe` with another browser |
| "A Chrome policy from your organization sets the profile folder (UserDataDir)…" | your organization manages Chrome profiles | ShiftGate cannot keep profiles separate under this policy; contact your IT team |
| "The profile folder path contains a junction or symbolic link…" | a folder in the profile path is redirected | use a normal folder; ShiftGate refuses redirected paths to keep profiles separate |
| "This profile is not set up yet. Open it once from Browser profiles in Settings…" | the profile's Chrome folder does not exist yet | open the profile once from Settings and finish Chrome's first-run screen |
| "The routing settings (config.json) are not valid…" | `config.json` was edited by hand or damaged | fix it in Settings, or restore your own backup of it if you have one |
| "This link is longer than 32,000 characters…" | the link exceeds the safe argument length | open it manually |
| Chooser appears for a Safe Links link that has a rule | the inner address cannot be read, is nested or looks like another domain | expected; choose the profile manually |
| Taskbar groups two profiles together | the shortcut was created before Chrome reported its window identity | Settings → Browser profiles → open the profile with Chrome running → **Repair shortcuts**, then unpin and pin again |
| Setup says "A newer version of ShiftGate is already installed" | downgrade attempt | uninstall the newer version first if you really need the older one |
| History page: "… saved history files could not be read or checked …" | files encrypted under another Windows account or installation, written by a newer version, damaged, set aside after damage, or locked at the moment | they are kept and not processed automatically; delete them with **Clear history** (one profile or all) if you do not need them |
| History page: "New links are not being saved for …" | this month's history file of that profile contains data that cannot be read | links still open normally; clear that profile's history to resume saving |
| "Sanitized … history files. … files could not be processed …" after turning on Remove sensitive URL data | some files could not be read, validated or rewritten | new links are already saved without sensitive data; the skipped files may still contain full links, delete them with **Clear history** |
| "Link history could not be accessed. The link was not opened. Try again." (Open again) | another ShiftGate process was using the history at that moment | try again |
| Setup refuses because rollback is disabled | Windows Installer rollback is turned off by policy | run Setup without `DISABLEROLLBACK` or uninstall the current version first |

## Collecting information for a bug report

- ShiftGate version: Settings → About.
- Installer problems: `msiexec /i ShiftGate-<version>-x64.msi /l*v "%TEMP%\shiftgate-install.log"`. The log contains paths of your computer but no links or Link History; review it before attaching.
- Never attach `config.json`, `settings.json`, the `history` folder or Chrome profile folders. Describe rules with synthetic domains.
