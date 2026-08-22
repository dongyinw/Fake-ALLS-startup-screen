param(
    [string]$ConfigPath = (Join-Path $PSScriptRoot "config.json")
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
Add-Type -AssemblyName System.Windows.Forms

# ---------------------------
# Basic helpers
# ---------------------------
function Write-BootLog {
    param([string]$Message, [string]$Level = "INFO")
    $line = "[{0}] [{1}] {2}" -f (Get-Date -Format "yyyy-MM-dd HH:mm:ss.fff"), $Level, $Message
    try {
        Add-Content -LiteralPath $script:LogFile -Value $line -Encoding UTF8
    } catch {}
}

function Resolve-RelativePath {
    param(
        [Parameter(Mandatory=$true)][string]$PathValue,
        [Parameter(Mandatory=$true)][string]$BaseDirectory
    )
    if ([System.IO.Path]::IsPathRooted($PathValue)) {
        return [System.IO.Path]::GetFullPath($PathValue)
    }
    return [System.IO.Path]::GetFullPath((Join-Path $BaseDirectory $PathValue))
}

# ---------------------------
# Config
# ---------------------------
if (-not (Test-Path -LiteralPath $ConfigPath)) {
    [System.Windows.MessageBox]::Show("找不到配置文件：`n$ConfigPath", "ALLS Boot Launcher") | Out-Null
    exit 2
}

$ConfigPath = (Resolve-Path -LiteralPath $ConfigPath).Path
$BaseDir = Split-Path -Parent $ConfigPath
$config = Get-Content -LiteralPath $ConfigPath -Raw -Encoding UTF8 | ConvertFrom-Json

$BatPath = Resolve-RelativePath -PathValue ([string]$config.batPath) -BaseDirectory $BaseDir
$BatWorkingDirectory = if ([string]::IsNullOrWhiteSpace([string]$config.batWorkingDirectory)) {
    Split-Path -Parent $BatPath
} else {
    Resolve-RelativePath -PathValue ([string]$config.batWorkingDirectory) -BaseDirectory $BaseDir
}

$InitialDelayMs = [Math]::Max(0, [int]$config.initialDelayMs)
$SuccessHoldMs = [Math]::Max(0, [int]$config.successHoldMs)
$LaunchHoldMs = if ($null -ne $config.launchHoldMs) { [Math]::Max(0, [int]$config.launchHoldMs) } else { 6000 }
$TimeoutSeconds = [Math]::Max(0, [int]$config.batTimeoutSeconds)
$RequireBatSuccess = [bool]$config.requireBatSuccess
$AllowEscExit = [bool]$config.allowEscExit
$AllowAltF4 = [bool]$config.allowAltF4
$TopMost = [bool]$config.topMost
$ShowCursor = [bool]$config.showCursor
$LogoPath = if ($null -ne $config.logoPath -and -not [string]::IsNullOrWhiteSpace([string]$config.logoPath)) { Resolve-RelativePath -PathValue ([string]$config.logoPath) -BaseDirectory $BaseDir } else { Resolve-RelativePath -PathValue ".\logo.png" -BaseDirectory $BaseDir }
$ContentOffsetY = if ($null -ne $config.contentOffsetY) {
    [double]$config.contentOffsetY
} else {
    420
}

$LogDir = Resolve-RelativePath -PathValue ([string]$config.logDirectory) -BaseDirectory $BaseDir
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
$script:LogFile = Join-Path $LogDir ("boot-{0}.log" -f (Get-Date -Format "yyyyMMdd"))
Write-BootLog "Launcher starting. Config=$ConfigPath"

# ---------------------------
# Single instance
# ---------------------------
$createdNew = $false
$sha = New-Object System.Security.Cryptography.SHA256Managed
$hashBytes = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($ConfigPath.ToLowerInvariant()))
$hashHex = -join ($hashBytes | ForEach-Object { $_.ToString("x2") })
$sha.Dispose()
$mutexName = "Global\ALLSBootLauncher_" + $hashHex.Substring(0,16)
$mutex = New-Object System.Threading.Mutex($true, $mutexName, [ref]$createdNew)

if (-not $createdNew) {
    Write-BootLog "Another launcher instance is already running." "WARN"
    exit 0
}

