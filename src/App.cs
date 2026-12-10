using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;

namespace AllsBootLauncher
{
    internal sealed class App : Application
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                // Enable system DPI awareness so physical screen coordinates match WPF cleanly
                SetProcessDPIAware();
            }
            catch { }

            string exePath = Assembly.GetExecutingAssembly().Location;
            string exeDir = Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory;
            string configPath = Path.Combine(exeDir, "config.json");
            string modeOverride = null;
            string launchModeOverride = null;
            bool openMenuOnStart = false;
            string elevatedAction = null;
            string resultFile = null;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i] ?? string.Empty;
                if ((string.Equals(arg, "--config", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(arg, "-ConfigPath", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(arg, "-c", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                {
                    configPath = args[++i];
                }
                else if ((string.Equals(arg, "--mode", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(arg, "-mode", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(arg, "-m", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                {
                    modeOverride = args[++i];
                }
                else if (string.Equals(arg, "--result", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    resultFile = args[++i];
                }
                else if (string.Equals(arg, "--elevated-autostart-on", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(arg, "--elevated-autostart-off", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(arg, "--elevated-cabinet-apply", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(arg, "--elevated-cabinet-restore", StringComparison.OrdinalIgnoreCase))
                {
                    elevatedAction = arg.ToLowerInvariant();
                }
                else if (string.Equals(arg, "--single", StringComparison.OrdinalIgnoreCase))
                {
                    modeOverride = "single";
                }
                else if (string.Equals(arg, "--dual", StringComparison.OrdinalIgnoreCase))
                {
                    modeOverride = "dual";
                }
                else if (string.Equals(arg, "--auto", StringComparison.OrdinalIgnoreCase))
                {
                    modeOverride = "auto";
                }
                else if (string.Equals(arg, "--direct", StringComparison.OrdinalIgnoreCase))
                {
                    launchModeOverride = "direct";
                }
                else if (string.Equals(arg, "--updater", StringComparison.OrdinalIgnoreCase))
                {
                    launchModeOverride = "updater";
                }
                else if (string.Equals(arg, "--menu", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(arg, "--settings", StringComparison.OrdinalIgnoreCase))
                {
                    openMenuOnStart = true;
                }
                else if (string.Equals(arg, "--autostart", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(arg, "--shell", StringComparison.OrdinalIgnoreCase))
                {
                    // Recognized launch flags used by Task Scheduler / Winlogon Shell
                }
                else if (!arg.StartsWith("-", StringComparison.Ordinal) && arg.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    configPath = arg;
                }
            }

            if (!Path.IsPathRooted(configPath))
            {
                configPath = Path.GetFullPath(Path.Combine(exeDir, configPath));
            }

            // Headless elevated system-settings helper mode (bypasses single-instance mutex)
            if (!string.IsNullOrEmpty(elevatedAction))
            {
                return HandleElevatedAction(elevatedAction, configPath, exePath, resultFile);
            }

            string mutexName = "Global\\ALLSBootLauncher_" + ComputeShortHash(configPath.ToLowerInvariant());
            bool createdNew;
            using (var mutex = new Mutex(true, mutexName, out createdNew))
            {
                if (!createdNew)
                {
                    return 0;
                }

                try
                {
                    var app = new App();
                    var window = new AllsBootWindow(configPath, modeOverride, launchModeOverride, openMenuOnStart);
                    app.Run(window);
                    return 0;
                }
                catch (Exception ex)
                {
                    try
                    {
                        string crashDir = Path.Combine(exeDir, "logs");
                        Directory.CreateDirectory(crashDir);
                        string crashFile = Path.Combine(crashDir, "crash-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                        File.AppendAllText(crashFile,
                            "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] FATAL: " + ex + Environment.NewLine,
                            Encoding.UTF8);
                    }
                    catch { }

                    MessageBox.Show("ALLS Boot Launcher 启动异常:\n" + ex.Message, "ALLS Boot Launcher",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    return 1;
                }
            }
        }

        private static int HandleElevatedAction(string action, string configPath, string exePath, string resultFile)
        {
            string baseDir = Path.GetDirectoryName(configPath) ?? Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory;
            CabinetModeManager.CabinetModeResult res;
            try
            {
                bool created;
                var cfg = BootConfig.Load(configPath, out created);
                if (action == "--elevated-autostart-on")
                {
                    res = CabinetModeManager.ToggleQuickAutostart(true, exePath);
                }
                else if (action == "--elevated-autostart-off")
                {
                    res = CabinetModeManager.ToggleQuickAutostart(false, exePath);
                }
                else if (action == "--elevated-cabinet-apply")
                {
                    res = CabinetModeManager.Apply(cfg, baseDir, exePath);
                }
                else
                {
                    res = CabinetModeManager.Restore(baseDir);
                }
            }
            catch (Exception ex)
            {
                res = new CabinetModeManager.CabinetModeResult();
                res.Message = "操作失败：" + ex.Message;
            }

            if (!string.IsNullOrWhiteSpace(resultFile))
            {
                try
                {
                    var payload = new JavaScriptSerializer().Serialize(res);
                    File.WriteAllText(resultFile, payload, new UTF8Encoding(false));
                }
                catch { }
            }

            return res.Success ? 0 : 1;
        }

        private static string ComputeShortHash(string text)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                var sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++)
                {
                    sb.Append(bytes[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }
    }
}
