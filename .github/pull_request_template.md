## What and why

<!-- Link the issue. Feature freeze until v1.0: fixes, reliability, security, accessibility, localization, docs, tests. -->

## How it was tested

- [ ] `dotnet test --solution ChromeUrlRouter.slnx` (default suite) passes in Debug and Release
- [ ] New or changed behaviour has tests; no assertion weakened, no test skipped
- [ ] Native AOT publish and `--package-self-test` still pass (if Desktop or Windows layers changed)
- [ ] Explicit host tests run in a disposable VM (only if this change touches Chrome discovery, launching, shortcuts or policies)

## Compatibility and privacy

- [ ] No change to ProgID, registry keys, EXE name, data folder, DPAPI entropy or history format, mutex names, MSI UpgradeCode or component IDs, profile IDs or folders, AppUserModelIDs (or: migration and rollback described below)
- [ ] The original link still reaches Chrome unchanged; no network calls, telemetry or URL logging added
- [ ] Only synthetic data in code, tests, screenshots and this description
- [ ] UI text updated in English and Ukrainian, no long dashes
- [ ] CHANGELOG (Unreleased) and docs updated
- [ ] Every commit is signed off (`git commit -s`, see [CONTRIBUTING.md](../CONTRIBUTING.md#developer-certificate-of-origin))
