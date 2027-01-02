# Code Signing & Verification Policy — PopDeck

Official PopDeck release binaries are currently **unsigned**. Free code signing via the SignPath Foundation is not yet active for this project; this policy will be updated when code signing is enabled in a future release.

## 1. Scope & Artifact Verification

This policy applies to the **PopDeck** open-source Windows 11 desktop widget suite (and its standalone modular applications: **PopDeck**, **AudioRoute**, **CamTune**, **CalQuick**, **TimePulse**, and **JotPad**).

- **Release artifacts:** Official tagged release builds (`v*.*.*`) produced automatically by public GitHub Actions CI workflows from this repository (`PopDeck-win-arm64.exe`, `PopDeck-win-x64.exe`, and `SHA256SUMS.txt`).
- **Digital signatures & SmartScreen:** Release binaries are not yet Authenticode-signed, so Windows SmartScreen may display an *"Unknown publisher"* warning on first launch (*More info → Run anyway*).
- **Integrity & provenance verification:** Every tagged release includes:
  - `SHA256SUMS.txt` generated directly in GitHub Actions for checksum verification (also enforced by PopDeck's in-app module updater).
  - Signed [GitHub Artifact Attestations](https://docs.github.com/en/actions/security-guides/using-artifact-attestations-to-establish-provenance-for-builds) (SLSA build provenance via `actions/attest`), verifiable with the GitHub CLI:
    ```bash
    gh attestation verify PopDeck-win-x64.exe --repo arpkan/pop-deck
    ```
- **Untrusted builds:** Local developer builds, pull-request preview builds, untagged commits, or third-party binaries not built from this repository's source tree are not official releases.

## 2. Team Roles & Release Approval

This project is maintained by a solo developer. Multi-Factor Authentication (MFA) is enforced on the GitHub maintainer account.

| Role | Member | Responsibility |
|---|---|---|
| **Author / Committer** | `@arpkan` | Writes and commits open-source code to the public repository. |
| **Reviewer** | `@arpkan` | Reviews all changes and external pull requests before merging to `main`. |
| **Approver** | `@arpkan` | Reviews and tags official releases published via GitHub Actions. |

## 3. Privacy Policy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

- **No telemetry or analytics:** PopDeck collects zero usage metrics, crash telemetry, or personal data.
- **Optional user-initiated network calls:** Only when explicitly triggered by the user—such as checking/downloading optional sibling widget releases from GitHub (`github.com` / `api.github.com`), or in companion widgets when connecting user-authorized calendars (Microsoft Graph / Google Calendar / user-chosen `.ics` feeds) or task lists (Microsoft To Do / Google Tasks in JotPad) or optional live weather (Open-Meteo in TimePulse).
- **Local storage:** Settings are stored purely portably next to the executable (`popdeck-settings.json` and `<app>-settings.json`) and can be removed completely by deleting the application folder.

## 4. License & Clean Removal

- Licensed under an OSI-approved open-source license (see `LICENSE` in the repository root).
- **Installation & Removal:** Standalone portable executable—run directly with no hidden background services. To uninstall cleanly, turn off *Start with Windows* in Settings (if enabled), quit the app from the tray, and delete the application folder.
