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
- **Real-Time `startupdate.bat` Progress in `StatusText.Text`**:
  - Place `ALLSBoot.exe`, `config.json`, and `resources/` directly in your game root (e.g., `D:\SDEZ170\`) to run `.\startupdate.bat` automatically.
  - Streams stdout/stderr with automatic GBK (CP936) / UTF-8 detection and prints live update, download, extraction, and deployment progress directly into `StatusText.Text`.
  - Tracks live Windows **BITS** (`Start-BitsTransfer`) download progress (percentage, MB transferred/total, and MB/s speed) via COM interop.
- **Game Process & Window Readiness Detection (`sinmai.exe`)**:
  - Whether updates were applied or skipped, the boot screen stays up until `sinmai.exe` is confirmed running and its main window is ready, then exits cleanly after `exitDelayMs`.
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
