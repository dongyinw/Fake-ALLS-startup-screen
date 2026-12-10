# Fake-ALLS-startup-screen

[中文说明 (README_中文.md)](README_中文.md)

A lightweight native Windows WPF boot screen launcher (`ALLSBoot.exe`, ~65 KB, zero extra runtime dependencies on Windows 10/11) simulating the SEGA ALLS HX2 boot screen while running an updater script (`startupdate.bat`) in the background and waiting for the target game process (`sinmai.exe`) to launch.

UI styling and boot flow are inspired by [Songyuhao114514/ALLS-Boot-Simulator](https://github.com/Songyuhao114514/ALLS-Boot-Simulator).

## Key Features

- **Native `.exe` Launcher (`ALLSBoot.exe`)**: Compiled directly with the built-in Windows .NET Framework 4.x C# compiler (`build.ps1` / `Build-EXE.bat`), eliminating PowerShell/VBS console flashes.
- **Authentic ALLS Boot UI**:
  - Clean `#FFFFFF` background, ALLS network logo (`resources/logo.png`), and animated loading GIF (`resources/logomode_load.gif`).
  - Staged boot progression (`STEP 1` -> `STEP 4` -> `STEP 21` -> `STEP 30`) and pulsing red-orange `ERROR 0010` error display.
  - Built-in **`F2` System Menu** (`Open-Settings.bat`) for live configuration, **one-click logon autostart toggle**, and optional **Cabinet/Handheld Mode** (Task Scheduler / hide taskbar & desktop icons / custom Winlogon Shell / EmbeddedLogon, with automatic registry backup and standalone `restore-cabinet-mode.cmd` recovery script).
- **Dual Launch Modes — Updater (`startupdate.bat`) & Direct (`start.bat` / `test.bat` / `.exe`)**:
  - `launchMode: "auto"` (default): Automatically uses **Updater Mode** for scripts containing `update` (e.g. `startupdate.bat`, streaming live stdout & Windows BITS download progress into `StatusText.Text`), and **Direct Mode** for plain game launchers (e.g. ONGEKI `start.bat`, CHUNITHM `start.bat`, maimai `test.bat`).
  - **Direct Mode (`--direct` / `Start-DirectMode.bat` / `config.direct.example.json`)**: Plays staged ALLS boot steps (`STEP 1` -> `STEP 4` -> `STEP 21` -> `STEP 30`) and launches `start.bat` via `UseShellExecute=true` without pipe redirection so `inject`/`mu3hook`/`amdaemon`/`pause` run natively without pipe buffering or broken pipes.
- **Multi-Game Process & Window Readiness Detection**:
  - Supports comma-separated process names (default `sinmai.exe,mu3.exe,chusanApp.exe` for maimai, ONGEKI, and CHUNITHM) plus optional `gameWindowTitle` matching (e.g. `Otoge`) and smart window-title fallback. The boot screen stays up until the game process and window are ready, then exits cleanly after `exitDelayMs`.
- **Single-Screen / Dual-Screen / Auto Display Modes**:
  - `auto` (default): Automatically selects `dual` when 2+ screens or a 2160×1920 combined dual-portrait display is detected, otherwise `single`.
  - `single`: Centered single-screen mode (`Start-SingleScreen.bat` / `ALLSBoot.exe --mode single`), with monitor switching in the `F2` menu.
  - `dual`: Synchronized 1P + 2P dual-screen mode spanning the virtual desktop (`Start-DualScreen.bat` / `ALLSBoot.exe --mode dual`), with configurable vertical offset (`dualScreenContentOffsetY: 420`) for maimai circular displays.

## Quick Start

1. Copy `ALLSBoot.exe`, `config.json`, and `resources/` into your game root directory (next to `startupdate.bat`).
2. Double-click `ALLSBoot.exe` (or `Start-SingleScreen.bat` / `Start-DualScreen.bat`).
3. Press `F2` anytime to open the System Menu, `F12` to view logs (`logs/boot-YYYYMMDD.log`), `R` to retry on error, or `Esc` to exit.
4. Run `Install-Autostart.bat` as Administrator to register `ALLSBoot.exe` for Windows logon autostart.

## Build from Source

Run `Build-EXE.bat` or:

```powershell
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

## Credits & Notice

UI layout, logo artwork (`resources/logo.png`), and spinner animation (`resources/logomode_load.gif`) reference [Songyuhao114514/ALLS-Boot-Simulator](https://github.com/Songyuhao114514/ALLS-Boot-Simulator). SEGA and ALLS trademarks/artwork belong to their respective owners.