# ---------------------------
# WPF UI
# ---------------------------
[xml]$xaml = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="ALLS HX2 Boot"
        WindowStyle="None"
        WindowState="Normal"
        ResizeMode="NoResize"
        Background="#F4F4F2"
        ShowInTaskbar="False"
        Focusable="True">
    <Grid>
        <Grid.ColumnDefinitions>
            <ColumnDefinition Width="*"/>
            <ColumnDefinition Width="*"/>
        </Grid.ColumnDefinitions>

        <!-- 1P -->
        <Grid Grid.Column="0" ClipToBounds="True">
            <Canvas IsHitTestVisible="False" Opacity="0.28">
                <Line X1="0" Y1="110" X2="520" Y2="0" Stroke="#D9D9D6" StrokeThickness="1"/>
                <Line X1="0" Y1="150" X2="690" Y2="0" Stroke="#E3E3E0" StrokeThickness="1"/>
                <Line X1="0" Y1="190" X2="860" Y2="0" Stroke="#E8E8E5" StrokeThickness="1"/>
                <Ellipse Canvas.Left="250" Canvas.Top="60" Width="7" Height="7" Fill="#B9BBB9"/>
                <Ellipse Canvas.Left="330" Canvas.Top="93" Width="4" Height="4" Fill="#C8CAC8"/>
                <Line X1="254" Y1="63" X2="332" Y2="95" Stroke="#C8CAC8" StrokeThickness="1"/>
            </Canvas>

            <StackPanel HorizontalAlignment="Center"
                        VerticalAlignment="Center"
                        Width="520">
                <StackPanel.RenderTransform>
                    <TranslateTransform x:Name="ContentOffset1" Y="0"/>
                </StackPanel.RenderTransform>
                <Image x:Name="LogoImage1"
                       Width="460"
                       Height="145"
                       Stretch="Uniform"
                       Margin="0,0,0,24"/>



                <TextBlock x:Name="ProductText"
                           Text="ALLS HX2"
                           HorizontalAlignment="Center"
                           FontFamily="Segoe UI"
                           FontSize="24"
                           FontWeight="SemiBold"
                           Foreground="#2C3033"/>

                <TextBlock x:Name="StepText"
                           Text="步骤 1"
                           HorizontalAlignment="Center"
                           FontFamily="Microsoft YaHei UI"
                           FontSize="22"
                           FontWeight="SemiBold"
                           Foreground="#2C3033"
                           Margin="0,4,0,12"/>

                <StackPanel Orientation="Horizontal" HorizontalAlignment="Center">
                    <TextBlock x:Name="SpinnerText"
                               Text="◜"
                               FontFamily="Segoe UI Symbol"
                               FontSize="22"
                               Foreground="#8B969E"
                               VerticalAlignment="Center"
                               Margin="0,0,9,0"/>
                    <TextBlock x:Name="StatusText"
                               Text="正在启动"
                               FontFamily="Microsoft YaHei UI"
                               FontSize="20"
                               Foreground="#3A3E41"
                               VerticalAlignment="Center"/>
                </StackPanel>

                <TextBlock x:Name="DetailText"
                           Text=""
                           HorizontalAlignment="Center"
                           TextAlignment="Center"
                           TextWrapping="Wrap"
                           FontFamily="Microsoft YaHei UI"
                           FontSize="11"
                           Foreground="#7A7F82"
                           Margin="0,22,0,0"
                           Visibility="Collapsed"/>
            </StackPanel>

            <TextBlock x:Name="MaintenanceHint"
                       Text=""
                       HorizontalAlignment="Right"
                       VerticalAlignment="Bottom"
                       Margin="0,0,20,14"
                       FontFamily="Microsoft YaHei UI"
                       FontSize="10"
                       Foreground="#B5B7B8"/>
        </Grid>

        <!-- 2P: bound to 1P controls so every state change is mirrored -->
        <Grid Grid.Column="1" ClipToBounds="True">
            <Canvas IsHitTestVisible="False" Opacity="0.28">
                <Line X1="0" Y1="110" X2="520" Y2="0" Stroke="#D9D9D6" StrokeThickness="1"/>
                <Line X1="0" Y1="150" X2="690" Y2="0" Stroke="#E3E3E0" StrokeThickness="1"/>
                <Line X1="0" Y1="190" X2="860" Y2="0" Stroke="#E8E8E5" StrokeThickness="1"/>
                <Ellipse Canvas.Left="250" Canvas.Top="60" Width="7" Height="7" Fill="#B9BBB9"/>
                <Ellipse Canvas.Left="330" Canvas.Top="93" Width="4" Height="4" Fill="#C8CAC8"/>
                <Line X1="254" Y1="63" X2="332" Y2="95" Stroke="#C8CAC8" StrokeThickness="1"/>
            </Canvas>

            <StackPanel HorizontalAlignment="Center"
                        VerticalAlignment="Center"
                        Width="520">
                <StackPanel.RenderTransform>
                    <TranslateTransform x:Name="ContentOffset2" Y="0"/>
                </StackPanel.RenderTransform>
                <Image x:Name="LogoImage2"
                       Width="460"
                       Height="145"
                       Stretch="Uniform"
                       Margin="0,0,0,24"/>



                <TextBlock Text="{Binding Text, ElementName=ProductText}"
                           HorizontalAlignment="Center"
                           FontFamily="Segoe UI"
                           FontSize="24"
                           FontWeight="SemiBold"
                           Foreground="{Binding Foreground, ElementName=ProductText}"/>

                <TextBlock Text="{Binding Text, ElementName=StepText}"
                           HorizontalAlignment="Center"
                           FontFamily="Microsoft YaHei UI"
                           FontSize="22"
                           FontWeight="SemiBold"
                           Foreground="{Binding Foreground, ElementName=StepText}"
                           Margin="0,4,0,12"/>

                <StackPanel Orientation="Horizontal" HorizontalAlignment="Center">
                    <TextBlock Text="{Binding Text, ElementName=SpinnerText}"
                               FontFamily="Segoe UI Symbol"
                               FontSize="22"
                               Foreground="{Binding Foreground, ElementName=SpinnerText}"
                               VerticalAlignment="Center"
                               Margin="0,0,9,0"/>
                    <TextBlock Text="{Binding Text, ElementName=StatusText}"
                               FontFamily="Microsoft YaHei UI"
                               FontSize="20"
                               Foreground="{Binding Foreground, ElementName=StatusText}"
                               VerticalAlignment="Center"/>
                </StackPanel>

                <TextBlock Text="{Binding Text, ElementName=DetailText}"
                           Visibility="{Binding Visibility, ElementName=DetailText}"
                           HorizontalAlignment="Center"
                           TextAlignment="Center"
                           TextWrapping="Wrap"
                           FontFamily="Microsoft YaHei UI"
                           FontSize="11"
                           Foreground="{Binding Foreground, ElementName=DetailText}"
                           Margin="0,22,0,0"/>
            </StackPanel>

            <TextBlock Text="{Binding Text, ElementName=MaintenanceHint}"
                       HorizontalAlignment="Right"
                       VerticalAlignment="Bottom"
                       Margin="0,0,20,14"
                       FontFamily="Microsoft YaHei UI"
                       FontSize="10"
                       Foreground="{Binding Foreground, ElementName=MaintenanceHint}"/>
        </Grid>
    </Grid>
