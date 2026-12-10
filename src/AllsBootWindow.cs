using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace AllsBootLauncher
{
    internal sealed class AllsBootWindow : Window
    {
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y,
            int cx, int cy, uint uFlags);

        private enum BootPhase
        {
            PausedInMenu,
            Initial,
            RunningBat,
            WaitingForGame,
            ClosingDelay,
            Error
        }

        private sealed class BootPanelVisual
        {
            internal Grid Container;
            internal StackPanel Root;
            internal Image LogoImage;
            internal TextBlock LogoFallback;
            internal TextBlock ProductText;
            internal TextBlock StepText;
            internal Image SpinnerImage;
            internal TextBlock SpinnerFallback;
            internal TextBlock StatusText;
            internal TextBlock DetailText;
            internal TextBlock HintText;
            internal ScaleTransform Scale;
            internal TranslateTransform Offset;
        }

        private static readonly SolidColorBrush BgWhite = FreezeBrush("#FFFFFF");
        private static readonly SolidColorBrush InkBlack = FreezeBrush("#111111");
        private static readonly SolidColorBrush SubtleGray = FreezeBrush("#777777");
        private static readonly SolidColorBrush HintGray = FreezeBrush("#9AA3A8");
        private static readonly string[] FallbackSpinnerFrames = new[] { "◜", "◝", "◞", "◟" };

        private readonly string configPath;
        private readonly string baseDir;
        private readonly string modeOverride;
        private readonly bool openMenuOnStart;
        private readonly object logSync = new object();
        private readonly UpdateStatusParser parser = new UpdateStatusParser();
        private readonly BitsMonitor bitsMonitor = new BitsMonitor();

        private BootConfig config;
        private string logFile;
        private bool isDualMode;

        // UI controls
        private Grid rootGrid;
        private Grid bootHostGrid;
        private Grid singleLayer;
        private Grid dualLayer;
        private BootPanelVisual singlePanel;
        private BootPanelVisual dualPanel1P;
        private BootPanelVisual dualPanel2P;
        private Border menuOverlay;
        private Border menuCard;

        // Menu controls
        private TextBox tbPlatform;
        private ComboBox cbDisplayMode;
        private ComboBox cbLanguage;
        private TextBox tbSingleScale;
        private TextBox tbDualScale;
        private TextBox tbSingleOffsetY;
        private TextBox tbDualOffsetY;
        private TextBox tbBatPath;
        private TextBox tbGameProcess;
        private TextBox tbExitDelayMs;
        private CheckBox chkWaitGame;
        private CheckBox chkWaitWindow;
        private CheckBox chkShowProgress;
        private TextBlock tbMenuStatus;

        // Animation & timers
        private readonly List<BitmapSource> spinnerFrames = new List<BitmapSource>();
        private readonly DispatcherTimer spinnerTimer = new DispatcherTimer();
        private readonly DispatcherTimer stateTimer = new DispatcherTimer();
        private int spinnerFrameIndex;
        private bool errorAnimActive;

        // Runtime state
        private BootPhase phase = BootPhase.Initial;
        private DateTime phaseStartedAt = DateTime.UtcNow;
        private Process batProcess;
        private int batRunId;
        private bool batExitLogged;
        private int batExitCode;
        private string lastStdErrLine = string.Empty;
        private string lastStdOutLine = string.Empty;
        private string fatalErrorMessage = string.Empty;
        private HashSet<int> preExistingGamePids = new HashSet<int>();
        private DateTime? gameProcessFirstSeenAt;
        private bool bitsPollingActive;
        private DateTime lastBitsPollAt = DateTime.MinValue;
        private bool closingNormally;

        // Current displayed texts (single source of truth for 1P/2P/single)
        private string currentStepText = "STEP 1";
        private string currentStatusText = "启动中";
        private string currentDetailText = string.Empty;
        private bool currentIsError;

        internal AllsBootWindow(string configPath, string modeOverride, bool openMenuOnStart)
        {
            this.configPath = configPath;
            this.baseDir = Path.GetDirectoryName(configPath) ?? AppDomain.CurrentDomain.BaseDirectory;
            this.modeOverride = modeOverride;
            this.openMenuOnStart = openMenuOnStart;

            bool createdDefault;
            config = BootConfig.Load(configPath, out createdDefault);
            if (!string.IsNullOrWhiteSpace(modeOverride))
            {
                config.displayMode = BootConfig.NormalizeDisplayMode(modeOverride);
            }

            InitLogging();
            WriteLog("ALLSBoot.exe starting. Config=" + configPath + (createdDefault ? " (created default)" : string.Empty));
            if (!string.IsNullOrWhiteSpace(modeOverride))
            {
                WriteLog("CLI display mode override: " + config.displayMode);
            }

            Title = "ALLS HX2 Boot";
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.NoResize;
            Background = BgWhite;
            ShowInTaskbar = false;
            Focusable = true;
            Topmost = config.topMost;
            FontFamily = new FontFamily("Yu Gothic, Microsoft YaHei UI, Segoe UI");

            if (!config.showCursor)
            {
                Cursor = Cursors.None;
            }

            BuildVisualTree();
            LoadAssets();
            ResolveAndApplyDisplayMode(false);
            ApplyTextsToAllPanels();

            PreviewKeyDown += OnPreviewKeyDown;
            Closing += OnWindowClosing;
            Loaded += OnWindowLoaded;

            spinnerTimer.Interval = TimeSpan.FromMilliseconds(80);
            spinnerTimer.Tick += OnSpinnerTick;

            stateTimer.Interval = TimeSpan.FromMilliseconds(150);
            stateTimer.Tick += OnStateTick;
        }

        private void InitLogging()
        {
            try
            {
                string logDir = BootConfig.ResolveRelativePath(config.logDirectory, baseDir);
                Directory.CreateDirectory(logDir);
                logFile = Path.Combine(logDir, "boot-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
            }
            catch
            {
                logFile = Path.Combine(baseDir, "boot.log");
            }
        }

        private void WriteLog(string message, string level = "INFO")
        {
            if (string.IsNullOrEmpty(logFile)) return;
            string line = string.Format(
                CultureInfo.InvariantCulture,
                "[{0}] [{1}] {2}",
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                level,
                message);
            lock (logSync)
            {
                try
                {
                    File.AppendAllText(logFile, line + Environment.NewLine, Encoding.UTF8);
                }
                catch { }
            }
        }

        // ============================================================
        // Visual Tree Construction (ALLS-Boot-Simulator authentic look)
        // ============================================================
        private void BuildVisualTree()
        {
            rootGrid = new Grid { Background = BgWhite };
            bootHostGrid = new Grid { Background = BgWhite };

            // Single-screen layer
            singleLayer = new Grid { Background = BgWhite, ClipToBounds = true };
            singlePanel = BuildBootPanel();
            singleLayer.Children.Add(singlePanel.Container);

            // Dual-screen layer (1P Left + 2P Right)
            dualLayer = new Grid { Background = BgWhite, Visibility = Visibility.Collapsed };
            dualLayer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dualLayer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            dualPanel1P = BuildBootPanel();
            Grid.SetColumn(dualPanel1P.Container, 0);
            dualLayer.Children.Add(dualPanel1P.Container);

            dualPanel2P = BuildBootPanel();
            Grid.SetColumn(dualPanel2P.Container, 1);
            dualLayer.Children.Add(dualPanel2P.Container);

            bootHostGrid.Children.Add(singleLayer);
            bootHostGrid.Children.Add(dualLayer);
            rootGrid.Children.Add(bootHostGrid);

            menuOverlay = BuildSystemMenu();
            rootGrid.Children.Add(menuOverlay);

            Content = rootGrid;
        }

        private BootPanelVisual BuildBootPanel()
        {
            var v = new BootPanelVisual();
            v.Container = new Grid { Background = BgWhite, ClipToBounds = true };
            v.Scale = new ScaleTransform(1.0, 1.0);
            v.Offset = new TranslateTransform(0, 0);

            v.Root = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                LayoutTransform = v.Scale,
                RenderTransform = v.Offset
            };

            v.LogoImage = new Image
            {
                Width = 278,
                Height = 222,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(v.LogoImage, BitmapScalingMode.HighQuality);

            v.LogoFallback = new TextBlock
            {
                Text = "ALLS",
                FontFamily = new FontFamily("Arial"),
                FontSize = 72,
                FontWeight = FontWeights.Bold,
                Foreground = InkBlack,
                HorizontalAlignment = HorizontalAlignment.Center,
                Visibility = Visibility.Collapsed
            };

            var bootFont = new FontFamily("Yu Gothic, Microsoft YaHei UI, Segoe UI");

            v.ProductText = new TextBlock
            {
                Text = config.platformName,
                FontFamily = bootFont,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = InkBlack,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 14, 0, 2)
            };

            v.StepText = new TextBlock
            {
                Text = "STEP 1",
                FontFamily = bootFont,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = InkBlack,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            var statusRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0)
            };

            v.SpinnerImage = new Image
            {
                Width = 21,
                Height = 21,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            RenderOptions.SetBitmapScalingMode(v.SpinnerImage, BitmapScalingMode.HighQuality);

            v.SpinnerFallback = new TextBlock
            {
                Text = "◜",
                FontFamily = new FontFamily("Segoe UI Symbol"),
                FontSize = 18,
                Foreground = SubtleGray,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                Visibility = Visibility.Collapsed
            };

            // StatusText: prints live update progress directly here
            v.StatusText = new TextBlock
            {
                Text = Tr("step01"),
                FontFamily = bootFont,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = InkBlack,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 420
            };

            statusRow.Children.Add(v.SpinnerImage);
            statusRow.Children.Add(v.SpinnerFallback);
            statusRow.Children.Add(v.StatusText);

            v.DetailText = new TextBlock
            {
                Text = string.Empty,
                FontFamily = bootFont,
                FontSize = 12,
                Foreground = SubtleGray,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 440,
                Margin = new Thickness(0, 10, 0, 0),
                Visibility = Visibility.Collapsed
            };

            v.Root.Children.Add(v.LogoImage);
            v.Root.Children.Add(v.LogoFallback);
            v.Root.Children.Add(v.ProductText);
            v.Root.Children.Add(v.StepText);
            v.Root.Children.Add(statusRow);
            v.Root.Children.Add(v.DetailText);

            v.HintText = new TextBlock
            {
                Text = string.Empty,
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                FontSize = 11,
                Foreground = HintGray,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 20, 14)
            };

            v.Container.Children.Add(v.Root);
            v.Container.Children.Add(v.HintText);
            return v;
        }

        private void LoadAssets()
        {
            // Load Logo (preferred configured path -> resources\logo.png -> .\logo.png)
            string logoFile = ResolveAssetPath(config.logoPath, ".\\resources\\logo.png", ".\\logo.png");
            BitmapImage logoBmp = null;
            if (!string.IsNullOrEmpty(logoFile))
            {
                try
                {
                    logoBmp = LoadBitmap(logoFile);
                    WriteLog("Loaded logo: " + logoFile);
                }
                catch (Exception ex)
                {
                    WriteLog("Failed to load logo (" + logoFile + "): " + ex.Message, "WARN");
                }
            }
            else
            {
                WriteLog("Logo file not found; using text fallback.", "WARN");
            }

            foreach (var p in AllPanels())
            {
                if (logoBmp != null)
                {
                    p.LogoImage.Source = logoBmp;
                    p.LogoImage.Visibility = Visibility.Visible;
                    p.LogoFallback.Visibility = Visibility.Collapsed;
                }
                else
                {
                    p.LogoImage.Source = null;
                    p.LogoImage.Visibility = Visibility.Collapsed;
                    p.LogoFallback.Visibility = Visibility.Visible;
                }
            }

            // Load animated GIF spinner (logomode_load.gif)
            spinnerFrames.Clear();
            string gifFile = ResolveAssetPath(config.spinnerPath, ".\\resources\\logomode_load.gif", ".\\logomode_load.gif");
            if (!string.IsNullOrEmpty(gifFile))
            {
                try
                {
                    using (var fs = File.OpenRead(gifFile))
                    {
                        var decoder = new GifBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                        foreach (var frame in decoder.Frames)
                        {
                            frame.Freeze();
                            spinnerFrames.Add(frame);
                        }
                    }
                    WriteLog("Loaded spinner GIF (" + spinnerFrames.Count + " frames): " + gifFile);
                }
                catch (Exception ex)
                {
                    WriteLog("Failed to load spinner GIF: " + ex.Message, "WARN");
                }
            }

            bool hasGif = spinnerFrames.Count > 0;
            foreach (var p in AllPanels())
            {
                if (hasGif)
                {
                    p.SpinnerImage.Source = spinnerFrames[0];
                    p.SpinnerImage.Visibility = Visibility.Visible;
                    p.SpinnerFallback.Visibility = Visibility.Collapsed;
                }
                else
                {
                    p.SpinnerImage.Visibility = Visibility.Collapsed;
                    p.SpinnerFallback.Visibility = Visibility.Visible;
                }
            }
        }

        private string ResolveAssetPath(params string[] candidates)
        {
            foreach (var c in candidates)
            {
                if (string.IsNullOrWhiteSpace(c)) continue;
                try
                {
                    string full = BootConfig.ResolveRelativePath(c, baseDir);
                    if (File.Exists(full)) return full;
                }
                catch { }
            }
            return null;
        }

        private static BitmapImage LoadBitmap(string path)
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }

        private IEnumerable<BootPanelVisual> AllPanels()
        {
            yield return singlePanel;
            yield return dualPanel1P;
            yield return dualPanel2P;
        }

        // ============================================================
        // Display Mode Adaptation (Single / Dual / Auto)
        // ============================================================
        private bool DetermineDualMode()
        {
            if (string.Equals(config.displayMode, "dual", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(config.displayMode, "single", StringComparison.OrdinalIgnoreCase)) return false;

            // Auto detection:
            // 1) Multiple connected Windows screens -> dual
            // 2) Single combined dual-portrait screen (e.g. 2160x1920 DP splitter / Surround) -> dual
            var screens = System.Windows.Forms.Screen.AllScreens;
            if (screens.Length >= 2) return true;

            var vs = System.Windows.Forms.SystemInformation.VirtualScreen;
            if (vs.Width >= 2000 && vs.Height >= 1600 && vs.Width > vs.Height)
            {
                return true;
            }
            return false;
        }

        private void ResolveAndApplyDisplayMode(bool applyWindowBounds)
        {
            isDualMode = DetermineDualMode();
            singleLayer.Visibility = isDualMode ? Visibility.Collapsed : Visibility.Visible;
            dualLayer.Visibility = isDualMode ? Visibility.Visible : Visibility.Collapsed;

            double singleScale = config.uiScalePercent / 100.0;
            double dualScale = config.dualScreenUiScalePercent / 100.0;

            singlePanel.Scale.ScaleX = singleScale;
            singlePanel.Scale.ScaleY = singleScale;
            singlePanel.Offset.Y = config.singleScreenContentOffsetY;

            dualPanel1P.Scale.ScaleX = dualScale;
            dualPanel1P.Scale.ScaleY = dualScale;
            dualPanel1P.Offset.Y = config.dualScreenContentOffsetY;

            dualPanel2P.Scale.ScaleX = dualScale;
            dualPanel2P.Scale.ScaleY = dualScale;
            dualPanel2P.Offset.Y = config.dualScreenContentOffsetY;

            // Position F2 System Menu so in dual-screen mode it sits cleanly inside the 1P screen
            if (menuCard != null)
            {
                if (isDualMode)
                {
                    menuCard.HorizontalAlignment = HorizontalAlignment.Left;
                    menuCard.Margin = new Thickness(90, 0, 0, 0);
                }
                else
                {
                    menuCard.HorizontalAlignment = HorizontalAlignment.Center;
                    menuCard.Margin = new Thickness(0);
                }
            }

            if (applyWindowBounds)
            {
                ApplyWindowBounds();
            }
        }

        private void ApplyWindowBounds()
        {
            var screens = System.Windows.Forms.Screen.AllScreens;
            int targetLeft, targetTop, targetWidth, targetHeight;

            if (isDualMode)
            {
                var vs = System.Windows.Forms.SystemInformation.VirtualScreen;
                targetLeft = vs.Left;
                targetTop = vs.Top;
                targetWidth = Math.Max(320, vs.Width);
                targetHeight = Math.Max(240, vs.Height);
            }
            else
            {
                if (screens.Length == 0)
                {
                    targetLeft = 0;
                    targetTop = 0;
                    targetWidth = (int)SystemParameters.PrimaryScreenWidth;
                    targetHeight = (int)SystemParameters.PrimaryScreenHeight;
                }
                else
                {
                    int idx = config.displayIndex;
                    if (idx < 0 || idx >= screens.Length)
                    {
                        idx = 0;
                        for (int i = 0; i < screens.Length; i++)
                        {
                            if (screens[i].Primary) { idx = i; break; }
                        }
                        config.displayIndex = idx;
                    }
                    var b = screens[idx].Bounds;
                    targetLeft = b.Left;
                    targetTop = b.Top;
                    targetWidth = Math.Max(320, b.Width);
                    targetHeight = Math.Max(240, b.Height);
                }
            }

            WindowState = WindowState.Normal;
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                SetWindowPos(hwnd, IntPtr.Zero, targetLeft, targetTop, targetWidth, targetHeight,
                    SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }
            else
            {
                Left = targetLeft;
                Top = targetTop;
                Width = targetWidth;
                Height = targetHeight;
            }

            WriteLog(string.Format(
                CultureInfo.InvariantCulture,
                "Display applied: Mode={0} (config={1}), Screens={2}, Bounds=({3},{4},{5}x{6}), Scale={7}%, OffsetY={8}",
                isDualMode ? "DUAL" : "SINGLE",
                config.displayMode,
                screens.Length,
                targetLeft, targetTop, targetWidth, targetHeight,
                isDualMode ? config.dualScreenUiScalePercent : config.uiScalePercent,
                isDualMode ? config.dualScreenContentOffsetY : config.singleScreenContentOffsetY));
        }

        // ============================================================
        // Window Lifecycle & Timers
        // ============================================================
        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            ApplyWindowBounds();
            Activate();
            Focus();

            spinnerTimer.Start();
            stateTimer.Start();

            if (openMenuOnStart)
            {
                phase = BootPhase.PausedInMenu;
                SetDisplayState("STEP 1", Tr("menuPaused"), string.Empty, false);
                OpenSystemMenu();
            }
            else
            {
                phase = BootPhase.Initial;
                phaseStartedAt = DateTime.UtcNow;
                SetDisplayState("STEP 1", Tr("step01"), string.Empty, false);
            }
        }

        private void OnSpinnerTick(object sender, EventArgs e)
        {
            if (currentIsError) return;

            if (spinnerFrames.Count > 0)
            {
                spinnerFrameIndex = (spinnerFrameIndex + 1) % spinnerFrames.Count;
                var frame = spinnerFrames[spinnerFrameIndex];
                foreach (var p in AllPanels())
                {
                    p.SpinnerImage.Source = frame;
                }
            }
            else
            {
                spinnerFrameIndex = (spinnerFrameIndex + 1) % FallbackSpinnerFrames.Length;
                string glyph = FallbackSpinnerFrames[spinnerFrameIndex];
                foreach (var p in AllPanels())
                {
                    p.SpinnerFallback.Text = glyph;
                }
            }
        }

        private void OnStateTick(object sender, EventArgs e)
        {
            if (menuOverlay != null && menuOverlay.Visibility == Visibility.Visible)
            {
                return;
            }

            try
            {
                switch (phase)
                {
                    case BootPhase.Initial:
                        if ((DateTime.UtcNow - phaseStartedAt).TotalMilliseconds >= config.initialDelayMs)
                        {
                            StartTargetBat();
                        }
                        break;

                    case BootPhase.RunningBat:
                        TickRunningBat();
                        break;

                    case BootPhase.WaitingForGame:
                        TickWaitingForGame();
                        break;

                    case BootPhase.ClosingDelay:
                        if ((DateTime.UtcNow - phaseStartedAt).TotalMilliseconds >= config.exitDelayMs)
                        {
                            WriteLog("Closing HX2 boot screen cleanly after game ready hold.");
                            closingNormally = true;
                            Close();
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                ShowError(Tr("internalError"), ex.Message);
            }
        }

        // ============================================================
        // BAT Launching, Real-Time Progress, BITS & Process Detection
        // ============================================================
        private void StartTargetBat()
        {
            string batFile = BootConfig.ResolveRelativePath(config.batPath, baseDir);
            if (string.IsNullOrEmpty(batFile) || !File.Exists(batFile))
            {
                ShowError(Tr("batNotFound"), "找不到启动脚本：" + (batFile ?? config.batPath));
                return;
            }

            string workDir = string.IsNullOrWhiteSpace(config.batWorkingDirectory)
                ? (Path.GetDirectoryName(batFile) ?? baseDir)
                : BootConfig.ResolveRelativePath(config.batWorkingDirectory, baseDir);

            if (!Directory.Exists(workDir))
            {
                workDir = Path.GetDirectoryName(batFile) ?? baseDir;
            }

            // Snapshot any pre-existing game PIDs before launching BAT
            preExistingGamePids = GetRunningGamePids();
            gameProcessFirstSeenAt = null;
            parser.Reset();
            bitsMonitor.Reset();
            batExitLogged = false;
            batExitCode = 0;
            lastStdErrLine = string.Empty;
            lastStdOutLine = string.Empty;
            fatalErrorMessage = string.Empty;

            int runId = Interlocked.Increment(ref batRunId);
            string comSpec = Environment.GetEnvironmentVariable("ComSpec");
            if (string.IsNullOrWhiteSpace(comSpec)) comSpec = "cmd.exe";
            string cmdArgs = "/d /s /c call \"" + batFile + "\"";

            WriteLog("Launching BAT: " + batFile);
            WriteLog("Working directory: " + workDir);
            WriteLog("Game process target: " + config.gameProcessName + " (waitForGameProcess=" + config.waitForGameProcess + ", waitForGameWindow=" + config.waitForGameWindow + ")");

            var psi = new ProcessStartInfo
            {
                FileName = comSpec,
                Arguments = cmdArgs,
                WorkingDirectory = workDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true
            };

            var proc = new Process { StartInfo = psi };
            if (!proc.Start())
            {
                ShowError(Tr("launchFailed"), "无法创建 BAT 进程：" + batFile);
                return;
            }

            // Close stdin immediately so commands like "Pause" inside a failing script never hang forever
            try { proc.StandardInput.Close(); } catch { }

            batProcess = proc;
            phase = BootPhase.RunningBat;
            phaseStartedAt = DateTime.UtcNow;

            SetDisplayState("STEP 4", Tr("checkingUpdate"), string.Empty, false);
            WriteLog("BAT started. PID=" + proc.Id);

            // Start async stream readers (supports both GBK/CP936 and UTF-8 automatically, plus \r progress updates!)
            StartStreamReaderThread(proc.StandardOutput.BaseStream, false, runId);
            StartStreamReaderThread(proc.StandardError.BaseStream, true, runId);
        }

        private void StartStreamReaderThread(Stream stream, bool isStdErr, int runId)
        {
            var thread = new Thread(delegate ()
            {
                try
                {
                    ReadLinesSmart(stream, isStdErr, runId);
                }
                catch { }
            });
            thread.IsBackground = true;
            thread.Name = isStdErr ? "BatStdErrReader" : "BatStdOutReader";
            thread.Start();
        }

        private void ReadLinesSmart(Stream stream, bool isStdErr, int runId)
        {
            int oemCp = CultureInfo.CurrentCulture.TextInfo.OEMCodePage;
            Encoding fallbackEncoding;
            try { fallbackEncoding = Encoding.GetEncoding(oemCp); }
            catch { fallbackEncoding = Encoding.Default; }

            Encoding explicitEncoding = ResolveExplicitEncoding(config.batOutputEncoding);
            Encoding strictUtf8 = new UTF8Encoding(false, true);

            var buffer = new byte[4096];
            var lineBytes = new MemoryStream(256);
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                for (int i = 0; i < read; i++)
                {
                    byte b = buffer[i];
                    if (b == (byte)'\n' || b == (byte)'\r')
                    {
                        if (lineBytes.Length > 0)
                        {
                            string decoded = DecodeLine(lineBytes.ToArray(), explicitEncoding, strictUtf8, fallbackEncoding);
                            lineBytes.SetLength(0);
                            HandleBatOutputLine(decoded, isStdErr, runId);
                        }
                    }
                    else
                    {
                        if (lineBytes.Length < 4096)
                        {
                            lineBytes.WriteByte(b);
                        }
                    }
                }
            }

            if (lineBytes.Length > 0)
            {
                string decoded = DecodeLine(lineBytes.ToArray(), explicitEncoding, strictUtf8, fallbackEncoding);
                HandleBatOutputLine(decoded, isStdErr, runId);
            }
        }

        private static Encoding ResolveExplicitEncoding(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || string.Equals(name, "auto", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            if (string.Equals(name, "utf8", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "utf-8", StringComparison.OrdinalIgnoreCase))
            {
                return Encoding.UTF8;
            }
            if (string.Equals(name, "gbk", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "gb2312", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "936", StringComparison.OrdinalIgnoreCase))
            {
                try { return Encoding.GetEncoding(936); } catch { return Encoding.Default; }
            }
            try { return Encoding.GetEncoding(name); } catch { return null; }
        }

        private static string DecodeLine(byte[] bytes, Encoding explicitEncoding, Encoding strictUtf8, Encoding fallbackEncoding)
        {
            if (bytes == null || bytes.Length == 0) return string.Empty;
            if (explicitEncoding != null)
            {
                return explicitEncoding.GetString(bytes);
            }
            try
            {
                return strictUtf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return fallbackEncoding.GetString(bytes);
            }
        }

        private void HandleBatOutputLine(string line, bool isStdErr, int runId)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            string trimmed = line.Trim();
            if (trimmed.Length == 0) return;

            WriteLog((isStdErr ? "[BAT:ERR] " : "[BAT:OUT] ") + trimmed);

            Dispatcher.BeginInvoke(new Action(delegate ()
            {
                if (runId != batRunId) return;
                if (phase != BootPhase.RunningBat && phase != BootPhase.WaitingForGame) return;

                if (isStdErr) lastStdErrLine = trimmed;
                else lastStdOutLine = trimmed;

                var parsed = parser.Parse(trimmed, isStdErr);

                if (parsed.IsFatalError)
                {
                    fatalErrorMessage = parsed.FatalErrorMessage;
                    ShowError(parsed.StatusText, parsed.DetailText);
                    return;
                }

                if (parsed.IsLaunchingGame)
                {
                    TransitionToWaitingForGame();
                    return;
                }

                if (parsed.HasDisplayUpdate && config.showUpdateProgress && phase == BootPhase.RunningBat)
                {
                    string step = string.IsNullOrWhiteSpace(parsed.StepText) ? currentStepText : parsed.StepText;
                    SetDisplayState(step, parsed.StatusText, string.Empty, false);
                }
            }));
        }

        private void TickRunningBat()
        {
            // 1) Even while BAT is still running (e.g. test.bat daemon loop), check if a NEW game process started!
            if (config.waitForGameProcess && HasNewGameProcessStarted())
            {
                WriteLog("Detected new game process while BAT is still running -> switching to WaitingForGame.");
                TransitionToWaitingForGame();
                return;
            }

            // 2) Poll live BITS download progress in background if enabled (captures Start-BitsTransfer progress!)
            if (config.showUpdateProgress && config.trackBitsProgress &&
                !bitsPollingActive && (DateTime.UtcNow - lastBitsPollAt).TotalMilliseconds >= 500)
            {
                lastBitsPollAt = DateTime.UtcNow;
                if (parser.IsDownloading)
                {
                    TriggerBitsPollAsync(batRunId);
                }
            }

            // 3) Check if BAT has exited
            if (batProcess != null && batProcess.HasExited)
            {
                if (!batExitLogged)
                {
                    batExitLogged = true;
                    try { batExitCode = batProcess.ExitCode; } catch { batExitCode = 0; }
                    WriteLog("BAT process exited. ExitCode=" + batExitCode);
                }

                if (!string.IsNullOrEmpty(fatalErrorMessage) && !IsTargetGameRunning(false))
                {
                    ShowError(Tr("launchFailed"), fatalErrorMessage);
                    return;
                }

                if (config.requireBatSuccess && batExitCode != 0 && !IsTargetGameRunning(false))
                {
                    string reason = !string.IsNullOrWhiteSpace(lastStdErrLine)
                        ? lastStdErrLine
                        : (!string.IsNullOrWhiteSpace(lastStdOutLine) ? lastStdOutLine : ("startupdate.bat 异常退出，退出码：" + batExitCode));
                    ShowError(Tr("launchFailed"), reason + " (ExitCode=" + batExitCode + ")");
                    return;
                }

                // BAT finished normally (e.g. skipped update or finished update and launched test.bat)
                if (config.waitForGameProcess && !string.IsNullOrWhiteSpace(config.GetNormalizedGameProcessName()))
                {
                    TransitionToWaitingForGame();
                }
                else
                {
                    TransitionToClosingDelay();
                }
            }
        }

        private void TriggerBitsPollAsync(int runId)
        {
            bitsPollingActive = true;
            string currentLabel = parser.CurrentTaskLabel;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var info = bitsMonitor.QueryActiveTransfer("MaimaiUpdate-");
                    if (info != null)
                    {
                        string text = info.FormatProgress(currentLabel);
                        Dispatcher.BeginInvoke(new Action(delegate ()
                        {
                            if (runId == batRunId && phase == BootPhase.RunningBat && config.showUpdateProgress && parser.IsDownloading)
                            {
                                SetDisplayState("STEP 21", text, string.Empty, false);
                            }
                        }));
                    }
                }
                catch { }
                finally
                {
                    bitsPollingActive = false;
                }
            });
        }

        private void TransitionToWaitingForGame()
        {
            if (phase == BootPhase.WaitingForGame || phase == BootPhase.ClosingDelay) return;
            phase = BootPhase.WaitingForGame;
            phaseStartedAt = DateTime.UtcNow;
            string procDisplay = string.IsNullOrWhiteSpace(config.gameProcessName) ? "sinmai.exe" : config.gameProcessName;
            WriteLog("Transitioned to WaitingForGame (target=" + procDisplay + ").");
            SetDisplayState("STEP 30", Tr("step30"), string.Empty, false);
        }

        private void TickWaitingForGame()
        {
            string targetName = config.GetNormalizedGameProcessName();
            if (string.IsNullOrWhiteSpace(targetName))
            {
                TransitionToClosingDelay();
                return;
            }

            Process matchedProc = FindGameProcess(targetName);
            if (matchedProc != null)
            {
                try
                {
                    if (!gameProcessFirstSeenAt.HasValue)
                    {
                        gameProcessFirstSeenAt = DateTime.UtcNow;
                        WriteLog("Detected game process running: " + matchedProc.ProcessName + ".exe (PID=" + matchedProc.Id + ")");
                    }

                    bool ready = !config.waitForGameWindow;
                    string windowTitle = string.Empty;

                    if (!ready)
                    {
                        try
                        {
                            matchedProc.Refresh();
                            if (matchedProc.MainWindowHandle != IntPtr.Zero)
                            {
                                windowTitle = matchedProc.MainWindowTitle ?? string.Empty;
                                if (string.IsNullOrWhiteSpace(config.gameWindowTitle) ||
                                    windowTitle.IndexOf(config.gameWindowTitle, StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    ready = true;
                                }
                            }
                        }
                        catch { }

                        // Safety fallback: if sinmai.exe is running for N seconds without exposing MainWindowHandle, still proceed
                        if (!ready && config.gameWindowFallbackSeconds > 0 &&
                            (DateTime.UtcNow - gameProcessFirstSeenAt.Value).TotalSeconds >= config.gameWindowFallbackSeconds)
                        {
                            WriteLog("Game process running for " + config.gameWindowFallbackSeconds + "s (fallback window wait satisfied).");
                            ready = true;
                        }
                    }

                    if (ready)
                    {
                        WriteLog("Game confirmed ready: " + matchedProc.ProcessName + ".exe (PID=" + matchedProc.Id +
                            (string.IsNullOrEmpty(windowTitle) ? ")" : ", Title=\"" + windowTitle + "\")"));
                        TransitionToClosingDelay();
                        return;
                    }
                }
                finally
                {
                    matchedProc.Dispose();
                }
            }
            else
            {
                // Update status hint if waiting more than 4 seconds for sinmai.exe
                double waitSec = (DateTime.UtcNow - phaseStartedAt).TotalSeconds;
                if (waitSec >= 4.0 && config.showUpdateProgress)
                {
                    string procDisplay = string.IsNullOrWhiteSpace(config.gameProcessName) ? "sinmai.exe" : config.gameProcessName;
                    string waitingText = Tr("waitingGamePrefix") + " (" + procDisplay + ")";
                    if (!string.Equals(currentStatusText, waitingText, StringComparison.Ordinal))
                    {
                        SetDisplayState("STEP 30", waitingText, string.Empty, false);
                    }
                }

                if (config.gameStartTimeoutSeconds > 0 && waitSec >= config.gameStartTimeoutSeconds)
                {
                    string procDisplay = string.IsNullOrWhiteSpace(config.gameProcessName) ? "sinmai.exe" : config.gameProcessName;
                    ShowError(Tr("gameTimeout"),
                        "等待 " + config.gameStartTimeoutSeconds + " 秒后仍未检测到 " + procDisplay + " 运行，请检查启动脚本与游戏目录。");
                }
            }
        }

        private void TransitionToClosingDelay()
        {
            if (phase == BootPhase.ClosingDelay) return;
            phase = BootPhase.ClosingDelay;
            phaseStartedAt = DateTime.UtcNow;
            SetDisplayState("STEP 30", Tr("step30"), string.Empty, false);
            WriteLog("Entering ClosingDelay (" + config.exitDelayMs + "ms).");
        }

        private HashSet<int> GetRunningGamePids()
        {
            var set = new HashSet<int>();
            string targetName = config.GetNormalizedGameProcessName();
            if (string.IsNullOrWhiteSpace(targetName)) return set;
            try
            {
                foreach (var p in Process.GetProcessesByName(targetName))
                {
                    try { set.Add(p.Id); }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            return set;
        }

        private bool HasNewGameProcessStarted()
        {
            string targetName = config.GetNormalizedGameProcessName();
            if (string.IsNullOrWhiteSpace(targetName)) return false;
            try
            {
                foreach (var p in Process.GetProcessesByName(targetName))
                {
                    try
                    {
                        if (!preExistingGamePids.Contains(p.Id))
                        {
                            return true;
                        }
                    }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            return false;
        }

        private bool IsTargetGameRunning(bool onlyNew)
        {
            string targetName = config.GetNormalizedGameProcessName();
            if (string.IsNullOrWhiteSpace(targetName)) return false;
            try
            {
                foreach (var p in Process.GetProcessesByName(targetName))
                {
                    try
                    {
                        if (!onlyNew || !preExistingGamePids.Contains(p.Id)) return true;
                    }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            return false;
        }

        private Process FindGameProcess(string targetName)
        {
            Process fallback = null;
            try
            {
                var procs = Process.GetProcessesByName(targetName);
                foreach (var p in procs)
                {
                    try
                    {
                        if (!preExistingGamePids.Contains(p.Id))
                        {
                            // Prefer newly spawned game process
                            if (fallback != null) { fallback.Dispose(); fallback = null; }
                            return p;
                        }
                        if (fallback == null)
                        {
                            fallback = p;
                        }
                        else
                        {
                            p.Dispose();
                        }
                    }
                    catch
                    {
                        p.Dispose();
                    }
                }
            }
            catch { }
            return fallback;
        }

        // ============================================================
        // Display State & Authentic Error Pulse Animation
        // ============================================================
        private void ShowError(string statusTitle, string detail)
        {
            phase = BootPhase.Error;
            WriteLog(statusTitle + " - " + detail, "ERROR");
            SetDisplayState("ERROR 0010", statusTitle, detail, true);
        }

        private void SetDisplayState(string stepText, string statusText, string detailText, bool isError)
        {
            currentStepText = stepText ?? string.Empty;
            currentStatusText = statusText ?? string.Empty;
            currentDetailText = detailText ?? string.Empty;
            currentIsError = isError;
            ApplyTextsToAllPanels();
        }

        private void ApplyTextsToAllPanels()
        {
            bool hasGif = spinnerFrames.Count > 0;
            string hint = currentIsError
                ? Tr("errorHint")
                : (config.showHint ? Tr("normalHint") : string.Empty);

            foreach (var p in AllPanels())
            {
                p.ProductText.Text = config.platformName;
                p.StepText.Text = currentStepText;
                p.StatusText.Text = currentStatusText;
                p.DetailText.Text = currentDetailText;
                p.DetailText.Visibility = string.IsNullOrWhiteSpace(currentDetailText) ? Visibility.Collapsed : Visibility.Visible;
                p.HintText.Text = hint;

                if (currentIsError)
                {
                    p.SpinnerImage.Visibility = Visibility.Collapsed;
                    p.SpinnerFallback.Visibility = Visibility.Collapsed;
                }
                else
                {
                    p.SpinnerImage.Visibility = hasGif ? Visibility.Visible : Visibility.Collapsed;
                    p.SpinnerFallback.Visibility = hasGif ? Visibility.Collapsed : Visibility.Visible;
                }
            }

            if (currentIsError && !errorAnimActive)
            {
                StartErrorAnimation();
            }
            else if (!currentIsError && errorAnimActive)
            {
                StopErrorAnimation();
            }
        }

        private void StartErrorAnimation()
        {
            errorAnimActive = true;
            foreach (var p in AllPanels())
            {
                var anim = new ColorAnimation
                {
                    From = Colors.Red,
                    To = Colors.Orange,
                    Duration = TimeSpan.FromSeconds(1.0),
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                };
                var stepBrush = new SolidColorBrush(Colors.Red);
                var statusBrush = new SolidColorBrush(Colors.Red);
                p.StepText.Foreground = stepBrush;
                p.StatusText.Foreground = statusBrush;
                stepBrush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
                statusBrush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
            }
        }

        private void StopErrorAnimation()
        {
            errorAnimActive = false;
            foreach (var p in AllPanels())
            {
                var sb1 = p.StepText.Foreground as SolidColorBrush;
                var sb2 = p.StatusText.Foreground as SolidColorBrush;
                if (sb1 != null && !sb1.IsFrozen) sb1.BeginAnimation(SolidColorBrush.ColorProperty, null);
                if (sb2 != null && !sb2.IsFrozen) sb2.BeginAnimation(SolidColorBrush.ColorProperty, null);
                p.StepText.Foreground = InkBlack;
                p.StatusText.Foreground = InkBlack;
            }
        }

        private void RetryBoot()
        {
            WriteLog("Retrying boot sequence...");
            StopCurrentBatProcess();
            phase = BootPhase.Initial;
            phaseStartedAt = DateTime.UtcNow;
            SetDisplayState("STEP 1", Tr("step01"), string.Empty, false);
        }

        private void StopCurrentBatProcess()
        {
            Interlocked.Increment(ref batRunId);
            if (batProcess != null)
            {
                try
                {
                    if (!batProcess.HasExited) batProcess.Kill();
                }
                catch { }
                try { batProcess.Dispose(); } catch { }
                batProcess = null;
            }
        }

        // ============================================================
        // Keyboard & Closing
        // ============================================================
        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F2)
            {
                if (menuOverlay.Visibility == Visibility.Visible)
                {
                    CloseSystemMenu();
                }
                else
                {
                    OpenSystemMenu();
                }
                e.Handled = true;
                return;
            }

            if (e.Key == Key.F12)
            {
                OpenLogFile();
                e.Handled = true;
                return;
            }

            if (menuOverlay.Visibility == Visibility.Visible)
            {
                if (e.Key == Key.Escape)
                {
                    CloseSystemMenu();
                    e.Handled = true;
                }
                return;
            }

            if (e.Key == Key.R && phase == BootPhase.Error)
            {
                RetryBoot();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape && config.allowEscExit)
            {
                WriteLog("User pressed Esc to exit.");
                closingNormally = true;
                Close();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.F4 &&
                (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt &&
                !config.allowAltF4)
            {
                e.Handled = true;
            }
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!closingNormally && !config.allowAltF4 && !config.allowEscExit)
            {
                e.Cancel = true;
                return;
            }

            spinnerTimer.Stop();
            stateTimer.Stop();
            WriteLog("Launcher closing.");
        }

        private void OpenLogFile()
        {
            try
            {
                if (!string.IsNullOrEmpty(logFile) && File.Exists(logFile))
                {
                    Process.Start("notepad.exe", "\"" + logFile + "\"");
                }
            }
            catch { }
        }

        // ============================================================
        // Built-in F2 ALLS System Menu (inspired by ALLS-Boot-Simulator)
        // ============================================================
        private Border BuildSystemMenu()
        {
            var shade = new Border
            {
                Background = FreezeBrush("#CC000000"),
                Visibility = Visibility.Collapsed
            };

            menuCard = new Border
            {
                Width = 700,
                MaxHeight = 820,
                Padding = new Thickness(28),
                BorderThickness = new Thickness(1),
                BorderBrush = FreezeBrush("#60717D"),
                Background = FreezeBrush("#F21E252A"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var cardGrid = new Grid();
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            header.Children.Add(new TextBlock
            {
                Text = "ALLS 系统菜单 (F2)",
                FontSize = 22,
                FontWeight = FontWeights.SemiBold,
                Foreground = FreezeBrush("#EAF2F7")
            });
            header.Children.Add(new TextBlock
            {
                Text = "单屏/双屏模式、更新脚本与游戏进程检测设置 — 保存至 config.json",
                FontSize = 12,
                Foreground = FreezeBrush("#8EA4B4"),
                Margin = new Thickness(0, 3, 0, 0)
            });
            Grid.SetRow(header, 0);
            cardGrid.Children.Add(header);

            var formStack = new StackPanel();
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = formStack
            };
            Grid.SetRow(scroll, 1);
            cardGrid.Children.Add(scroll);

            tbPlatform = MakeField();
            cbDisplayMode = MakeCombo();
            cbDisplayMode.Items.Add(new ComboBoxItem { Tag = "auto", Content = "自动识别 (Auto)" });
            cbDisplayMode.Items.Add(new ComboBoxItem { Tag = "single", Content = "单屏模式 (Single)" });
            cbDisplayMode.Items.Add(new ComboBoxItem { Tag = "dual", Content = "双屏模式 1P+2P (Dual)" });

            cbLanguage = MakeCombo();
            cbLanguage.Items.Add(new ComboBoxItem { Tag = "zh-CN", Content = "中文 (zh-CN)" });
            cbLanguage.Items.Add(new ComboBoxItem { Tag = "en-US", Content = "English (en-US)" });
            cbLanguage.Items.Add(new ComboBoxItem { Tag = "ja-JP", Content = "日本語 (ja-JP)" });

            tbSingleScale = MakeField();
            tbDualScale = MakeField();
            tbSingleOffsetY = MakeField();
            tbDualOffsetY = MakeField();
            tbBatPath = MakeField();
            tbGameProcess = MakeField();
            tbExitDelayMs = MakeField();

            chkWaitGame = MakeCheck("启动后检测游戏进程运行才关闭 ALLS 画面 (sinmai.exe)");
            chkWaitWindow = MakeCheck("等待游戏主窗口就绪后再关闭 (避免闪现桌面)");
            chkShowProgress = MakeCheck("在 StatusText 实时显示 startupdate.bat 更新与下载进度");

            AddMenuRow(formStack, "基板型号 (platformName)", tbPlatform);
            AddMenuRow(formStack, "运行显示模式 (displayMode)", cbDisplayMode);

            var switchDisplayBtn = MakeMenuButton("切换单屏显示器 (Switch Display)", "#30383E");
            switchDisplayBtn.Margin = new Thickness(0, 6, 0, 2);
            switchDisplayBtn.Click += delegate { SwitchSingleDisplay(); };
            formStack.Children.Add(switchDisplayBtn);

            AddMenuRow(formStack, "界面语言 (language)", cbLanguage);

            var scaleGrid = new UniformGrid { Columns = 2 };
            scaleGrid.Children.Add(MakeLabeledBox("单屏缩放 % (75-250)", tbSingleScale, new Thickness(0, 0, 6, 0)));
            scaleGrid.Children.Add(MakeLabeledBox("双屏缩放 % (75-250)", tbDualScale, new Thickness(6, 0, 0, 0)));
            formStack.Children.Add(scaleGrid);

            var offsetGrid = new UniformGrid { Columns = 2 };
            offsetGrid.Children.Add(MakeLabeledBox("单屏垂直偏移 Y (px)", tbSingleOffsetY, new Thickness(0, 0, 6, 0)));
            offsetGrid.Children.Add(MakeLabeledBox("双屏垂直偏移 Y (px, 机台默认420)", tbDualOffsetY, new Thickness(6, 0, 0, 0)));
            formStack.Children.Add(offsetGrid);

            AddMenuBrowseRow(formStack, "启动 / 更新脚本路径 (batPath)", tbBatPath);

            var gameGrid = new UniformGrid { Columns = 2 };
            gameGrid.Children.Add(MakeLabeledBox("检测的游戏进程名 (gameProcessName)", tbGameProcess, new Thickness(0, 0, 6, 0)));
            gameGrid.Children.Add(MakeLabeledBox("就绪后关闭延迟 (ms)", tbExitDelayMs, new Thickness(6, 0, 0, 0)));
            formStack.Children.Add(gameGrid);

            formStack.Children.Add(chkWaitGame);
            formStack.Children.Add(chkWaitWindow);
            formStack.Children.Add(chkShowProgress);

            var footer = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            tbMenuStatus = new TextBlock
            {
                Text = "配置文件：" + configPath,
                FontSize = 11,
                Foreground = FreezeBrush("#B7C5CE"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            footer.Children.Add(tbMenuStatus);

            var btnBar = new UniformGrid { Columns = 5 };
            var btnSaveLaunch = MakeMenuButton("保存并启动", "#006CB7");
            var btnSave = MakeMenuButton("仅保存", "#30383E");
            var btnLog = MakeMenuButton("查看日志", "#30383E");
            var btnClose = MakeMenuButton("返回画面", "#46515A");
            var btnExit = MakeMenuButton("退出程序", "#8C2D2D");

            btnSaveLaunch.Click += delegate
            {
                if (SaveMenuToConfig())
                {
                    CloseSystemMenu();
                    RetryBoot();
                }
            };
            btnSave.Click += delegate
            {
                if (SaveMenuToConfig())
                {
                    tbMenuStatus.Text = "已保存到 " + configPath;
                }
            };
            btnLog.Click += delegate { OpenLogFile(); };
            btnClose.Click += delegate { CloseSystemMenu(); };
            btnExit.Click += delegate
            {
                closingNormally = true;
                Close();
            };

            btnBar.Children.Add(btnSaveLaunch);
            btnBar.Children.Add(btnSave);
            btnBar.Children.Add(btnLog);
            btnBar.Children.Add(btnClose);
            btnBar.Children.Add(btnExit);
            footer.Children.Add(btnBar);

            Grid.SetRow(footer, 2);
            cardGrid.Children.Add(footer);

            menuCard.Child = cardGrid;
            shade.Child = menuCard;
            return shade;
        }

        private void OpenSystemMenu()
        {
            tbPlatform.Text = config.platformName;
            SelectComboTag(cbDisplayMode, config.displayMode);
            SelectComboTag(cbLanguage, config.language);
            tbSingleScale.Text = config.uiScalePercent.ToString(CultureInfo.InvariantCulture);
            tbDualScale.Text = config.dualScreenUiScalePercent.ToString(CultureInfo.InvariantCulture);
            tbSingleOffsetY.Text = config.singleScreenContentOffsetY.ToString("0.##", CultureInfo.InvariantCulture);
            tbDualOffsetY.Text = config.dualScreenContentOffsetY.ToString("0.##", CultureInfo.InvariantCulture);
            tbBatPath.Text = config.batPath;
            tbGameProcess.Text = config.gameProcessName;
            tbExitDelayMs.Text = config.exitDelayMs.ToString(CultureInfo.InvariantCulture);
            chkWaitGame.IsChecked = config.waitForGameProcess;
            chkWaitWindow.IsChecked = config.waitForGameWindow;
            chkShowProgress.IsChecked = config.showUpdateProgress;

            Cursor = Cursors.Arrow;
            menuOverlay.Visibility = Visibility.Visible;
            tbPlatform.Focus();
        }

        private void CloseSystemMenu()
        {
            menuOverlay.Visibility = Visibility.Collapsed;
            if (!config.showCursor) Cursor = Cursors.None;
            if (phase == BootPhase.PausedInMenu)
            {
                RetryBoot();
            }
        }

        private bool SaveMenuToConfig()
        {
            try
            {
                config.platformName = string.IsNullOrWhiteSpace(tbPlatform.Text) ? "ALLS HX2" : tbPlatform.Text.Trim();
                config.displayMode = GetComboTag(cbDisplayMode, "auto");
                config.language = GetComboTag(cbLanguage, "zh-CN");

                int vInt;
                double vDbl;
                if (int.TryParse(tbSingleScale.Text.Trim(), out vInt)) config.uiScalePercent = vInt;
                if (int.TryParse(tbDualScale.Text.Trim(), out vInt)) config.dualScreenUiScalePercent = vInt;
                if (double.TryParse(tbSingleOffsetY.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out vDbl))
                    config.singleScreenContentOffsetY = vDbl;
                if (double.TryParse(tbDualOffsetY.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out vDbl))
                    config.dualScreenContentOffsetY = vDbl;
                if (int.TryParse(tbExitDelayMs.Text.Trim(), out vInt)) config.exitDelayMs = vInt;

                config.batPath = string.IsNullOrWhiteSpace(tbBatPath.Text) ? ".\\startupdate.bat" : tbBatPath.Text.Trim();
                config.gameProcessName = (tbGameProcess.Text ?? string.Empty).Trim();
                config.waitForGameProcess = chkWaitGame.IsChecked == true;
                config.waitForGameWindow = chkWaitWindow.IsChecked == true;
                config.showUpdateProgress = chkShowProgress.IsChecked == true;

                config.Save(configPath);
                ResolveAndApplyDisplayMode(true);
                ApplyTextsToAllPanels();
                WriteLog("Settings saved from F2 menu.");
                return true;
            }
            catch (Exception ex)
            {
                tbMenuStatus.Text = "保存失败：" + ex.Message;
                return false;
            }
        }

        private void SwitchSingleDisplay()
        {
            var screens = System.Windows.Forms.Screen.AllScreens;
            if (screens.Length < 2)
            {
                tbMenuStatus.Text = "当前只检测到 1 台显示器。";
                return;
            }
            config.displayMode = "single";
            SelectComboTag(cbDisplayMode, "single");
            config.displayIndex = (config.displayIndex + 1) % screens.Length;
            config.Save(configPath);
            ResolveAndApplyDisplayMode(true);
            tbMenuStatus.Text = "已切换单屏模式到显示器 #" + (config.displayIndex + 1);
            Activate();
        }

        // ============================================================
        // Localization & UI Helpers
        // ============================================================
        private string Tr(string key)
        {
            switch (key)
            {
                case "step01": return L("启动中", "Boot", "起動しています");
                case "checkingUpdate": return L("正在检查更新...", "Checking for Updates...", "アップデートを確認しています...");
                case "step30": return L("稍后启动游戏程序", "Game Program Ready", "まもなくゲームプログラムが起動します");
                case "waitingGamePrefix": return L("正在等待游戏启动", "Waiting for Game", "ゲーム起動を待機しています");
                case "batNotFound": return L("找不到启动脚本", "Startup Script Not Found", "起動スクリプトが見つかりません");
                case "launchFailed": return L("启动脚本执行失败", "Startup Script Failed", "起動スクリプトの実行に失敗しました");
                case "gameTimeout": return L("等待游戏启动超时", "Game Startup Timed Out", "ゲームの起動がタイムアウトしました");
                case "internalError": return L("内部错误", "Internal Error", "内部エラー");
                case "menuPaused": return L("系统菜单已打开", "System Menu Open", "システムメニューを開いています");
                case "errorHint": return L("F2：系统菜单   F12：查看日志   R：重试   Esc：退出", "F2: Menu   F12: Log   R: Retry   Esc: Exit", "F2: メニュー   F12: ログ   R: 再試行   Esc: 終了");
                case "normalHint": return L("F2：系统菜单", "F2: SYSTEM MENU", "F2: システムメニュー");
                default: return key;
            }
        }

        private string L(string zh, string en, string ja)
        {
            if (string.Equals(config.language, "en-US", StringComparison.OrdinalIgnoreCase)) return en;
            if (string.Equals(config.language, "ja-JP", StringComparison.OrdinalIgnoreCase)) return ja;
            return zh;
        }

        private static void AddMenuRow(StackPanel parent, string label, UIElement control)
        {
            parent.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12,
                Foreground = FreezeBrush("#8EA4B4"),
                Margin = new Thickness(0, 8, 0, 3)
            });
            parent.Children.Add(control);
        }

        private void AddMenuBrowseRow(StackPanel parent, string label, TextBox field)
        {
            parent.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12,
                Foreground = FreezeBrush("#8EA4B4"),
                Margin = new Thickness(0, 8, 0, 3)
            });
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
            row.Children.Add(field);

            var browse = MakeMenuButton("浏览...", "#30383E");
            browse.Margin = new Thickness(0);
            browse.Height = 36;
            browse.Click += delegate
            {
                var dlg = new OpenFileDialog
                {
                    Filter = "脚本与程序 (*.bat;*.cmd;*.exe)|*.bat;*.cmd;*.exe|所有文件 (*.*)|*.*",
                    InitialDirectory = Directory.Exists(baseDir) ? baseDir : Environment.CurrentDirectory
                };
                if (dlg.ShowDialog() == true)
                {
                    field.Text = dlg.FileName;
                }
            };
            Grid.SetColumn(browse, 2);
            row.Children.Add(browse);
            parent.Children.Add(row);
        }

        private static StackPanel MakeLabeledBox(string label, TextBox field, Thickness margin)
        {
            var box = new StackPanel { Margin = margin };
            box.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12,
                Foreground = FreezeBrush("#8EA4B4"),
                Margin = new Thickness(0, 8, 0, 3)
            });
            box.Children.Add(field);
            return box;
        }

        private static TextBox MakeField()
        {
            return new TextBox
            {
                Height = 36,
                Padding = new Thickness(8, 6, 8, 6),
                Background = FreezeBrush("#11171B"),
                Foreground = FreezeBrush("#F1F5F7"),
                BorderBrush = FreezeBrush("#53636E"),
                BorderThickness = new Thickness(1),
                CaretBrush = FreezeBrush("#78C4F5"),
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                FontSize = 13
            };
        }

        private static ComboBox MakeCombo()
        {
            return new ComboBox
            {
                Height = 36,
                Padding = new Thickness(8, 4, 8, 4),
                Background = FreezeBrush("#F1F5F7"),
                Foreground = FreezeBrush("#11171B"),
                BorderBrush = FreezeBrush("#53636E"),
                BorderThickness = new Thickness(1),
                FontSize = 13
            };
        }

        private static CheckBox MakeCheck(string text)
        {
            return new CheckBox
            {
                Content = text,
                Foreground = FreezeBrush("#D6E0E6"),
                FontSize = 13,
                Margin = new Thickness(0, 8, 0, 0)
            };
        }

        private static Button MakeMenuButton(string text, string bgHex)
        {
            return new Button
            {
                Content = text,
                Height = 38,
                Margin = new Thickness(3, 0, 3, 0),
                Background = FreezeBrush(bgHex),
                Foreground = FreezeBrush("#FFFFFF"),
                BorderBrush = FreezeBrush("#70828E"),
                BorderThickness = new Thickness(1),
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                Cursor = Cursors.Hand
            };
        }

        private static void SelectComboTag(ComboBox cb, string value)
        {
            foreach (var item in cb.Items)
            {
                var cbi = item as ComboBoxItem;
                if (cbi != null && string.Equals(Convert.ToString(cbi.Tag), value, StringComparison.OrdinalIgnoreCase))
                {
                    cb.SelectedItem = cbi;
                    return;
                }
            }
            if (cb.Items.Count > 0) cb.SelectedIndex = 0;
        }

        private static string GetComboTag(ComboBox cb, string fallback)
        {
            var cbi = cb.SelectedItem as ComboBoxItem;
            return cbi == null ? fallback : Convert.ToString(cbi.Tag);
        }

        private static SolidColorBrush FreezeBrush(string hex)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            brush.Freeze();
            return brush;
        }
    }
}
