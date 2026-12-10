@echo off
setlocal
cd /d "%~dp0"

set "TASK_NAME=ALLS Boot Launcher"
set "EXE_PATH=%~dp0ALLSBoot.exe"

if not exist "%EXE_PATH%" (
    echo [ERROR] Cannot find ALLSBoot.exe in %~dp0
    pause
    exit /b 1
)

echo Creating scheduled task for ALLSBoot.exe ...
schtasks /Create /TN "%TASK_NAME%" /SC ONLOGON /RL HIGHEST /TR "\"%EXE_PATH%\"" /F

if errorlevel 1 (
    echo.
    echo Failed. Please right-click and Run as Administrator.
    pause
    exit /b 1
)

echo.
echo Installed successfully: %EXE_PATH%
pause
endlocal
