Option Explicit

Dim shell
Dim fso
Dim baseDir
Dim ps1Path
Dim cfgPath
Dim cmd

Set shell = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")

baseDir = fso.GetParentFolderName(WScript.ScriptFullName)
ps1Path = fso.BuildPath(baseDir, "ALLSBoot.ps1")
cfgPath = fso.BuildPath(baseDir, "config.json")

cmd = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -File " & Chr(34) & ps1Path & Chr(34) & " -ConfigPath " & Chr(34) & cfgPath & Chr(34)

shell.Run cmd, 0, True
