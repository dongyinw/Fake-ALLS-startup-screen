using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace AllsBootLauncher
{
    /* Manages Windows logon autostart (Task Scheduler) and optional Cabinet/Handheld
       kiosk mode settings (hide taskbar, hide desktop icons, EmbeddedLogon, custom Shell).
       Captures a full backup and generates a standalone restore-cabinet-mode.cmd before
       modifying any registry value or scheduled task. */
    internal static class CabinetModeManager
    {
        internal const string TaskName = "ALLS Boot Launcher";
        internal const string BackupFileName = "cabinet-mode-backup.json";
        internal const string RestoreScriptFileName = "restore-cabinet-mode.cmd";

        private const string WinlogonPath = "Software\\Microsoft\\Windows NT\\CurrentVersion\\Winlogon";
        private const string EmbeddedLogonPath = "Software\\Microsoft\\Windows Embedded\\EmbeddedLogon";
        private const string ExplorerPolicyPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer";
        private const int SW_HIDE = 0;
        private const int SW_SHOW = 5;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string windowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string className, string windowName);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr handle, int command);

        private sealed class RegistryBackup
        {
            public List<ValueBackup> values { get; set; }
            public bool taskExisted { get; set; }
            public string taskXmlBase64 { get; set; }
        }

        private sealed class ValueBackup
        {
            public string hive { get; set; }
            public string key { get; set; }
            public string name { get; set; }
            public bool keyExisted { get; set; }
            public bool exists { get; set; }
            public string kind { get; set; }
            public string valueBase64 { get; set; }
            public string valueText { get; set; }
        }

        private sealed class RegistryTarget
        {
            internal string Hive;
            internal string Key;
            internal string Name;

            internal RegistryTarget(string hive, string key, string name)
            {
                Hive = hive;
                Key = key;
                Name = name;
            }
        }

        internal sealed class CabinetModeResult
        {
            public bool Success { get; set; }
            public string Message { get; set; }
            public string Warning { get; set; }
            public bool RequiresRestart { get; set; }
            public string BackupPath { get; set; }
            public string RestoreScriptPath { get; set; }

            public CabinetModeResult()
            {
                Success = false;
                Message = string.Empty;
                Warning = string.Empty;
                BackupPath = string.Empty;
                RestoreScriptPath = string.Empty;
            }
        }

        internal static bool IsAdministrator()
        {
            try
            {
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    var principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsAutostartTaskInstalled()
        {
            string output;
            int code = RunProcess("schtasks.exe", "/Query /TN \"" + TaskName + "\"", out output);
            return code == 0;
        }

        internal static CabinetModeResult ToggleQuickAutostart(bool enable, string exePath)
        {
            var result = new CabinetModeResult();
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            {
                result.Message = "找不到主程序 ALLSBoot.exe：" + exePath;
                return result;
            }

            string output;
            if (enable)
            {
                string args = "/Create /TN \"" + TaskName + "\" /SC ONLOGON /RL HIGHEST /TR " +
                    QuoteProcessArgument(QuotePath(exePath)) + " /F";
                int code = RunProcess("schtasks.exe", args, out output);
                if (code == 0)
                {
                    result.Success = true;
                    result.Message = "已开启开机自启动（任务计划程序：" + TaskName + "）。";
                }
                else
                {
                    result.Message = "开启开机自启动失败（需要管理员权限，错误码 " + code + "）。";
                }
            }
            else
            {
                int code = RunProcess("schtasks.exe", "/Delete /TN \"" + TaskName + "\" /F", out output);
                if (code == 0 || !IsAutostartTaskInstalled())
                {
                    result.Success = true;
                    result.Message = "已关闭开机自启动（已移除计划任务：" + TaskName + "）。";
                }
                else
                {
                    result.Message = "关闭开机自启动失败（需要管理员权限，错误码 " + code + "）。";
                }
            }
            return result;
        }

        internal static CabinetModeResult Apply(BootConfig config, string baseDir, string exePath)
        {
            var result = new CabinetModeResult();
            if (config == null) { result.Message = "配置不可用。"; return result; }
            if (string.IsNullOrWhiteSpace(baseDir)) { result.Message = "程序目录不可用。"; return result; }
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            {
                result.Message = "找不到主程序 ALLSBoot.exe：" + exePath;
                return result;
            }

            baseDir = Path.GetFullPath(baseDir);
            Directory.CreateDirectory(baseDir);

            string backupPath = Path.Combine(baseDir, BackupFileName);
            var existingBackup = LoadBackup(backupPath);
            if (existingBackup != null)
            {
                var restored = Restore(baseDir);
                if (!restored.Success)
                {
                    result.Message = "应用新设置前无法先还原旧备份：" + restored.Message;
                    return result;
                }
            }

            var targets = new List<RegistryTarget>();
            if (config.cabinetModifyShell) targets.Add(new RegistryTarget("HKCU", WinlogonPath, "Shell"));
            if (config.cabinetHideAutoLogonUI) targets.Add(new RegistryTarget("HKLM", EmbeddedLogonPath, "HideAutoLogonUI"));
            if (config.cabinetBrandingNeutral) targets.Add(new RegistryTarget("HKLM", EmbeddedLogonPath, "BrandingNeutral"));
            if (config.cabinetHideTaskbar) targets.Add(new RegistryTarget("HKCU", ExplorerPolicyPath, "NoTrayItemsDisplay"));
            if (config.cabinetHideDesktopIcons) targets.Add(new RegistryTarget("HKCU", ExplorerPolicyPath, "NoDesktop"));

            var backup = new RegistryBackup
            {
                values = new List<ValueBackup>(),
                taskExisted = false,
                taskXmlBase64 = string.Empty
            };

            bool backupReadFailed = false;
            foreach (var target in targets)
            {
                var snapshot = ReadValue(target);
                if (snapshot == null)
                {
                    AddWarning(result, "无法读取注册表项 " + target.Hive + "\\" + target.Key + "\\" + target.Name + "。");
                    backupReadFailed = true;
                    continue;
                }
                backup.values.Add(snapshot);
            }

            if (backupReadFailed)
            {
                result.Message = "注册表备份不完整，已取消应用机台模式。";
                return result;
            }

            if (existingBackup != null)
            {
                if (existingBackup.values == null) existingBackup.values = new List<ValueBackup>();
                foreach (var snapshot in backup.values)
                {
                    if (!ContainsValue(existingBackup.values, snapshot))
                        existingBackup.values.Add(snapshot);
                }
                backup = existingBackup;
            }
            else
            {
                string taskXml;
                int taskCode = QueryTaskXml(out taskXml);
                if (taskCode == 0)
                {
                    backup.taskExisted = true;
                    backup.taskXmlBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(taskXml ?? string.Empty));
                }
                else if (taskCode != 1 && config.cabinetUseTaskScheduler)
                {
                    AddWarning(result, "查询现有计划任务失败（错误码 " + taskCode + "）。");
                }
            }

            try
            {
                File.WriteAllText(backupPath, new JavaScriptSerializer().Serialize(backup), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                result.Message = "无法写入备份文件：" + ex.Message;
                return result;
            }

            string scriptPath = Path.Combine(baseDir, RestoreScriptFileName);
            try
            {
                File.WriteAllText(scriptPath, BuildRestoreScript(backup), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                result.Message = "无法生成恢复脚本 " + RestoreScriptFileName + "：" + ex.Message;
                return result;
            }

            result.BackupPath = backupPath;
            result.RestoreScriptPath = scriptPath;

            var failures = new List<string>();

            if (config.cabinetModifyShell)
            {
                string shellCmd = QuotePath(exePath) + " --shell";
                SetRegistryValue("HKCU", WinlogonPath, "Shell", shellCmd, RegistryValueKind.String, failures);
            }

            if (config.cabinetHideAutoLogonUI)
            {
                SetEmbeddedLogonValue("HideAutoLogonUI", 1, result, failures);
            }

            if (config.cabinetBrandingNeutral)
            {
                SetEmbeddedLogonValue("BrandingNeutral", 63, result, failures);
            }

            if (config.cabinetHideTaskbar)
            {
                SetRegistryValue("HKCU", ExplorerPolicyPath, "NoTrayItemsDisplay", 1, RegistryValueKind.DWord, failures);
                HideTaskbar();
            }

            if (config.cabinetHideDesktopIcons)
            {
                SetRegistryValue("HKCU", ExplorerPolicyPath, "NoDesktop", 1, RegistryValueKind.DWord, failures);
                HideDesktopIcons();
            }

            if (config.cabinetUseTaskScheduler)
            {
                string output;
                string taskTarget = QuotePath(exePath) + " --autostart";
                string args = "/Create /SC ONLOGON /TN \"" + TaskName + "\" /TR " + QuoteProcessArgument(taskTarget) + " /RL HIGHEST /F";
                int code = RunProcess("schtasks.exe", args, out output);
                if (code != 0)
                {
                    failures.Add("创建开机自启计划任务失败（需要管理员权限，错误码 " + code + "）。");
                }
            }

            if (failures.Count > 0)
            {
                var rollback = Restore(baseDir);
                if (!rollback.Success)
                {
                    failures.Add("自动回滚未完全成功：" + rollback.Message);
                }
            }

            result.Success = failures.Count == 0;
            result.RequiresRestart = result.Success &&
                (config.cabinetModifyShell || config.cabinetHideTaskbar || config.cabinetHideDesktopIcons ||
                 config.cabinetHideAutoLogonUI || config.cabinetBrandingNeutral);
            result.Message = result.Success
                ? "机台模式设置已应用！恢复脚本已生成：" + scriptPath
                : string.Join(" ", failures.ToArray()) + " 恢复脚本：" + scriptPath;
            return result;
        }

        internal static CabinetModeResult Restore(string baseDir)
        {
            var result = new CabinetModeResult();
            if (string.IsNullOrWhiteSpace(baseDir)) { result.Message = "程序目录不可用。"; return result; }
            baseDir = Path.GetFullPath(baseDir);
            string backupPath = Path.Combine(baseDir, BackupFileName);

            var failures = new List<string>();
            if (File.Exists(backupPath))
            {
                RegistryBackup backup;
                try
                {
                    backup = new JavaScriptSerializer().Deserialize<RegistryBackup>(File.ReadAllText(backupPath, Encoding.UTF8));
                    if (backup == null) throw new InvalidDataException("备份内容为空。");
                }
                catch (Exception ex)
                {
                    result.Message = "无法读取备份文件：" + ex.Message;
                    return result;
                }

                if (backup.values != null)
                {
                    foreach (var value in backup.values)
                    {
                        RestoreValue(value, failures);
                    }
                }

                string output;
                if (backup.taskExisted && !string.IsNullOrWhiteSpace(backup.taskXmlBase64))
                {
                    string xmlPath = Path.Combine(Path.GetTempPath(), "alls-cabinet-task-" + Guid.NewGuid().ToString("N") + ".xml");
                    try
                    {
                        File.WriteAllBytes(xmlPath, Convert.FromBase64String(backup.taskXmlBase64));
                        int code = RunProcess("schtasks.exe", "/Create /TN \"" + TaskName + "\" /XML \"" + xmlPath + "\" /F", out output);
                        if (code != 0) failures.Add("无法恢复原有计划任务（错误码 " + code + "）。");
                    }
                    catch (Exception ex)
                    {
                        failures.Add("无法恢复原有计划任务：" + ex.Message);
                    }
                    finally { TryDelete(xmlPath); }
                }
                else
                {
                    RunProcess("schtasks.exe", "/Delete /TN \"" + TaskName + "\" /F", out output);
                }

                // Remove backup after full restore so future applies capture a fresh baseline
                if (failures.Count == 0)
                {
                    TryDelete(backupPath);
                }
            }
            else
            {
                // Even if no backup file exists, cleanly remove our known policies & task
                string output;
                RunProcess("schtasks.exe", "/Delete /TN \"" + TaskName + "\" /F", out output);
                TryDeleteRegistryValue("HKCU", ExplorerPolicyPath, "NoTrayItemsDisplay");
                TryDeleteRegistryValue("HKCU", ExplorerPolicyPath, "NoDesktop");
            }

            RestoreTaskbarAndDesktop();

            result.Success = failures.Count == 0;
            result.RequiresRestart = result.Success;
            result.BackupPath = backupPath;
            result.RestoreScriptPath = Path.Combine(baseDir, RestoreScriptFileName);
            result.Message = result.Success
                ? "已恢复默认桌面、任务栏、注册表与自启动设置。"
                : string.Join(" ", failures.ToArray());
            return result;
        }

        internal static bool NeedsElevationForApply(BootConfig config)
        {
            if (config == null) return false;
            return config.cabinetUseTaskScheduler || config.cabinetHideAutoLogonUI || config.cabinetBrandingNeutral;
        }

        internal static bool RunElevatedSelf(string exePath, string arguments, out int exitCode)
        {
            exitCode = -1;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = arguments,
                    UseShellExecute = true,
                    Verb = "runas",
                    WorkingDirectory = Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return false;
                    p.WaitForExit();
                    exitCode = p.ExitCode;
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        internal static void ApplySessionDesktopHiding(BootConfig config)
        {
            if (config == null) return;
            if (config.cabinetHideTaskbar) HideTaskbar();
            if (config.cabinetHideDesktopIcons) HideDesktopIcons();
        }

        internal static void HideTaskbar()
        {
            try
            {
                ShowWindow(FindWindow("Shell_TrayWnd", null), SW_HIDE);
                ShowWindow(FindWindow("Shell_SecondaryTrayWnd", null), SW_HIDE);
            }
            catch { }
        }

        internal static void RestoreTaskbar()
        {
            try
            {
                ShowWindow(FindWindow("Shell_TrayWnd", null), SW_SHOW);
                ShowWindow(FindWindow("Shell_SecondaryTrayWnd", null), SW_SHOW);
            }
            catch { }
        }

        internal static void HideDesktopIcons()
        {
            try
            {
                ShowWindow(FindWindow("Progman", null), SW_HIDE);
                IntPtr worker = IntPtr.Zero;
                while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
                {
                    ShowWindow(worker, SW_HIDE);
                }
            }
            catch { }
        }

        internal static void RestoreDesktopIcons()
        {
            try
            {
                ShowWindow(FindWindow("Progman", null), SW_SHOW);
                IntPtr worker = IntPtr.Zero;
                while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
                {
                    ShowWindow(worker, SW_SHOW);
                }
            }
            catch { }
        }

        internal static void RestoreTaskbarAndDesktop()
        {
            RestoreTaskbar();
            RestoreDesktopIcons();
        }

        internal static void LaunchExplorerDesktop()
        {
            try
            {
                RestoreTaskbarAndDesktop();
                var explorers = Process.GetProcessesByName("explorer");
                bool running = explorers.Length > 0;
                foreach (var p in explorers) p.Dispose();
                if (!running)
                {
                    Process.Start("explorer.exe");
                }
            }
            catch { }
        }

        internal static string BuildRestoreScriptForTest(string sampleTaskName)
        {
            var b = new RegistryBackup
            {
                values = new List<ValueBackup>
                {
                    new ValueBackup { hive = "HKCU", key = ExplorerPolicyPath, name = "NoDesktop", exists = false, kind = "DWord" }
                },
                taskExisted = false
            };
            return BuildRestoreScript(b);
        }

        private static RegistryBackup LoadBackup(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var value = new JavaScriptSerializer().Deserialize<RegistryBackup>(File.ReadAllText(path, Encoding.UTF8));
                if (value == null || value.values == null) return null;
                return value;
            }
            catch { return null; }
        }

        private static bool ContainsValue(List<ValueBackup> values, ValueBackup target)
        {
            foreach (var v in values)
            {
                if (v != null && target != null &&
                    string.Equals(v.hive, target.hive, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(v.key, target.key, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(v.name, target.name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static void SetEmbeddedLogonValue(string name, int value, CabinetModeResult result, List<string> failures)
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(EmbeddedLogonPath, true))
                {
                    if (key == null)
                    {
                        AddWarning(result, "当前 Windows 版本未启用 EmbeddedLogon 组件，已跳过 " + name + "。");
                        return;
                    }
                    key.SetValue(name, value, RegistryValueKind.DWord);
                }
            }
            catch (Exception ex)
            {
                failures.Add("无法写入 EmbeddedLogon\\" + name + "：" + ex.Message);
            }
        }

        private static ValueBackup ReadValue(RegistryTarget target)
        {
            try
            {
                var root = Root(target.Hive);
                if (root == null) return null;
                using (var key = root.OpenSubKey(target.Key, false))
                {
                    var backup = new ValueBackup
                    {
                        hive = target.Hive,
                        key = target.Key,
                        name = target.Name,
                        keyExisted = key != null,
                        exists = false,
                        kind = "String",
                        valueBase64 = string.Empty,
                        valueText = string.Empty
                    };
                    if (key == null) return backup;
                    foreach (var name in key.GetValueNames())
                    {
                        if (!string.Equals(name, target.Name, StringComparison.OrdinalIgnoreCase)) continue;
                        backup.exists = true;
                        var val = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        var kind = key.GetValueKind(name);
                        backup.kind = kind.ToString();
                        backup.valueText = ValueText(val, kind);
                        backup.valueBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(backup.valueText ?? string.Empty));
                        break;
                    }
                    return backup;
                }
            }
            catch { return null; }
        }

        private static string ValueText(object value, RegistryValueKind kind)
        {
            if (value == null) return string.Empty;
            if (kind == RegistryValueKind.Binary) return Convert.ToBase64String((byte[])value);
            if (kind == RegistryValueKind.MultiString) return string.Join("\n", (string[])value);
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static void SetRegistryValue(string hive, string path, string name, object value,
            RegistryValueKind kind, List<string> failures)
        {
            try
            {
                var root = Root(hive);
                if (root == null) { failures.Add("注册表根键不可用：" + hive); return; }
                using (var key = root.CreateSubKey(path, true))
                {
                    if (key == null) { failures.Add("无法打开注册表路径：" + hive + "\\" + path); return; }
                    key.SetValue(name, value, kind);
                }
            }
            catch (Exception ex)
            {
                failures.Add("无法写入 " + hive + "\\" + path + "\\" + name + "：" + ex.Message);
            }
        }

        private static void TryDeleteRegistryValue(string hive, string path, string name)
        {
            try
            {
                var root = Root(hive);
                if (root == null) return;
                using (var key = root.OpenSubKey(path, true))
                {
                    if (key != null) key.DeleteValue(name, false);
                }
            }
            catch { }
        }

        private static void RestoreValue(ValueBackup value, List<string> failures)
        {
            if (value == null) return;
            try
            {
                var root = Root(value.hive);
                if (root == null) { failures.Add("注册表根键不可用：" + value.hive); return; }
                if (!value.exists)
                {
                    using (var key = root.OpenSubKey(value.key, true))
                    {
                        if (key != null) key.DeleteValue(value.name, false);
                    }
                    return;
                }
                using (var key = root.CreateSubKey(value.key, true))
                {
                    if (key == null) { failures.Add("无法打开注册表路径：" + value.hive + "\\" + value.key); return; }
                    key.SetValue(value.name, ParseValue(value.valueText, value.kind), ParseKind(value.kind));
                }
            }
            catch (Exception ex)
            {
                failures.Add("无法恢复 " + value.hive + "\\" + value.key + "\\" + value.name + "：" + ex.Message);
            }
        }

        private static object ParseValue(string value, string kind)
        {
            if (string.Equals(kind, "DWord", StringComparison.OrdinalIgnoreCase)) return Convert.ToInt32(value, CultureInfo.InvariantCulture);
            if (string.Equals(kind, "QWord", StringComparison.OrdinalIgnoreCase)) return Convert.ToInt64(value, CultureInfo.InvariantCulture);
            if (string.Equals(kind, "Binary", StringComparison.OrdinalIgnoreCase)) return Convert.FromBase64String(value ?? string.Empty);
            if (string.Equals(kind, "MultiString", StringComparison.OrdinalIgnoreCase)) return (value ?? string.Empty).Split(new[] { '\n' });
            return value ?? string.Empty;
        }

        private static RegistryValueKind ParseKind(string kind)
        {
            RegistryValueKind parsed;
            return Enum.TryParse<RegistryValueKind>(kind, true, out parsed) ? parsed : RegistryValueKind.String;
        }

        private static RegistryKey Root(string hive)
        {
            if (string.Equals(hive, "HKLM", StringComparison.OrdinalIgnoreCase)) return Registry.LocalMachine;
            if (string.Equals(hive, "HKCU", StringComparison.OrdinalIgnoreCase)) return Registry.CurrentUser;
            return null;
        }

        private static int QueryTaskXml(out string output)
        {
            return RunProcess("schtasks.exe", "/Query /TN \"" + TaskName + "\" /XML", out output);
        }

        private static int RunProcess(string fileName, string arguments, out string output)
        {
            output = string.Empty;
            try
            {
                var start = new ProcessStartInfo(fileName, arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Environment.CurrentDirectory
                };
                using (var process = Process.Start(start))
                {
                    if (process == null) return -1;
                    output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
                    process.WaitForExit();
                    return process.ExitCode;
                }
            }
            catch { return -1; }
        }

        private static string BuildRestoreScript(RegistryBackup backup)
        {
            var script = new StringBuilder();
            script.AppendLine("@echo off");
            script.AppendLine("setlocal");
            script.AppendLine("fltmc >nul 2>&1");
            script.AppendLine("if errorlevel 1 (");
            script.AppendLine("  powershell.exe -NoProfile -ExecutionPolicy Bypass -Command \"Start-Process -FilePath '%~f0' -Verb RunAs\"");
            script.AppendLine("  exit /b 0");
            script.AppendLine(")");
            if (backup.values != null)
            {
                foreach (var v in backup.values)
                {
                    if (v != null) script.AppendLine(BuildRestoreValueCommand(v));
                }
            }
            if (backup.taskExisted && !string.IsNullOrWhiteSpace(backup.taskXmlBase64))
            {
                script.Append("powershell.exe -NoProfile -ExecutionPolicy Bypass -Command \"");
                script.Append("$x=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('");
                script.Append(backup.taskXmlBase64);
                script.Append("')); $f=[IO.Path]::Combine([IO.Path]::GetTempPath(),'alls-cabinet-task-restore.xml'); [IO.File]::WriteAllText($f,$x); & schtasks.exe /Create /TN '");
                script.Append(TaskName.Replace("'", "''"));
                script.Append("' /XML $f /F; Remove-Item $f -Force -ErrorAction SilentlyContinue\"");
                script.AppendLine();
            }
            else
            {
                script.AppendLine("schtasks.exe /Delete /TN \"" + TaskName + "\" /F >nul 2>&1");
            }
            script.AppendLine(BuildRestoreWindowCommand());
            script.AppendLine("echo Cabinet mode settings restored. Sign out or restart Windows if Shell/Logon was changed.");
            script.AppendLine("pause");
            script.AppendLine("endlocal");
            return script.ToString();
        }

        private static string BuildRestoreWindowCommand()
        {
            const string source =
                "using System;using System.Runtime.InteropServices;" +
                "public static class AllsRestoreNative{" +
                "[DllImport(\"user32.dll\",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string c,string n);" +
                "[DllImport(\"user32.dll\",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p,IntPtr a,string c,string n);" +
                "[DllImport(\"user32.dll\")] static extern bool ShowWindow(IntPtr h,int c);" +
                "public static void Restore(){ShowWindow(FindWindow(\"Shell_TrayWnd\",null),5);" +
                "ShowWindow(FindWindow(\"Shell_SecondaryTrayWnd\",null),5);" +
                "ShowWindow(FindWindow(\"Progman\",null),5);IntPtr w=IntPtr.Zero;" +
                "while((w=FindWindowEx(IntPtr.Zero,w,\"WorkerW\",null))!=IntPtr.Zero)ShowWindow(w,5);}}";
            string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(source));
            return "powershell.exe -NoProfile -ExecutionPolicy Bypass -Command \"$s=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('" +
                encoded + "')); Add-Type $s; [AllsRestoreNative]::Restore()\"";
        }

        private static string BuildRestoreValueCommand(ValueBackup value)
        {
            var cmd = new StringBuilder();
            cmd.Append("powershell.exe -NoProfile -ExecutionPolicy Bypass -Command \"");
            cmd.Append("$p='");
            cmd.Append(value.hive == "HKLM" ? "HKLM:" : "HKCU:");
            cmd.Append("\\");
            cmd.Append(value.key.Replace("'", "''"));
            cmd.Append("'; $n='");
            cmd.Append((value.name ?? string.Empty).Replace("'", "''"));
            cmd.Append("'; ");
            if (!value.exists)
            {
                cmd.Append("Remove-ItemProperty -Path $p -Name $n -ErrorAction SilentlyContinue");
            }
            else if (string.Equals(value.kind, "DWord", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(value.kind, "QWord", StringComparison.OrdinalIgnoreCase))
            {
                cmd.Append("New-Item -Path $p -Force | Out-Null; New-ItemProperty -Path $p -Name $n -PropertyType ");
                cmd.Append(string.Equals(value.kind, "QWord", StringComparison.OrdinalIgnoreCase) ? "QWord" : "DWord");
                cmd.Append(" -Value ");
                cmd.Append(value.valueText);
                cmd.Append(" -Force | Out-Null");
            }
            else
            {
                cmd.Append("$b=[Convert]::FromBase64String('");
                cmd.Append(value.valueBase64 ?? string.Empty);
                cmd.Append("'); $v=[Text.Encoding]::UTF8.GetString($b); New-Item -Path $p -Force | Out-Null; New-ItemProperty -Path $p -Name $n -PropertyType ");
                cmd.Append(PowerShellKind(value.kind));
                cmd.Append(" -Value $v -Force | Out-Null");
            }
            cmd.Append("\"");
            return cmd.ToString();
        }

        private static string PowerShellKind(string kind)
        {
            if (string.Equals(kind, "ExpandString", StringComparison.OrdinalIgnoreCase)) return "ExpandString";
            if (string.Equals(kind, "MultiString", StringComparison.OrdinalIgnoreCase)) return "MultiString";
            return "String";
        }

        private static string QuotePath(string path)
        {
            return "\"" + (path ?? string.Empty).Replace("\"", string.Empty) + "\"";
        }

        private static string QuoteProcessArgument(string argument)
        {
            return "\"" + (argument ?? string.Empty).Replace("\"", "\\\"") + "\"";
        }

        private static void AddWarning(CabinetModeResult result, string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            result.Warning = string.IsNullOrWhiteSpace(result.Warning) ? message : (result.Warning + " " + message);
        }

        private static void TryDelete(string path)
        {
            try { if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) File.Delete(path); }
            catch { }
        }
    }
}
