# ALLS HX2 启动器（独立 EXE 版）

本版本已由原 PowerShell 脚本升级为原生 C# WPF 可执行程序 **`ALLSBoot.exe`**（仅约 65 KB，基于 Windows 内置 .NET Framework 4.x，无需安装额外运行库，无 CMD/PowerShell 黑框闪烁），界面视觉参考 [ALLS-Boot-Simulator](https://github.com/Songyuhao114514/ALLS-Boot-Simulator) 优化。

## 主要特性

1. **原生单文件主程序 `ALLSBoot.exe`**：直接双击运行或加入开机自启，无需 VBS/PS1 包装；附带 `src\` 源码和 `Build-EXE.bat` 可随时重新编译。
2. **仿真 ALLS 启动界面**：
   - 纯白背景 `#FFFFFF` + 真实 ALLS 网络拓扑 Logo (`resources\logo.png`) + 原版动态加载动画 (`resources\logomode_load.gif`)。
   - 标准 `STEP 1` → `STEP 4` → `STEP 21` → `STEP 30` 阶段切换，异常时显示红橙呼吸闪烁 `ERROR 0010`。
   - 内置 **`F2` 系统菜单**，可直接在界面内修改模式、缩放、偏移、脚本路径与进程检测，并支持**一键开启/关闭开机自启**及**机台模式设置**（隐藏任务栏、隐藏桌面图标、替换默认 Shell、EmbeddedLogon 登录界面隐藏），修改前自动备份并生成独立恢复脚本 `restore-cabinet-mode.cmd`。
3. **双启动模式：支持有更新脚本（`startupdate.bat`）与无更新脚本（`start.bat` / `test.bat`）**：
   - **`auto`（默认自动识别）**：脚本文件名含 `update`（如 `startupdate.bat`）自动走**更新脚本模式**；不含 `update`（如 `start.bat`、`test.bat`、`.exe`）自动走**直接启动模式**。也可在 `F2` 菜单或 `config.json` 中手动切换 `"direct"` / `"updater"`，或直接运行 `Start-DirectMode.bat` / 复制 `config.direct.example.json` 为 `config.json`。
   - **直接启动模式（无更新脚本，适配音击 `start.bat` / 中二 `start.bat` / 舞萌 `test.bat`）**：
     - 完整走原版 ALLS 分阶段启动流程：`STEP 1`（启动中）→ `STEP 4`（网络设置中）→ `STEP 21`（游戏程序准备中）→ 启动 `start.bat` → `STEP 30`（稍后启动游戏程序）。
     - 使用独立 Shell 启动（不重定向 stdin/stdout 管道），彻底避免 `inject` / `mu3hook` / `amdaemon` / `pause` 因管道缓冲或关闭导致的挂起或退出异常。
   - **更新脚本模式（`startupdate.bat` + `UPDATE.ps1`）**：
     - 实时捕获标准输出（自动兼容 GBK/CP936 与 UTF-8，无中文乱码）并追踪 Windows BITS 下载进度，直接打印到 **`StatusText.Text`**。
4. **多游戏进程与窗口标题智能检测**：
   - `gameProcessName` 支持逗号分隔多个进程名，默认预设 **`sinmai.exe,mu3.exe,chusanApp.exe`**（开箱即用适配舞萌 `sinmai.exe`、音击 `mu3.exe`、中二 `chusanApp.exe`）。
   - 同时支持配置 **`gameWindowTitle`**（例如音击窗口标题 `Otoge`），并内置窗口标题回退匹配（即使填了窗口名也能准确识别游戏进程与主窗口），确认就绪后延迟 `exitDelayMs` 平滑关闭 ALLS 画面。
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
| `Start-DirectMode.bat` | 强制以**无更新脚本直接启动模式**启动（`ALLSBoot.exe --direct`，适配 `start.bat`） |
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