</Window>
'@

$reader = New-Object System.Xml.XmlNodeReader $xaml
$window = [Windows.Markup.XamlReader]::Load($reader)
$ProductText = $window.FindName("ProductText")
$StepText = $window.FindName("StepText")
$SpinnerText = $window.FindName("SpinnerText")
$StatusText = $window.FindName("StatusText")
$DetailText = $window.FindName("DetailText")
$MaintenanceHint = $window.FindName("MaintenanceHint")
$ContentOffset1 = $window.FindName("ContentOffset1")
$ContentOffset2 = $window.FindName("ContentOffset2")
$LogoImage1 = $window.FindName("LogoImage1")
$LogoImage2 = $window.FindName("LogoImage2")

# The maimai cabinet exposes the main circular display much lower than the
# geometric center of a 1080x1920 panel. Move both 1P/2P boot contents down
# together so they sit near the real circular display center.
if ($ContentOffset1) { $ContentOffset1.Y = $ContentOffsetY }
if ($ContentOffset2) { $ContentOffset2.Y = $ContentOffsetY }
Write-BootLog ("Content vertical offset: {0}px" -f $ContentOffsetY)

function Set-LogoImage {
    param($Control, [string]$PathValue)
    if ($null -eq $Control) { return }
    if (-not (Test-Path -LiteralPath $PathValue)) {
        Write-BootLog ("Logo file not found: {0}" -f $PathValue) "WARN"
        return
    }

    try {
        $uri = New-Object System.Uri($PathValue)
        $bmp = New-Object System.Windows.Media.Imaging.BitmapImage
        $bmp.BeginInit()
        $bmp.UriSource = $uri
        $bmp.CacheOption = [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad
        $bmp.EndInit()
        $Control.Source = $bmp
        Write-BootLog ("Loaded logo: {0}" -f $PathValue)
    }
    catch {
        Write-BootLog ("Failed to load logo: {0}" -f $_.Exception.Message) "WARN"
    }
}

Set-LogoImage -Control $LogoImage1 -PathValue $LogoPath
Set-LogoImage -Control $LogoImage2 -PathValue $LogoPath

$window.Topmost = $TopMost

# Span the complete Windows virtual desktop.
# On the cabinet: 1080x1920 (1P) + 1080x1920 (2P) => about 2160x1920.
$window.WindowStartupLocation = [System.Windows.WindowStartupLocation]::Manual
$window.Left   = [System.Windows.SystemParameters]::VirtualScreenLeft
$window.Top    = [System.Windows.SystemParameters]::VirtualScreenTop
$window.Width  = [System.Windows.SystemParameters]::VirtualScreenWidth
$window.Height = [System.Windows.SystemParameters]::VirtualScreenHeight

Write-BootLog ("Virtual desktop: Left={0}, Top={1}, Width={2}, Height={3}" -f `
    $window.Left, $window.Top, $window.Width, $window.Height)
Write-BootLog ("Windows screen count: {0}" -f [System.Windows.Forms.Screen]::AllScreens.Count)

if (-not $ShowCursor) {
    $window.Cursor = [System.Windows.Input.Cursors]::None
}

# ---------------------------
# Runtime state
# ---------------------------
$script:phase = "initial"
$script:process = $null
$script:stdoutTask = $null
$script:stderrTask = $null
$script:processStartedAt = $null
$script:targetLaunchedAt = $null
$script:successShownAt = $null
$script:errorMode = $false
$script:closingNormally = $false
$script:spinnerIndex = 0
$script:spinnerFrames = @("◜","◝","◞","◟")
$script:initialStartAt = Get-Date

function Show-ErrorScreen {
    param([string]$Title, [string]$Detail)
    $script:errorMode = $true
    $script:phase = "error"
    $ProductText.Text = "ALLS HX2"
    $StepText.Text = "错误"
    $SpinnerText.Text = "×"
    $SpinnerText.Foreground = "#C52720"
    $StatusText.Text = $Title
    $StatusText.Foreground = "#C52720"
    $DetailText.Text = $Detail
    $DetailText.Visibility = "Visible"
    $MaintenanceHint.Text = "F12：日志   R：重试"
    Write-BootLog "$Title - $Detail" "ERROR"
}

function Start-TargetBat {
    if (-not (Test-Path -LiteralPath $BatPath)) {
        Show-ErrorScreen "启动失败" "找不到 BAT 文件：$BatPath"
        return
    }

    try {
        $ProductText.Text = "ALLS HX2"
        $StepText.Text = "步骤 1"
        $StatusText.Text = "正在启动"
        $StatusText.Foreground = "#3A3E41"
        $DetailText.Visibility = "Collapsed"
        $MaintenanceHint.Text = ""
        $SpinnerText.Foreground = "#8B969E"

        # Important:
        # Do NOT wait for startupdate.bat to exit.
        # The updater may run for a long time while downloading/updating.
        # Launch it as an independent hidden cmd.exe process.
        $cmdArgs = '/d /s /c call "' + $BatPath + '"'

        Write-BootLog "Launching BAT (no-wait): $BatPath"
        Write-BootLog "Working directory: $BatWorkingDirectory"
        Write-BootLog "CMD args: $cmdArgs"

        $p = Start-Process `
            -FilePath $env:ComSpec `
            -ArgumentList $cmdArgs `
            -WorkingDirectory $BatWorkingDirectory `
            -WindowStyle Hidden `
            -PassThru

        if ($null -eq $p) {
            throw "无法创建后台 BAT 进程。"
        }

        $script:process = $p
        $script:processStartedAt = Get-Date
        $script:targetLaunchedAt = Get-Date
        $script:phase = "launched"

        $StepText.Text = "步骤 2"
        $StatusText.Text = "正在启动应用程序"
        Write-BootLog "BAT process started. PID=$($p.Id)"
    }
    catch {
        Show-ErrorScreen "启动失败" $_.Exception.Message
    }
}

