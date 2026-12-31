<div align="center">
  <img src="assets/snapdeck.png" alt="SnapDeck icon" width="84" height="84" />
  <h1>SnapDeck</h1>
  <p><strong>Native Windows 11 Pinned Edge Rail, Unified Dashboard Drawer & Pop-Out Host for Desktop Utilities</strong></p>

  <p>
    <a href="https://github.com/arpkan/snap-deck/releases/latest">
      <img src="https://img.shields.io/github/v/release/arpkan/snap-deck?style=flat-square&color=E11D48" alt="Latest Release" />
    </a>
    <a href="https://github.com/arpkan/snap-deck/actions/workflows/build-and-release.yml">
      <img src="https://img.shields.io/github/actions/workflow/status/arpkan/snap-deck/build-and-release.yml?style=flat-square&label=build" alt="Build Status" />
    </a>
    <img src="https://img.shields.io/badge/Windows%2011-ARM64%20%7C%20x64-0078D4?style=flat-square" alt="Windows 11 ARM64 & x64" />
    <img src="https://img.shields.io/badge/.NET%208-WPF%20%7C%200%20NuGet-512BD4?style=flat-square" alt=".NET 8 Zero NuGet" />
    <a href="LICENSE">
      <img src="https://img.shields.io/github/license/arpkan/snap-deck?style=flat-square" alt="MIT License" />
    </a>
  </p>
</div>

---

