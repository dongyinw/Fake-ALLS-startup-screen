@echo off
setlocal
cd /d "%~dp0"

set "TASK_NAME=ALLS Boot Launcher"
set "WRAPPER=%~dp0Start-ALLSBoot.vbs"

echo Creating scheduled task...
schtasks /Create /TN "%TASK_NAME%" /SC ONLOGON /RL HIGHEST /TR "%SystemRoot%\System32\wscript.exe \"%WRAPPER%\"" /F

if errorlevel 1 (
    echo.
    echo Failed. Run this file as Administrator.
    pause
    exit /b 1
)

echo.
echo Installed successfully.
pause
endlocal
