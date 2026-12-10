using System;
using System.Text.RegularExpressions;

namespace AllsBootLauncher
{
    internal sealed class ParsedLineResult
    {
        internal bool HasDisplayUpdate;
        internal string StepText;
        internal string StatusText;
        internal string DetailText;
        internal bool IsUpdateActivity;
        internal bool IsDownloading;
        internal bool DownloadEnded;
        internal bool IsSkippingUpdate;
        internal bool IsLaunchingGame;
        internal bool IsFatalError;
        internal string FatalErrorMessage;
    }

    internal sealed class UpdateStatusParser
    {
        private static readonly Regex AnsiRegex = new Regex(@"\x1B\[[0-9;]*[A-Za-z]", RegexOptions.Compiled);
        private static readonly Regex SeparatorRegex = new Regex(@"^[-=_*~#\s]+$", RegexOptions.Compiled);
        private static readonly Regex NewPkgRegex = new Regex(@"检测到新资源包[:：]\s*([^\s(（]+)(?:\s*[（(](?:版本\s*)?([^)）]+)[)）])?", RegexOptions.Compiled);
        private static readonly Regex UpdatePkgRegex = new Regex(@"^\[任务\]\s*([^\s]+)\s*版本变化\s*([^\s，,]+)\s*->\s*([^\s，,]+)", RegexOptions.Compiled);
        private static readonly Regex PushTaskRegex = new Regex(@"^\[推送\]\s*任务\s*#?([^\s→]+)", RegexOptions.Compiled);
        private static readonly Regex DownloadedRegex = new Regex(@"已下载\s*([0-9.]+\s*[KMG]?B(?:\s*/\s*[0-9.]+\s*[KMG]?B)?(?:\s*\([^)]+\))?)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ReconnectRemainRegex = new Regex(@"剩余等待\s*(\d+)\s*秒", RegexOptions.Compiled);
        private static readonly Regex ReconnectAttemptRegex = new Regex(@"第\s*(\d+)\s*次连接失败", RegexOptions.Compiled);
        private static readonly Regex SkipPkgRegex = new Regex(@"^\[跳过\]\s*([^\s(（]+)", RegexOptions.Compiled);
        private static readonly Regex DonePkgRegex = new Regex(@"^\[完成\]\s*(.+)$", RegexOptions.Compiled);

        internal string CurrentTaskLabel { get; private set; }
        internal bool HasUpdateActivity { get; private set; }
        internal bool IsDownloading { get; private set; }

        internal void Reset()
        {
            CurrentTaskLabel = string.Empty;
            HasUpdateActivity = false;
            IsDownloading = false;
        }

        internal ParsedLineResult Parse(string rawLine, bool isStdErr)
        {
            var res = new ParsedLineResult();
            if (string.IsNullOrWhiteSpace(rawLine)) return res;

            string line = AnsiRegex.Replace(rawLine, string.Empty).Trim();
            if (line.Length == 0 || SeparatorRegex.IsMatch(line)) return res;

            // Ignore banner title line like "--- 舞萌DX 自动配信系统 v2.0.0 ---"
            if (line.StartsWith("---", StringComparison.Ordinal) && line.EndsWith("---", StringComparison.Ordinal))
            {
                return res;
            }

            // Fatal error from UPDATE.ps1: missing test.bat
            if (line.IndexOf("启动程序丢失", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                res.IsFatalError = true;
                res.FatalErrorMessage = line;
                res.StepText = "ERROR 0010";
                res.StatusText = "找不到游戏启动脚本";
                res.DetailText = line;
                res.HasDisplayUpdate = true;
                res.DownloadEnded = true;
                IsDownloading = false;
                return res;
            }

            // Launching game
            if (line.IndexOf("[启动]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("正在进入游戏", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("sinmai.exe 已启动", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                res.IsLaunchingGame = true;
                res.DownloadEnded = true;
                IsDownloading = false;
                res.StepText = "STEP 30";
                res.StatusText = "正在启动游戏程序...";
                res.HasDisplayUpdate = true;
                return res;
            }

            // Skip update / up-to-date / offline / denied / blocked
            if (line.IndexOf("资源已是最新", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("无需更新", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                res.IsSkippingUpdate = true;
                res.StepText = "STEP 21";
                res.StatusText = "资源已是最新，准备启动游戏";
                res.HasDisplayUpdate = true;
                return res;
            }

            if (line.IndexOf("跳过更新", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("直接启动游戏", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                res.IsSkippingUpdate = true;
                res.StepText = "STEP 21";
                res.StatusText = "跳过更新，准备启动游戏";
                res.HasDisplayUpdate = true;
                return res;
            }

            if (line.IndexOf("黑名单", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                res.IsSkippingUpdate = true;
                res.StepText = "STEP 4";
                res.StatusText = "机台未启用配信，准备启动游戏";
                res.HasDisplayUpdate = true;
                return res;
            }

            if (line.IndexOf("未授权", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                res.IsSkippingUpdate = true;
                res.StepText = "STEP 4";
                res.StatusText = "机台未授权，跳过更新启动游戏";
                res.HasDisplayUpdate = true;
                return res;
            }

            // Connecting / reconnecting
            if (line.StartsWith("[正在连接]", StringComparison.OrdinalIgnoreCase))
            {
                res.StepText = "STEP 4";
                res.StatusText = "正在连接配信服务器...";
                res.HasDisplayUpdate = true;
                return res;
            }

            if (line.StartsWith("[重连]", StringComparison.OrdinalIgnoreCase))
            {
                var m = ReconnectAttemptRegex.Match(line);
                res.StepText = "STEP 4";
                res.StatusText = m.Success
                    ? ("连接服务器失败，第 " + m.Groups[1].Value + " 次重试中...")
                    : "连接服务器失败，正在重试...";
                res.HasDisplayUpdate = true;
                return res;
            }

            var remainMatch = ReconnectRemainRegex.Match(line);
            if (remainMatch.Success)
            {
                res.StepText = "STEP 4";
                res.StatusText = "连接配信服务器重试中 (剩余 " + remainMatch.Groups[1].Value + " 秒)";
                res.HasDisplayUpdate = true;
                return res;
            }

            if (line.StartsWith("[连接成功]", StringComparison.OrdinalIgnoreCase))
            {
                res.StepText = "STEP 4";
                res.StatusText = "已连接服务器，正在检查更新...";
                res.HasDisplayUpdate = true;
                return res;
            }

            if (line.StartsWith("[机台]", StringComparison.OrdinalIgnoreCase))
            {
                res.StepText = "STEP 4";
                res.StatusText = "正在验证机台信息...";
                res.HasDisplayUpdate = true;
                return res;
            }

            // Delete tasks
            if (line.StartsWith("[删除]", StringComparison.OrdinalIgnoreCase))
            {
                if (line.IndexOf("没有待执行", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.IndexOf("无需删除", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return res;
                }
                HasUpdateActivity = true;
                res.IsUpdateActivity = true;
                res.StepText = "STEP 21";
                res.StatusText = Truncate(StripTag(line), 54);
                res.HasDisplayUpdate = true;
                return res;
            }

            // Skip individual up-to-date package
            if (line.StartsWith("[跳过]", StringComparison.OrdinalIgnoreCase))
            {
                if (!HasUpdateActivity)
                {
                    var m = SkipPkgRegex.Match(line);
                    res.StepText = "STEP 21";
                    res.StatusText = m.Success
                        ? ("正在核对资源: " + m.Groups[1].Value + " (已是最新)")
                        : "正在核对本地资源...";
                    res.HasDisplayUpdate = true;
                }
                return res;
            }

            // Package update task
            if (line.StartsWith("[任务]", StringComparison.OrdinalIgnoreCase))
            {
                HasUpdateActivity = true;
                res.IsUpdateActivity = true;
                res.StepText = "STEP 21";

                var mUpd = UpdatePkgRegex.Match(line);
                if (mUpd.Success)
                {
                    CurrentTaskLabel = mUpd.Groups[1].Value;
                    res.StatusText = "正在更新 " + CurrentTaskLabel + " (" + mUpd.Groups[2].Value + " -> " + mUpd.Groups[3].Value + ")";
                    res.HasDisplayUpdate = true;
                    return res;
                }

                var mNew = NewPkgRegex.Match(line);
                if (mNew.Success)
                {
                    CurrentTaskLabel = mNew.Groups[1].Value;
                    string ver = mNew.Groups[2].Success ? (" v" + mNew.Groups[2].Value.Trim()) : string.Empty;
                    res.StatusText = "发现新资源包: " + CurrentTaskLabel + ver;
                    res.HasDisplayUpdate = true;
                    return res;
                }

                res.StatusText = Truncate(StripTag(line), 54);
                res.HasDisplayUpdate = true;
                return res;
            }

            // Push task
            if (line.StartsWith("[推送]", StringComparison.OrdinalIgnoreCase))
            {
                if (line.IndexOf("没有待执行", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return res;
                }
                HasUpdateActivity = true;
                res.IsUpdateActivity = true;
                res.StepText = "STEP 21";
                var mPush = PushTaskRegex.Match(line);
                CurrentTaskLabel = mPush.Success ? ("推送#" + mPush.Groups[1].Value) : "推送文件";
                res.StatusText = Truncate(StripTag(line), 54);
                res.HasDisplayUpdate = true;
                return res;
            }

            // Download starting
            if (line.StartsWith("[进度]", StringComparison.OrdinalIgnoreCase))
            {
                HasUpdateActivity = true;
                IsDownloading = true;
                res.IsUpdateActivity = true;
                res.IsDownloading = true;
                res.StepText = "STEP 21";
                res.StatusText = string.IsNullOrWhiteSpace(CurrentTaskLabel)
                    ? Truncate(StripTag(line), 54)
                    : ("正在下载 " + CurrentTaskLabel + "...");
                res.HasDisplayUpdate = true;
                return res;
            }

            // Fallback HTTP download progress line: "已下载 12.5 MB / 50.0 MB (25%)"
            var dlMatch = DownloadedRegex.Match(line);
            if (dlMatch.Success)
            {
                HasUpdateActivity = true;
                IsDownloading = true;
                res.IsUpdateActivity = true;
                res.IsDownloading = true;
                res.StepText = "STEP 21";
                string prefix = string.IsNullOrWhiteSpace(CurrentTaskLabel) ? "正在下载" : ("正在下载 " + CurrentTaskLabel);
                res.StatusText = prefix + ": " + dlMatch.Groups[1].Value.Trim();
                res.HasDisplayUpdate = true;
                return res;
            }

            // BITS fallback hint
            if (line.IndexOf("改用直连下载", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                HasUpdateActivity = true;
                IsDownloading = true;
                res.IsUpdateActivity = true;
                res.IsDownloading = true;
                res.StepText = "STEP 21";
                res.StatusText = string.IsNullOrWhiteSpace(CurrentTaskLabel)
                    ? "正在直连下载更新..."
                    : ("正在直连下载 " + CurrentTaskLabel + "...");
                res.HasDisplayUpdate = true;
                return res;
            }

            // Download complete
            if (line.StartsWith("[成功]", StringComparison.OrdinalIgnoreCase))
            {
                IsDownloading = false;
                res.DownloadEnded = true;
                res.IsUpdateActivity = true;
                res.StepText = "STEP 21";
                res.StatusText = string.IsNullOrWhiteSpace(CurrentTaskLabel)
                    ? "下载完成，正在准备部署..."
                    : (CurrentTaskLabel + " 下载完成");
                res.HasDisplayUpdate = true;
                return res;
            }

            // Extracting / Deploying
            if (line.StartsWith("[部署]", StringComparison.OrdinalIgnoreCase))
            {
                HasUpdateActivity = true;
                IsDownloading = false;
                res.DownloadEnded = true;
                res.IsUpdateActivity = true;
                res.StepText = "STEP 21";
                string action = StripTag(line);
                res.StatusText = string.IsNullOrWhiteSpace(CurrentTaskLabel)
                    ? Truncate(action, 54)
                    : (CurrentTaskLabel + ": " + Truncate(action, 40));
                res.HasDisplayUpdate = true;
                return res;
            }

            // Package / push finished
            if (line.StartsWith("[完成]", StringComparison.OrdinalIgnoreCase))
            {
                HasUpdateActivity = true;
                IsDownloading = false;
                res.DownloadEnded = true;
                res.IsUpdateActivity = true;
                res.StepText = "STEP 21";
                var mDone = DonePkgRegex.Match(line);
                res.StatusText = mDone.Success ? Truncate(mDone.Groups[1].Value.Trim(), 54) : "更新部署完成";
                CurrentTaskLabel = string.Empty;
                res.HasDisplayUpdate = true;
                return res;
            }

            // Non-fatal warning/error during sync (UPDATE.ps1 continues to next package or game)
            if (line.StartsWith("[错误]", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("[警告]", StringComparison.OrdinalIgnoreCase))
            {
                IsDownloading = false;
                res.DownloadEnded = true;
                res.StepText = HasUpdateActivity ? "STEP 21" : "STEP 4";
                res.StatusText = Truncate(StripTag(line), 54);
                res.HasDisplayUpdate = true;
                return res;
            }

            // Skip noisy detail lines starting with ">>>" or non-critical "[提示] 执行结果上报失败"
            if (line.StartsWith(">>>", StringComparison.Ordinal) ||
                line.IndexOf("结果上报失败", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("后台配套的启动器版本", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return res;
            }

            // Generic stdout line from custom startupdate.bat / updater scripts (e.g. percentages, progress)
            if (!isStdErr)
            {
                // Ignore pure cmd prompt echoes
                if (line.Length >= 3 && char.IsLetter(line[0]) && line[1] == ':' && line[2] == '\\')
                {
                    return res;
                }
                res.StepText = HasUpdateActivity ? "STEP 21" : "STEP 4";
                res.StatusText = Truncate(StripTag(line), 54);
                res.HasDisplayUpdate = true;
            }

            return res;
        }

        private static string StripTag(string line)
        {
            if (line.StartsWith("[", StringComparison.Ordinal))
            {
                int idx = line.IndexOf(']');
                if (idx > 0 && idx < 12 && idx + 1 < line.Length)
                {
                    return line.Substring(idx + 1).Trim();
                }
            }
            return line;
        }

        private static string Truncate(string text, int maxLen)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxLen) return text;
            return text.Substring(0, maxLen - 1) + "…";
        }
    }
}