**SnapDeck** is the lightweight native Windows 11 host shell for the modular desktop widget suite (**[AudioRoute](https://github.com/arpkan/audio-route)**, **[CamTune](https://github.com/arpkan/cam-tune)**, **[CalQuick](https://github.com/arpkan/cal-quick)**, and **[TimePulse](https://github.com/arpkan/time-pulse)**).

Instead of juggling four separate floating windows and four system tray icons, SnapDeck pins a razor-slim **`48 px` Edge Icon Rail** to either side of your monitor, expands an anchored **`380 px` Unified Dashboard Drawer** on demand, and lets you **pop out (`↗`)** any live widget into its own independent floating window—and **dock (`↙`)** it straight back without losing state.

<div align="center">
  <table>
    <tr>
      <td align="center">
        <img src="docs/screenshots/snapdeck-single-dark.png" alt="SnapDeck Dark Mode — Pinned Edge Rail and Unified Drawer" width="380" /><br/>
        <sub><strong>Dark Mode</strong> — 48 px Pinned Edge Rail + Unified Dashboard Drawer</sub>
      </td>
      <td align="center">
        <img src="docs/screenshots/snapdeck-all-light.png" alt="SnapDeck Light Mode — All Docked Dashboard" width="380" /><br/>
        <sub><strong>Light Mode</strong> — ⊞ All Docked Multi-Widget View & Workspace Scenes</sub>
      </td>
    </tr>
    <tr>
      <td align="center" colspan="2">
        <img src="docs/screenshots/snapdeck-catalog-dark.png" alt="SnapDeck Module Catalog & Updates Popover" width="420" /><br/>
        <sub><strong>In-App Module Catalog & Updates</strong> — 1-click GitHub Releases install with SHA-256 + Authenticode verification</sub>
      </td>
    </tr>
  </table>
</div>

---

## Key Features

- **Permanent `48 px` Pinned Edge Icon Rail**
  - Magnetically snaps (`18 DIP`) to the **Right** or **Left** work-area edge on any monitor.
  - **Live Swap-as-You-Drag Reordering:** Press and drag any app icon vertically directly on the side rail to reorder apps live (or use right-click *Move Up / Move Down / Sort A–Z*, `⊞ All Docked` `↑`/`↓` buttons, or Settings).
  - Shows live `7×7` status micro-dots (active timer, muted mic, upcoming meeting alert) and `↗` pop-out badges.
  - Optional **`6 px` Edge Auto-Hide Peek** collapses the rail into a sleek translucent edge pill when unfocused and expands smoothly on hover or `Ctrl+Alt+D`.
- **Anchored Unified Dashboard Drawer (`340–760 DIP`, default `380 DIP`)**
  - Expanding, collapsing, or resizing the drawer shifts the window atomically via Win32 `SetWindowPos` so the pinned rail never moves (`ΔX = 0 px`).
  - **Single-Widget Mode:** Full native interactive view + optional secondary sidecar drawer (e.g., CamTune Live Preview or CalQuick Day Agenda).
  - **`⊞ All Docked` Mode & Workspace Scenes:** View all docked widgets stacked vertically—or auto-reflowed into a **2-column Bento grid** when widened past `640 DIP`—filtered by customizable scenes (`All`, `Meeting`, `Focus`).
  - **Drag cards between columns:** the card follows your pointer smoothly and an outline shows exactly where it will land. Other cards make room, then move up to close gaps. `Ctrl+Z` or the Undo button takes back a move or a Tidy, and 2-Col and 3-Col each keep their own layout.
  - **Every deck keeps its own size:** each All Docked preset and each app opens at the width and height you last gave it.
- **True Live `↗ Pop-out` & `↙ Dock`**
  - Re-parents the live WPF view into an independent borderless Fluent `PopoutHostWindow` with its own Always-on-Top pin, 2-axis resizing, and physical-pixel position memory—without resetting active timers, camera streams, or audio routes.
- **In-App Module Catalog, Updates & Standalone Handover**
  - Zero unsolicited background network traffic at startup; fetches `catalog.json` + GitHub `/releases/latest` only when you click **`+`**.
  - Enforces `SHA256SUMS.txt` integrity and Win32 `WinVerifyTrust` Authenticode inspection (with an optional *Require Signed Modules Only* policy toggle; see [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md)).
  - Detects already-running standalone sibling widgets and offers a 1-click **Move into SnapDeck** handover that links their portable settings folder and closes the duplicate standalone window gracefully.
- **Pure Portable, Zero-Dependency Architecture**
  - Built in **.NET 8 (WPF + WinForms tray)** with **zero third-party NuGet dependencies**.
  - Stores `snapdeck-settings.json` and `modules\*.Module.dll` cleanly beside `SnapDeck.exe` (no `%APPDATA%` clutter).
  - Single unified **Dark / Light / Auto** Fluent theme and per-monitor UI scaling (`85% – 160%`) synchronized live across every hosted widget.

---

## Compatible Suite Modules

| Module | Hotkey | Highlights | Standalone + Module Repo |
| :--- | :---: | :--- | :--- |
| **AudioRoute** | `Ctrl+Alt+M` | 1-tap system output/input switcher, mic mute badge, per-app volume & routing | [arpkan/audio-route](https://github.com/arpkan/audio-route) |
| **CamTune** | `Ctrl+Alt+N` | DirectShow webcam exposure/focus/WB tuning, presets & Media Foundation live preview sidecar | [arpkan/cam-tune](https://github.com/arpkan/cam-tune) |
| **CalQuick** | `Ctrl+Alt+K` | Month glance, natural-text quick-add, Outlook/Google/ICS sync & Day Agenda sidecar | [arpkan/cal-quick](https://github.com/arpkan/cal-quick) |
| **TimePulse** | `Ctrl+Alt+T` | 3 live world clocks with Open-Meteo weather & proportionally color-scaled visual timer | [arpkan/time-pulse](https://github.com/arpkan/time-pulse) |

Global deck toggle hotkey: **`Ctrl+Alt+D`** (shows/hides SnapDeck or expands from Edge Auto-Hide Peek).

---

## Installation

1. Download the single-file native executable for your architecture from the [Latest Release](https://github.com/arpkan/snap-deck/releases/latest):
   - **`SnapDeck-win-arm64.exe`** (Windows 11 on ARM64 — Snapdragon X / Surface)
   - **`SnapDeck-win-x64.exe`** (Windows 11 / 10 on x64)
2. Place `SnapDeck.exe` in any portable folder (e.g. `Programs\SnapDeck.exe`) and run it.
3. Click **`+`** on the rail to install any combination of suite modules from GitHub Releases—or drop `*.Module.dll` files directly into the `modules\` folder beside `SnapDeck.exe`.

**Uninstall:** Turn off *Start with Windows* in Settings (if enabled), quit SnapDeck from the tray icon, and delete `SnapDeck.exe`, `snapdeck-settings.json`, and the `modules\` folder.

---

## Code Signing & Verification

Official release binaries are built automatically from tagged commits by public GitHub Actions workflows and are currently **unsigned**. On first run, Windows SmartScreen may show an *"Unknown publisher"* warning (choose *More info → Run anyway* only if you downloaded from the official releases page).

Every release includes `SHA256SUMS.txt` and signed [GitHub Artifact Attestations](https://docs.github.com/en/actions/security-guides/using-artifact-attestations-to-establish-provenance-for-builds) (SLSA build provenance):

```powershell
# Verify build provenance with GitHub CLI
gh attestation verify SnapDeck-win-x64.exe --repo arpkan/snap-deck
```

See [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md) for verification details, release approval roles, and privacy policy.

---

## Building from Source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows:

```powershell
# Build both win-arm64 and win-x64 single-file executables
.\build.ps1 -Arch all

# Run the built-in headless unit + live WPF layout self-test suite
Start-Process -FilePath ".\dist\SnapDeck-win-arm64.exe" -ArgumentList "--selftest" -Wait -PassThru
Get-Content "$env:TEMP\snapdeck-selftest.txt"
```

---

## Plugin Architecture (`ISnapWidgetModule` v1)

SnapDeck loads native `*.Module.dll` assemblies into collectible `AssemblyLoadContext`s (stream-loaded so DLLs on disk are never file-locked during in-place updates) while sharing `SnapDeck.Contracts` (`ContractApiVersion = 1`) from the host's default ALC for exact interface type identity inside `PublishSingleFile` builds.

See [docs/snap-deck-spec-v1.html](docs/snap-deck-spec-v1.html) and [docs/snap-deck-ui-v1.html](docs/snap-deck-ui-v1.html) for the full product specification and interactive visual design reference.

---

## License

MIT License — see [LICENSE](LICENSE).
