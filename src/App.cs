using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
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

            string exeDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Environment.CurrentDirectory;
            string configPath = Path.Combine(exeDir, "config.json");
            string modeOverride = null;
            bool openMenuOnStart = false;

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
                else if (string.Equals(arg, "--menu", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(arg, "--settings", StringComparison.OrdinalIgnoreCase))
                {
                    openMenuOnStart = true;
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
                    var window = new AllsBootWindow(configPath, modeOverride, openMenuOnStart);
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
