# FAQ

**Does ShiftGate work with Edge, Firefox or Brave?**
Not yet. ShiftGate currently supports Google Chrome Stable only. Other browsers may be considered after v1.0.

**Why not just use Chrome's profile picker?**
Chrome decides which profile receives an external link. ShiftGate decides by domain before Chrome starts, and its profiles are separate Chrome environments with their own data folders and taskbar identity.

**Is my data sent anywhere?**
ShiftGate's code makes no network requests and has no telemetry. See [privacy.md](privacy.md) for bundled Microsoft components and Chrome's own behaviour.

**Does ShiftGate unwrap or bypass Microsoft Safe Links?**
No. Chrome always receives the original Safe Links URL, so the Safe Links check runs. ShiftGate only reads the inner address to choose the profile.

**Can ShiftGate set itself as the default browser?**
No, by design. Windows lets the user choose the default browser in Settings → Apps → Default apps.

**Do I need administrator rights?**
No. The MSI installs for the current user.

**What happens to my Chrome data when I remove a profile or uninstall ShiftGate?**
Nothing. ShiftGate never deletes Chrome folders. Uninstalling also keeps ShiftGate's own data folder.

**Is this a security sandbox?**
No. Separate browser environments separate browser state, not Windows security contexts. See [privacy.md](privacy.md#limits-of-browser-environment-separation).

**Why do paths still say "Chrome URL Router"?**
That was the project's earlier name. Internal identifiers keep it so that existing installations, the default browser choice and pinned shortcuts keep working.

**Is Link History always deleted after 12 months?**
For history files ShiftGate can read and validate, yes (with the 12 month setting). Files it cannot read, for example from another Windows installation or a newer version, are never deleted silently: the History page tells you about them and **Clear history** deletes them. See [privacy.md](privacy.md#history-files-that-cannot-be-read).

**Can I use ShiftGate at work?**
Check your employer's policies first. ShiftGate does not bypass managed Chrome policies and stops if the profile folder is managed.

**Is it faster than …?**
No performance claims are made yet; measurements are planned before v1.0.