function Retry-TargetBat {
    if (-not $script:errorMode) { return }
    try {
        if ($script:process -and -not $script:process.HasExited) {
            $script:process.Kill()
        }
    } catch {}

    $script:process = $null
    $script:stdoutTask = $null
    $script:stderrTask = $null
    $script:processStartedAt = $null
    $script:errorMode = $false
    $script:phase = "running"
    Start-TargetBat
}

function Complete-Success {
    $script:phase = "success"
    $script:successShownAt = Get-Date
    $StepText.Text = "步骤 2"
    $StatusText.Text = "正在启动应用程序"
    $StatusText.Foreground = "#3A3E41"
    $DetailText.Visibility = "Collapsed"
    $MaintenanceHint.Text = ""
    Write-BootLog "BAT completed successfully."
}

# Spinner
$spinnerTimer = New-Object Windows.Threading.DispatcherTimer
$spinnerTimer.Interval = [TimeSpan]::FromMilliseconds(110)
$spinnerTimer.Add_Tick({
    if (-not $script:errorMode) {
        $script:spinnerIndex = ($script:spinnerIndex + 1) % $script:spinnerFrames.Count
        $SpinnerText.Text = $script:spinnerFrames[$script:spinnerIndex]
    }
})

# State machine
$stateTimer = New-Object Windows.Threading.DispatcherTimer
$stateTimer.Interval = [TimeSpan]::FromMilliseconds(120)
$stateTimer.Add_Tick({
    try {
        switch ($script:phase) {
            "initial" {
                if (((Get-Date) - $script:initialStartAt).TotalMilliseconds -ge $InitialDelayMs) {
                    Start-TargetBat
                }
            }

            "running" {
                # Compatibility path used by Retry-TargetBat.
                Start-TargetBat
            }

            "launched" {
                # We intentionally do not wait for startupdate.bat to finish.
                # If it exits instantly with an error, catch that during the short hold window.
                if ($script:process -and $script:process.HasExited) {
                    $exitCode = $script:process.ExitCode
                    Write-BootLog "BAT exited during startup hold. ExitCode=$exitCode"

                    if ($RequireBatSuccess -and $exitCode -ne 0) {
                        Show-ErrorScreen "启动失败" "startupdate.bat 很快退出，退出代码：$exitCode"
                        return
                    }
                }

                if (((Get-Date) - $script:targetLaunchedAt).TotalMilliseconds -ge $LaunchHoldMs) {
                    $script:phase = "success"
                    $script:successShownAt = Get-Date
                }
            }

            "success" {
                if (((Get-Date) - $script:successShownAt).TotalMilliseconds -ge $SuccessHoldMs) {
                    $script:closingNormally = $true
                    $window.Close()
                }
            }
        }
    }
    catch {
        Show-ErrorScreen "内部错误" $_.Exception.Message
    }
})

