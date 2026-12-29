# Code Signing Policy — SnapDeck

Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

## 1. Scope & Signed Artifacts

This policy applies to the **SnapDeck** open-source Windows 11 desktop widget suite (and its standalone modular applications: **SnapDeck**, **AudioRoute**, **CamTune**, **CalQuick**, and **TimePulse**).

- **Signed binaries:** Official tagged release builds (`v*.*.*`) produced automatically by public GitHub Actions CI workflows from this repository (e.g., `SnapDeck-win-arm64.exe`, `SnapDeck-win-x64.exe`, and any corresponding release installers/packages).
- **Not signed:** Local developer builds, pull-request preview builds, untagged commits, or third-party binaries not built from this repository's source tree.
- **Certificate publisher:** Signed binaries display **SignPath Foundation** as the digital signature publisher.

## 2. Team Roles & Release Approval

This project is maintained by a solo developer. Multi-Factor Authentication (MFA) is enforced on both GitHub and SignPath accounts.

| Role | Member | Responsibility |
|---|---|---|
| **Author / Committer** | `@arpkan` | Writes and commits open-source code to the public repository. |
| **Reviewer** | `@arpkan` | Reviews all changes and external pull requests before merging to `main`. |
| **Approver** | `@arpkan` | Verifies the tagged GitHub Actions build artifact and manually approves each signing request in SignPath before publication. |

## 3. Privacy Policy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

- **No telemetry or analytics:** SnapDeck collects zero usage metrics, crash telemetry, or personal data.
- **Optional user-initiated network calls:** Only when explicitly triggered by the user—such as checking/downloading optional sibling widget releases from GitHub (`github.com` / `api.github.com`), or in companion widgets when connecting user-authorized calendars (Microsoft Graph / Google Calendar / user-chosen `.ics` feeds) or optional live weather (Open-Meteo in TimePulse).
- **Local storage:** Settings are stored purely portably next to the executable (`snapdeck-settings.json` and `<app>-settings.json`) and can be removed completely by deleting the application folder.

## 4. License & Clean Removal

- Licensed under an OSI-approved open-source license (see `LICENSE` in the repository root).
- **Installation & Removal:** Standalone portable executable—run directly with no hidden background services. To uninstall cleanly, turn off *Start with Windows* in Settings (if enabled), quit the app from the tray, and delete the application folder.
