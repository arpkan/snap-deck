# PopDeck — Developer & Agent Guide

PopDeck is a lightweight native Windows 11 desktop host shell (.NET 8 WPF + WinForms tray, zero third-party NuGet dependencies) featuring a permanent `48 px` Pinned Edge Icon Rail, an anchored `380 px` Unified Dashboard Drawer (`Single-Widget`, `⊞ All Docked` Bento/Stack with Workspace Scenes, and Locked-Height Settings), independent `PopoutHostWindow` support (`↗ Pop-out` / `↙ Dock`), Edge Auto-Hide Peek (`6 px` handle), and an in-app SHA-256 + `WinVerifyTrust` Module Catalog & Updater.

## Architecture
- `PopDeck.Contracts/IPopWidgetModule.cs` — Minimal additive-only plugin contract (`ContractApiVersion = 1`, `IPopWidgetModule`, `IPopHostContext`, `WidgetBadgeState`).
- `src/Models.cs` — `DeckSettings`, `ModuleEntry`, `WorkspaceScene`, `CatalogManifest`, `LoadedModuleInstance`.
- `src/SettingsManager.cs` — Pure portable `popdeck-settings.json` directly beside `PopDeck.exe` (no `%APPDATA%` fallback/mirroring), `modules\` directory resolution, atomic writes, Windows `Run` startup helper.
- `src/ThemePalette.cs` — Unified Fluent Dark/Light frozen brush sets applied to both window and application resources.
- `src/ModuleLoader.cs` — Collectible `ModuleLoadContext` deferring `PopDeck.Contracts` and framework assemblies to `AssemblyLoadContext.Default`, stream-loaded DLLs (no file lock on disk), fault isolation, standalone mutex detection & graceful exit event signaling.
- `src/ModuleUpdater.cs` — User-initiated remote `popdeck-catalog.json` + GitHub `/releases/latest` resolver, `SHA256SUMS.txt` verification, Win32 `WinVerifyTrust` Authenticode check, atomic install into `modules\`, local `.PopDeck.dll` import.
- `src/HotkeyManager.cs` — `Ctrl+Alt+D` global toggle + dynamic registration of loaded module hotkeys (`Ctrl+Alt+M/N/K/T/J`).
- `src/TrayIconManager.cs` — Dual-state system tray icon (`popdeck.ico` / `popdeck-update.ico`) and suite context menu.
- `src/UiHelpers.cs` — Win32 monitor/atomic positioning helpers, safe WPF re-parenting (`DetachFromParent`), Fluent buttons/toggles/scrollbars, and crisp vector icons.
- `src/PopoutHostWindow.cs` — Independent borderless Fluent floating window for any popped-out module with live view re-parenting, optional sidecar drawer, 2-axis resizing, and physical-pixel persistence.
- `src/MainWindow.cs` — Permanent `48 px` rail, `6 px` peek handle, anchored Unified Drawer, Layer 20 floating popovers, and live WPF layout self-test.
- `src/App.cs` — Single-instance mutex (`Local\PopDeck_Net8_SingleInstance_Mutex`), show-window event, startup visibility truth table (`StartMinimized || !LastWindowVisible`), and `--selftest` runner.

## Building & Testing
```powershell
.\build.ps1 -Arch all
Start-Process -FilePath ".\dist\PopDeck-win-arm64.exe" -ArgumentList "--selftest" -Wait -PassThru
Get-Content "$env:TEMP\popdeck-selftest.txt"
```
