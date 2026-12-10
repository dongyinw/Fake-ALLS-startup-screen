$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpfDir = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF"
$gac = "$env:WINDIR\Microsoft.NET\assembly"

if (-not (Test-Path -LiteralPath $compiler)) {
    throw "未找到 .NET Framework C# 编译器: $compiler"
}

function Find-WpfRef([string]$fileName, [string]$gacSubPath) {
    $wpfCandidate = Join-Path $wpfDir $fileName
    if (Test-Path -LiteralPath $wpfCandidate) { return $wpfCandidate }
    $gacCandidate = Join-Path $gac $gacSubPath
    if (Test-Path -LiteralPath $gacCandidate) { return $gacCandidate }
    throw "未找到程序集: $fileName"
}

$windowsBase = Find-WpfRef "WindowsBase.dll" "GAC_MSIL\WindowsBase\v4.0_4.0.0.0__31bf3856ad364e35\WindowsBase.dll"
$presentationCore = Find-WpfRef "PresentationCore.dll" "GAC_64\PresentationCore\v4.0_4.0.0.0__31bf3856ad364e35\PresentationCore.dll"
$presentationFramework = Find-WpfRef "PresentationFramework.dll" "GAC_MSIL\PresentationFramework\v4.0_4.0.0.0__31bf3856ad364e35\PresentationFramework.dll"
$systemXaml = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\System.Xaml.dll"
if (-not (Test-Path -LiteralPath $systemXaml)) {
    $systemXaml = Join-Path $gac "GAC_MSIL\System.Xaml\v4.0_4.0.0.0__b77a5c561934e089\System.Xaml.dll"
}

$outExe = Join-Path $root "ALLSBoot.exe"

Write-Host "正在编译 ALLSBoot.exe ..." -ForegroundColor Cyan
& $compiler /nologo /optimize+ /target:winexe /platform:x64 /utf8output `
    /out:"$outExe" `
    /reference:"$windowsBase" `
    /reference:"$presentationCore" `
    /reference:"$presentationFramework" `
    /reference:"$systemXaml" `
    /reference:System.Windows.Forms.dll `
    /reference:System.Drawing.dll `
    /reference:System.Web.Extensions.dll `
    "$root\src\App.cs" `
    "$root\src\BootConfig.cs" `
    "$root\src\BitsMonitor.cs" `
    "$root\src\UpdateStatusParser.cs" `
    "$root\src\CabinetModeManager.cs" `
    "$root\src\AllsBootWindow.cs"

if ($LASTEXITCODE -ne 0) {
    throw "编译失败，退出码: $LASTEXITCODE"
}

$sizeKb = [Math]::Round((Get-Item -LiteralPath $outExe).Length / 1KB, 1)
Write-Host "编译成功: $outExe ($sizeKb KB)" -ForegroundColor Green
