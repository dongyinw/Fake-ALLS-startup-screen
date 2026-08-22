@echo off
cd /d "%~dp0"
echo ============================================================
echo ALLS HX2 DUAL SCREEN DEBUG
echo Launcher directory: %~dp0
echo Target BAT is configured in config.json
echo Expected target: C:/SDGB1.55/[Chinese filename].bat
echo ============================================================
echo.
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -STA -File "%~dp0ALLSBoot.ps1" -ConfigPath "%~dp0config.json"
echo.
echo PowerShell exit code: %ERRORLEVEL%
pause
