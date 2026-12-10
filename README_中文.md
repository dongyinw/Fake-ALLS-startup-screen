# ALLS HX2 启动器（独立 EXE 版）

本版本已由原 PowerShell 脚本升级为原生 C# WPF 可执行程序 **`ALLSBoot.exe`**（仅约 65 KB，基于 Windows 内置 .NET Framework 4.x，无需安装额外运行库，无 CMD/PowerShell 黑框闪烁），界面视觉参考 [ALLS-Boot-Simulator](https://github.com/Songyuhao114514/ALLS-Boot-Simulator) 优化。

## 主要特性

1. **原生单文件主程序 `ALLSBoot.exe`**：直接双击运行或加入开机自启，无需 VBS/PS1 包装；附带 `src\` 源码和 `Build-EXE.bat` 可随时重新编译。
2. **仿真 ALLS 启动界面**：
   - 纯白背景 `#FFFFFF` + 真实 ALLS 网络拓扑 Logo (`resources\logo.png`) + 原版动态加载动画 (`resources\logomode_load.gif`)。
   - 标准 `STEP 1` → `STEP 4` → `STEP 21` → `STEP 30` 阶段切换，异常时显示红橙呼吸闪烁 `ERROR 0010`。
   - 内置 **`F2` 系统菜单**，可直接在界面内修改模式、缩放、偏移、脚本路径与进程检测，并支持**一键开启/关闭开机自启**及**机台模式设置**（隐藏任务栏、隐藏桌面图标、替换默认 Shell、EmbeddedLogon 登录界面隐藏），修改前自动备份并生成独立恢复脚本 `restore-cabinet-mode.cmd`。
