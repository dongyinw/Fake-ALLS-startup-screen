# Fake-ALLS-startup-screen
Launcher Location
The entire folder can be placed in any drive and directory, for example:

E:\ALLS_HX2\

F:\Launcher\

C:\ALLSBoot\

It does not need to be on the same drive as the game.

Background Execution
Path: D:\\Package\startupdate.bat

Working Directory: D:\\Package

config.json has already been pre-configured, so you do not need to modify the paths again.

Normal Startup
Double-click:

Start-ALLSBoot.bat

If the Interface Fails to Appear
Double-click:

Start-ALLSBoot-DEBUG.bat

This version does not hide PowerShell, allowing you to directly view any WPF, XAML, or script errors. Take a screenshot of the error message to continue troubleshooting.

To Test Your Update BAT Only
Double-click:

Test-Target-BAT.bat

If this also fails, it means the issue lies within:

D:\\Package\start.bat

If this succeeds but Start-ALLSBoot-DEBUG.bat fails, it means the issue lies within the ALLS interface itself.

Important
startupdate.bat should ideally return an exit code at the end:

Success: exit /b 0

Failure: exit /b 1

If startupdate.bat itself needs to run continuously in the background without exiting, the ALLS interface will remain stuck displaying "Starting..." ("正在启动").