$window.Add_PreviewKeyDown({
    param($sender, $e)

    if ($e.Key -eq [System.Windows.Input.Key]::F12) {
        if (Test-Path -LiteralPath $script:LogFile) {
            Start-Process -FilePath "notepad.exe" -ArgumentList @($script:LogFile)
        }
        $e.Handled = $true
        return
    }

    if ($e.Key -eq [System.Windows.Input.Key]::R -and $script:errorMode) {
        Retry-TargetBat
        $e.Handled = $true
        return
    }

    if ($e.Key -eq [System.Windows.Input.Key]::Escape -and $AllowEscExit) {
        $script:closingNormally = $true
        $window.Close()
        $e.Handled = $true
        return
    }

    if (($e.Key -eq [System.Windows.Input.Key]::F4) -and
        ([System.Windows.Input.Keyboard]::Modifiers -band [System.Windows.Input.ModifierKeys]::Alt) -and
        -not $AllowAltF4) {
        $e.Handled = $true
    }
})

$window.Add_Closing({
    param($sender, $e)

    if (-not $script:closingNormally -and -not $AllowAltF4 -and -not $AllowEscExit) {
        $e.Cancel = $true
        return
    }

    $spinnerTimer.Stop()
    $stateTimer.Stop()
    Write-BootLog "Launcher closing."
})

try {
    $spinnerTimer.Start()
    $stateTimer.Start()
    $window.Activate() | Out-Null
    [void]$window.ShowDialog()
}
finally {
    try {
        if ($mutex) {
            $mutex.ReleaseMutex() | Out-Null
            $mutex.Dispose()
        }
    } catch {}
}
