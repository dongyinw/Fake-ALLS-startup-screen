using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace AllsBootLauncher
{
    internal sealed class BootConfig
    {
        public string platformName { get; set; }
        public string launchMode { get; set; }
        public string displayMode { get; set; }
        public int displayIndex { get; set; }
        public string batPath { get; set; }
        public string batWorkingDirectory { get; set; }
        public string batOutputEncoding { get; set; }
        public string gameProcessName { get; set; }
        public string gameWindowTitle { get; set; }
        public bool waitForGameProcess { get; set; }
        public bool waitForGameWindow { get; set; }
        public int gameWindowFallbackSeconds { get; set; }
        public int gameStartTimeoutSeconds { get; set; }
        public int initialDelayMs { get; set; }
        public int step4DelayMs { get; set; }
        public int step21DelayMs { get; set; }
        public int exitDelayMs { get; set; }
        public bool hideDirectWindow { get; set; }
        public bool requireBatSuccess { get; set; }
        public bool showUpdateProgress { get; set; }
        public bool trackBitsProgress { get; set; }
        public string language { get; set; }
        public int uiScalePercent { get; set; }
        public int dualScreenUiScalePercent { get; set; }
        public double singleScreenContentOffsetY { get; set; }
        public double dualScreenContentOffsetY { get; set; }
        public double? contentOffsetY { get; set; }
        public string logoPath { get; set; }
        public string spinnerPath { get; set; }
        public bool topMost { get; set; }
        public bool showCursor { get; set; }
        public bool allowEscExit { get; set; }
        public bool allowAltF4 { get; set; }
        public bool showHint { get; set; }
        public string logDirectory { get; set; }
        public string cabinetMode { get; set; }
        public bool cabinetUseTaskScheduler { get; set; }
        public bool cabinetHideTaskbar { get; set; }
        public bool cabinetHideDesktopIcons { get; set; }
        public bool cabinetModifyShell { get; set; }
        public bool cabinetHideAutoLogonUI { get; set; }
        public bool cabinetBrandingNeutral { get; set; }

        public BootConfig()
        {
            platformName = "ALLS HX2";
            launchMode = "auto";
            displayMode = "auto";
            displayIndex = 0;
            batPath = ".\\startupdate.bat";
            batWorkingDirectory = string.Empty;
            batOutputEncoding = "auto";
            gameProcessName = "sinmai.exe";
            gameWindowTitle = string.Empty;
            waitForGameProcess = true;
            waitForGameWindow = true;
            gameWindowFallbackSeconds = 15;
            gameStartTimeoutSeconds = 120;
            initialDelayMs = 1200;
            step4DelayMs = 1500;
            step21DelayMs = 800;
            exitDelayMs = 1500;
            hideDirectWindow = true;
            requireBatSuccess = true;
            showUpdateProgress = true;
            trackBitsProgress = true;
            language = "zh-CN";
            uiScalePercent = 150;
            dualScreenUiScalePercent = 135;
            singleScreenContentOffsetY = 0;
            dualScreenContentOffsetY = 420;
            contentOffsetY = null;
            logoPath = ".\\resources\\logo.png";
            spinnerPath = ".\\resources\\logomode_load.gif";
            topMost = true;
            showCursor = false;
            allowEscExit = true;
            allowAltF4 = false;
            showHint = false;
            logDirectory = ".\\logs";
            cabinetMode = "scheduler";
            cabinetUseTaskScheduler = false;
            cabinetHideTaskbar = false;
            cabinetHideDesktopIcons = false;
            cabinetModifyShell = false;
            cabinetHideAutoLogonUI = false;
            cabinetBrandingNeutral = false;
        }

        internal static BootConfig Load(string path, out bool createdDefault)
        {
            createdDefault = false;
            if (!File.Exists(path))
            {
                var def = new BootConfig();
                def.Normalize();
                try
                {
                    def.Save(path);
                    createdDefault = true;
                }
                catch { }
                return def;
            }

            string raw = File.ReadAllText(path, Encoding.UTF8);
            var serializer = new JavaScriptSerializer();
            var cfg = serializer.Deserialize<BootConfig>(raw);
            if (cfg == null)
            {
                cfg = new BootConfig();
            }

            // Backward compatibility: if old config only has contentOffsetY and no dualScreenContentOffsetY
            if (cfg.contentOffsetY.HasValue && raw.IndexOf("dualScreenContentOffsetY", StringComparison.OrdinalIgnoreCase) < 0)
            {
                cfg.dualScreenContentOffsetY = cfg.contentOffsetY.Value;
            }

            cfg.Normalize();
            return cfg;
        }

        internal void Normalize()
        {
            if (string.IsNullOrWhiteSpace(platformName)) platformName = "ALLS HX2";
            launchMode = NormalizeLaunchMode(launchMode);
            displayMode = NormalizeDisplayMode(displayMode);
            if (displayIndex < 0) displayIndex = 0;
            if (string.IsNullOrWhiteSpace(batPath)) batPath = ".\\startupdate.bat";
            batWorkingDirectory = batWorkingDirectory ?? string.Empty;
            if (string.IsNullOrWhiteSpace(batOutputEncoding)) batOutputEncoding = "auto";
            gameProcessName = (gameProcessName ?? "sinmai.exe").Trim();
            gameWindowTitle = (gameWindowTitle ?? string.Empty).Trim();
            if (gameWindowFallbackSeconds < 0) gameWindowFallbackSeconds = 0;
            if (gameWindowFallbackSeconds > 300) gameWindowFallbackSeconds = 300;
            if (gameStartTimeoutSeconds < 0) gameStartTimeoutSeconds = 0;
            if (gameStartTimeoutSeconds > 3600) gameStartTimeoutSeconds = 3600;
            if (initialDelayMs < 0) initialDelayMs = 0;
            if (initialDelayMs > 30000) initialDelayMs = 30000;
            if (step4DelayMs < 0) step4DelayMs = 0;
            if (step4DelayMs > 30000) step4DelayMs = 30000;
            if (step21DelayMs < 0) step21DelayMs = 0;
            if (step21DelayMs > 30000) step21DelayMs = 30000;
            if (exitDelayMs < 0) exitDelayMs = 0;
            if (exitDelayMs > 60000) exitDelayMs = 60000;
            language = NormalizeLanguage(language);
            if (uiScalePercent < 75 || uiScalePercent > 250) uiScalePercent = 150;
            if (dualScreenUiScalePercent < 75 || dualScreenUiScalePercent > 250) dualScreenUiScalePercent = 135;
            if (double.IsNaN(singleScreenContentOffsetY) || double.IsInfinity(singleScreenContentOffsetY)) singleScreenContentOffsetY = 0;
            if (double.IsNaN(dualScreenContentOffsetY) || double.IsInfinity(dualScreenContentOffsetY)) dualScreenContentOffsetY = 420;
            if (string.IsNullOrWhiteSpace(logoPath)) logoPath = ".\\resources\\logo.png";
            if (string.IsNullOrWhiteSpace(spinnerPath)) spinnerPath = ".\\resources\\logomode_load.gif";
            if (string.IsNullOrWhiteSpace(logDirectory)) logDirectory = ".\\logs";
            cabinetMode = NormalizeCabinetMode(cabinetMode);
            contentOffsetY = null;
        }

        internal static string NormalizeCabinetMode(string value)
        {
            if (string.Equals(value, "shell", StringComparison.OrdinalIgnoreCase)) return "shell";
            if (string.Equals(value, "hidden", StringComparison.OrdinalIgnoreCase)) return "hidden";
            return "scheduler";
        }

        internal static string NormalizeLaunchMode(string value)
        {
            if (string.Equals(value, "direct", StringComparison.OrdinalIgnoreCase)) return "direct";
            if (string.Equals(value, "updater", StringComparison.OrdinalIgnoreCase)) return "updater";
            return "auto";
        }

        internal bool IsDirectModeResolved(string resolvedBatPath)
        {
            if (string.Equals(launchMode, "direct", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(launchMode, "updater", StringComparison.OrdinalIgnoreCase)) return false;

            // Auto mode: treat scripts named *update* as updater mode, everything else (e.g. start.bat, test.bat, *.exe) as direct launch mode
            string fileName = string.Empty;
            try { fileName = Path.GetFileName(resolvedBatPath ?? batPath ?? string.Empty) ?? string.Empty; }
            catch { fileName = resolvedBatPath ?? batPath ?? string.Empty; }

            return fileName.IndexOf("update", StringComparison.OrdinalIgnoreCase) < 0;
        }

        internal static string NormalizeDisplayMode(string value)
        {
            if (string.Equals(value, "single", StringComparison.OrdinalIgnoreCase)) return "single";
            if (string.Equals(value, "dual", StringComparison.OrdinalIgnoreCase)) return "dual";
            return "auto";
        }

        internal static string NormalizeLanguage(string value)
        {
            if (string.Equals(value, "en-US", StringComparison.OrdinalIgnoreCase)) return "en-US";
            if (string.Equals(value, "ja-JP", StringComparison.OrdinalIgnoreCase)) return "ja-JP";
            return "zh-CN";
        }

        internal string[] GetNormalizedGameProcessNames()
        {
            var raw = (gameProcessName ?? string.Empty).Trim();
            if (raw.Length == 0) return new string[0];
            var parts = raw.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
            var list = new System.Collections.Generic.List<string>();
            foreach (var part in parts)
            {
                var name = part.Trim();
                if (name.Length == 0) continue;
                try
                {
                    name = Path.GetFileNameWithoutExtension(name);
                }
                catch
                {
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        name = name.Substring(0, name.Length - 4);
                }
                if (!string.IsNullOrWhiteSpace(name)) list.Add(name);
            }
            return list.ToArray();
        }

        internal string GetNormalizedGameProcessName()
        {
            var names = GetNormalizedGameProcessNames();
            return names.Length > 0 ? names[0] : string.Empty;
        }

        internal void Save(string path)
        {
            Normalize();
            var sb = new StringBuilder();
            sb.AppendLine("{");
            AppendStr(sb, "platformName", platformName, true);
            AppendStr(sb, "launchMode", launchMode, true);
            AppendStr(sb, "displayMode", displayMode, true);
            AppendInt(sb, "displayIndex", displayIndex, true);
            AppendStr(sb, "batPath", batPath, true);
            AppendStr(sb, "batWorkingDirectory", batWorkingDirectory, true);
            AppendStr(sb, "batOutputEncoding", batOutputEncoding, true);
            AppendStr(sb, "gameProcessName", gameProcessName, true);
            AppendStr(sb, "gameWindowTitle", gameWindowTitle, true);
            AppendBool(sb, "waitForGameProcess", waitForGameProcess, true);
            AppendBool(sb, "waitForGameWindow", waitForGameWindow, true);
            AppendInt(sb, "gameWindowFallbackSeconds", gameWindowFallbackSeconds, true);
            AppendInt(sb, "gameStartTimeoutSeconds", gameStartTimeoutSeconds, true);
            AppendInt(sb, "initialDelayMs", initialDelayMs, true);
            AppendInt(sb, "step4DelayMs", step4DelayMs, true);
            AppendInt(sb, "step21DelayMs", step21DelayMs, true);
            AppendInt(sb, "exitDelayMs", exitDelayMs, true);
            AppendBool(sb, "hideDirectWindow", hideDirectWindow, true);
            AppendBool(sb, "requireBatSuccess", requireBatSuccess, true);
            AppendBool(sb, "showUpdateProgress", showUpdateProgress, true);
            AppendBool(sb, "trackBitsProgress", trackBitsProgress, true);
            AppendStr(sb, "language", language, true);
            AppendInt(sb, "uiScalePercent", uiScalePercent, true);
            AppendInt(sb, "dualScreenUiScalePercent", dualScreenUiScalePercent, true);
            AppendDouble(sb, "singleScreenContentOffsetY", singleScreenContentOffsetY, true);
            AppendDouble(sb, "dualScreenContentOffsetY", dualScreenContentOffsetY, true);
            AppendStr(sb, "logoPath", logoPath, true);
            AppendStr(sb, "spinnerPath", spinnerPath, true);
            AppendBool(sb, "topMost", topMost, true);
            AppendBool(sb, "showCursor", showCursor, true);
            AppendBool(sb, "allowEscExit", allowEscExit, true);
            AppendBool(sb, "allowAltF4", allowAltF4, true);
            AppendBool(sb, "showHint", showHint, true);
            AppendStr(sb, "logDirectory", logDirectory, true);
            AppendStr(sb, "cabinetMode", cabinetMode, true);
            AppendBool(sb, "cabinetUseTaskScheduler", cabinetUseTaskScheduler, true);
            AppendBool(sb, "cabinetHideTaskbar", cabinetHideTaskbar, true);
            AppendBool(sb, "cabinetHideDesktopIcons", cabinetHideDesktopIcons, true);
            AppendBool(sb, "cabinetModifyShell", cabinetModifyShell, true);
            AppendBool(sb, "cabinetHideAutoLogonUI", cabinetHideAutoLogonUI, true);
            AppendBool(sb, "cabinetBrandingNeutral", cabinetBrandingNeutral, false);
            sb.AppendLine("}");

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        internal static string ResolveRelativePath(string pathValue, string baseDirectory)
        {
            if (string.IsNullOrWhiteSpace(pathValue)) return string.Empty;
            var expanded = Environment.ExpandEnvironmentVariables(pathValue.Trim());
            if (Path.IsPathRooted(expanded))
            {
                return Path.GetFullPath(expanded);
            }
            return Path.GetFullPath(Path.Combine(baseDirectory, expanded));
        }

        private static void AppendStr(StringBuilder sb, string key, string value, bool comma)
        {
            sb.Append("  \"").Append(key).Append("\": \"").Append(EscapeJson(value ?? string.Empty)).Append("\"");
            if (comma) sb.Append(",");
            sb.AppendLine();
        }

        private static void AppendInt(StringBuilder sb, string key, int value, bool comma)
        {
            sb.Append("  \"").Append(key).Append("\": ").Append(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (comma) sb.Append(",");
            sb.AppendLine();
        }

        private static void AppendDouble(StringBuilder sb, string key, double value, bool comma)
        {
            sb.Append("  \"").Append(key).Append("\": ").Append(value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            if (comma) sb.Append(",");
            sb.AppendLine();
        }

        private static void AppendBool(StringBuilder sb, string key, bool value, bool comma)
        {
            sb.Append("  \"").Append(key).Append("\": ").Append(value ? "true" : "false");
            if (comma) sb.Append(",");
            sb.AppendLine();
        }

        private static string EscapeJson(string s)
        {
            var sb = new StringBuilder(s.Length + 8);
            foreach (var c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }
    }
}
