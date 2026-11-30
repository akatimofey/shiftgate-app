# Media for the README

This folder holds the screenshots and animations used by the README files. They are recorded by hand from the real application in a **disposable Windows 11 VM** with **synthetic data only**. Never capture a real machine, real profiles, real accounts or real links. Images are added through a pull request; the README links an image only after the file exists here.

## Planned files

| File | Content | Used in |
|---|---|---|
| `banner.png` | Optional wide hero image (1280 × 640). Until it exists, the README uses `assets/branding/shiftgate-social.png`. | top of README |
| `shiftgate-demo.gif` | Main demo: rule-based routing and the chooser (scenario A) | top of README |
| `automatic-routing.gif` | Adding a rule and seeing a link follow it (scenario B) | How it works |
| `chooser-minimal.png` | Chooser, Minimal style | Key features |
| `chooser-standard.png` | Chooser, Standard style | Key features |
| `settings-light.png` | Settings, Routing rules page, light theme | Screenshots |
| `settings-dark.png` | The same page, dark theme | Screenshots |
| `routing-rules.png` | Routing rules with the Test a link result | Screenshots |
| `profile-management.png` | Browser profiles page | Screenshots |
| `taskbar-management.png` | A profile's Windows integration section and the taskbar with separate profile groups | Screenshots |
| `link-history.png` | Link history page with synthetic entries | Screenshots |

## Routing diagram

`shiftgate-routing-flow.en.svg`, `shiftgate-routing-flow.uk.svg` and `shiftgate-routing-flow.ru.svg` illustrate How it works in `README.md`, `README.uk.md` and `README.ru.md`. They are hand-written, self-contained SVG files: CSS animation inside the file, no scripts, external fonts, images or stylesheets; with reduced motion turned on, a static version is shown. The three files are identical except for their visible text, title and description, so change graphics, geometry or timing in all three at once. The ShiftGate mark uses the geometry of [`assets/branding/shiftgate.svg`](../../assets/branding/shiftgate.svg). The apps on the source card are examples: ShiftGate picks the profile from the link's domain, the rules or the user's choice, never from the app.

## Test environment

- Windows 11 x64 VM, English UI, display 1920 × 1080 at **100 % scaling**, a plain wallpaper, no other apps or notifications (turn on Do not disturb). Hide the clock area if it shows anything personal.
- Google Chrome Stable, first run completed **without signing in** to a Google account; skip sync and extension prompts.
- ShiftGate installed from the release MSI and chosen for HTTP and HTTPS in Default apps.
- Profiles, created in ShiftGate Settings → Browser profiles:

  | Profile | Colour | Folder |
  |---|---|---|
  | Personal | default | standard Chrome folder |
  | Work | blue | `Chrome-Work` |
  | Lab | purple | `Chrome-Lab` |

  Open each new profile once from Settings so that Chrome finishes its first run in it.
- Rules (only reserved example domains, which resolve to a neutral page):

  | Domain | Scope | Profile |
  |---|---|---|
  | `example.com` | Exact | Personal |
  | `example.org` | Subdomains | Work |
  | `example.net` | Subdomains | Lab |

  `https://www.example.com/` has **no** rule (the `example.com` rule is Exact), so it shows the chooser.
- Link sources: desktop shortcuts created with right-click → New → Shortcut, target `https://example.org/`, `https://example.net/`, `https://www.example.com/`, named "Work portal", "Lab dashboard" and "Unknown site". Windows opens them with the default browser, exactly like a link from Outlook or Teams. Alternatively type the link into the Run dialog (Win + R).
- Link History for `link-history.png`: turn it on in General, keep **Remove sensitive URL data** on, then open the three shortcuts a few times.

## Scenario A: `shiftgate-demo.gif` (about 20 seconds)

1. Desktop with the three shortcuts and an empty taskbar (1 s).
2. Double-click **Work portal**: a Chrome window opens with the Work profile (blue). Hold 2 s.
3. Minimize it. Double-click **Lab dashboard**: a separate Lab window opens. Hold 2 s; the taskbar now shows two separate Chrome groups.
4. Double-click **Unknown site**: the chooser appears (Standard style). Hold 2 s so the domain and the profile list can be read.
5. Choose **Personal**: the link opens in the Personal window. Hold 2 s on the taskbar with three groups.

## Scenario B: `automatic-routing.gif` (about 25 seconds)

1. Open ShiftGate Settings → **Routing rules** (1 s).
2. Paste `https://docs.example.net/guide` into **Test a link**: the result shows the Lab rule. Hold 2 s.
3. Add the domain `www.example.com` with scope Exact and profile Work. Hold 1 s on the new row.
4. Paste `https://www.example.com/` into Test a link: it now shows Work. Hold 2 s.
5. Switch to the desktop and double-click **Unknown site**: it opens directly in Work, without the chooser. Hold 2 s.
6. Afterwards, remove the rule again so that the screenshots match the setup above.

## Screenshots

| File | How to capture |
|---|---|
| `chooser-minimal.png` | General → Chooser style **Minimal**; open **Unknown site**; capture the chooser window only. |
| `chooser-standard.png` | Chooser style **Standard**; the same link and crop. |
| `settings-light.png` | Settings → Routing rules, theme Light, window about 1100 × 720. |
| `settings-dark.png` | The same page and window size, theme Dark. |
| `routing-rules.png` | Routing rules with `https://docs.example.org/` in Test a link, result visible. |
| `profile-management.png` | Browser profiles page with Personal, Work and Lab; Work locked, nothing archived. |
| `taskbar-management.png` | A profile's Windows integration section (Browser profiles) next to the taskbar showing the three profile groups (capture the whole screen, then crop to the Settings window and the taskbar). |
| `link-history.png` | Link history page after a few visits; only `example.*` entries visible. |

## Composition and format

- Capture the **window**, not the whole screen, with a margin of about 16 px; keep the same window size for all Settings screenshots.
- Light theme by default; only `settings-dark.png` uses dark.
- PNG, width at most 1600 px. GIF: 12 to 15 fps, width 960 to 1280 px, under 8 MB each (ScreenToGif: reduce colours with the default encoder, remove duplicate frames, add 1 to 2 s pauses on key frames, no mouse-click effects or captions).
- Before committing, check every frame: no real names, accounts, domains, file paths, notifications or taskbar items other than ShiftGate and Chrome. Remove metadata (ScreenToGif writes none by default; for PNG from other tools, re-save without metadata).
- Alt text in the README describes what the image shows, for example "Chooser in Minimal style with the profiles Personal, Work and Lab".

## Adding the media

Create a branch such as `docs/readme-media`, add the files here, link them in `README.md`, `README.uk.md` and `README.ru.md` (replacing the `<!-- ... -->` placeholders), and open a pull request. Use [`assets/branding/`](../../assets/branding/) for logos; do not change the app icons in this folder.