3. **同目录 `startupdate.bat` 状态监测 & 实时更新进度**：
   - 将 `ALLSBoot.exe`、`config.json`、`resources\` 直接放入游戏根目录（例如 `D:\SDEZ170\`），默认启动同目录下的 `.\startupdate.bat`。
   - 实时捕获 `startupdate.bat` / `UPDATE.ps1` 的标准输出（自动兼容 GBK/CP936 与 UTF-8，无中文乱码），将连接、重连、更新包、下载、解压、部署、推送等进度实时打印到 **`StatusText.Text`**。
   - **支持 Windows BITS 实时下载进度追踪**：当 `UPDATE.ps1` 使用 `Start-BitsTransfer` 下载资源包时，自动读取后台 BITS 任务进度，在 `StatusText.Text` 中实时显示百分比、已下载/总大小及网速（如 `正在下载 A001: 42% (112.0/268.0 MB, 15.5 MB/s)`）。
4. **`sinmai.exe` 进程与窗口就绪判定**：
   - 当跳过更新（未授权/离线/黑名单/资源已是最新）或更新完成启动游戏后，**不会立即关闭 ALLS 画面**。
   - 持续检测目标游戏进程 `sinmai.exe` 是否已启动且主窗口就绪（避免提前退出闪现 Windows 桌面），确认运行后再延迟 `exitDelayMs` 平滑关闭 HX2 画面。
5. **单屏 / 双屏 / 自动适配模式**：
   - `auto`（默认）：检测到 2 块及以上显示器，或单块 2160×1920 拼接/Surround 分辨率时自动启用双屏模式；否则自动启用单屏模式。
   - `single`：单屏居中模式（适配普通横屏 PC、单屏竖屏、掌机/手台，可按 `F2` 切换显示器）。
   - `dual`：双屏 1P + 2P 同步镜像模式（适配舞萌 2×1080×1920 机台，默认向下偏移 420px 对齐圆形屏幕中心）。

## 部署到游戏根目录（如 `D:\SDEZ170`）

将以下文件复制到游戏根目录（与 `startupdate.bat` 同级）：
- `ALLSBoot.exe`
- `config.json`
- `resources\`（包含 `logo.png` 与 `logomode_load.gif`）

如需自定义 Logo，只需替换 `resources\logo.png`，或将 `config.json` 中的 `logoPath` 改为 `.\logo.png`（根目录仍保留了你原来的旧版 `logo.png`）。

## 运行方式

| 方式 | 说明 |
| --- | --- |
| 直接双击 `ALLSBoot.exe` | 按 `config.json` 的 `displayMode` 启动（默认 `auto` 自动识别单/双屏） |
| `Start-SingleScreen.bat` | 强制以**单屏模式**启动（`ALLSBoot.exe --mode single`） |
| `Start-DualScreen.bat` | 强制以**双屏模式**启动（`ALLSBoot.exe --mode dual`） |
| `Open-Settings.bat` | 直接打开 `F2` 系统菜单进行可视化配置（`ALLSBoot.exe --menu`） |
| `Install-Autostart.bat` | 右键以管理员身份运行，将 `ALLSBoot.exe` 注册为开机自启任务 |
| `Remove-Autostart.bat` | 移除开机自启任务 |

## 常用快捷键

- `F2`：打开 / 关闭 ALLS 系统菜单（可视化调整单双屏、缩放、偏移、脚本和检测进程）
- `F12`：使用记事本打开当日运行日志（`logs\boot-YYYYMMDD.log`）
- `R`：报错界面下重新尝试启动
- `Esc`：退出启动器（受 `allowEscExit` 控制）

## `config.json` 核心配置说明

| 字段 | 默认值 | 说明 |
| --- | --- | --- |
| `platformName` | `"ALLS HX2"` | Logo 下方显示的基板型号文字 |
| `displayMode` | `"auto"` | 显示模式：`"auto"`（自动）/ `"single"`（单屏）/ `"dual"`（双屏） |
| `displayIndex` | `0` | 单屏模式使用的显示器索引（0 为主屏） |
| `batPath` | `".\\startupdate.bat"` | 要执行的更新/启动脚本，相对路径以 `ALLSBoot.exe` 所在目录为准 |
| `batWorkingDirectory` | `""` | 工作目录；留空时自动使用 `batPath` 所在目录 |
| `gameProcessName` | `"sinmai.exe"` | 必须检测到运行后才关闭 ALLS 画面的游戏进程名 |
| `waitForGameProcess` | `true` | 是否等待 `gameProcessName` 启动后才关闭启动画面 |
| `waitForGameWindow` | `true` | 是否等待游戏主窗口创建完成（防止闪现桌面，超过 `gameWindowFallbackSeconds` 会自动兜底放行） |
| `gameStartTimeoutSeconds` | `120` | 脚本结束后等待游戏进程启动的最大秒数（`0` 为无限等待） |
| `exitDelayMs` | `1500` | 检测到游戏窗口就绪后，延迟关闭 ALLS 画面的毫秒数 |
| `showUpdateProgress` | `true` | 是否将 `startupdate.bat` 的实时更新进度打印到 `StatusText.Text` |
| `trackBitsProgress` | `true` | 是否读取 Windows BITS 下载进度（百分比、MB、网速）打印到 `StatusText.Text` |
| `uiScalePercent` | `150` | 单屏模式界面缩放百分比（75–250） |
| `dualScreenUiScalePercent` | `135` | 双屏模式界面缩放百分比（75–250） |
| `singleScreenContentOffsetY` | `0` | 单屏模式垂直偏移（像素，`0` 为居中） |
| `dualScreenContentOffsetY` | `420` | 双屏模式垂直偏移（像素，舞萌机台圆形屏默认 `420`） |
| `logoPath` | `".\\resources\\logo.png"` | Logo 图片路径（找不到时回退到 `.\logo.png` 或文字） |
| `spinnerPath` | `".\\resources\\logomode_load.gif"` | 加载动画 GIF 路径 |

## 重新编译源码

如果修改了 `src\` 下的 C# 源码，双击 `Build-EXE.bat` 或运行 `build.ps1` 即可重新生成 `ALLSBoot.exe`。
