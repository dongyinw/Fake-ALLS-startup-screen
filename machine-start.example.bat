@echo off
setlocal

rem ===== Example machine startup pipeline =====

rem 1) Automatic update
rem powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "D:\MaiMai\updater.ps1"
rem if errorlevel 1 exit /b 10

rem 2) Start remote coin client minimized
rem start "" /min "D:\MaiMai\CoinClient.bat"

rem 3) Start the game launcher
rem start "" "D:\MaiMai\test.bat"

exit /b 0
