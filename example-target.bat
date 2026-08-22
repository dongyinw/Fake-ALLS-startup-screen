@echo off
setlocal
rem This is only a demo target. Replace config.json -> batPath with your real BAT.

echo [%date% %time%] Example target started.
ping 127.0.0.1 -n 5 >nul

rem Put your updater / CoinClient / game launch commands here.
rem Example:
rem call "%~dp0YourUpdater.bat"
rem start "" "D:\MaiMai\Sinmai.exe"

echo [%date% %time%] Example target completed.
exit /b 0
