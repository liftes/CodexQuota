using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("CodexQuota")]
[assembly: AssemblyDescription("Local Codex and Gemini quota rings for Windows 11")]
[assembly: AssemblyVersion("0.9.1.0")]
[assembly: AssemblyFileVersion("0.9.1.0")]

namespace CodexQuota
{
    public sealed class QuotaApplication : Application
    {
        private sealed class ProviderState
        {
            public string Id;
            public string DisplayName;
            public IQuotaProvider Client;
            public QuotaPollScheduler Scheduler;
            public QuotaSnapshot Snapshot;
            public string ResolvedPath;
            public string Status;
            public bool LastRefreshFailed;
            public bool IsRefreshing;
            public bool LoginRequired;
            public DateTimeOffset LastAttemptAt;
        }

        private sealed class RingSlot
        {
            public string Key;
            public string Title;
            public string Label;
            public string ProviderId;
            public bool IsFiveHour;
            public string ColorHex;
            public QuotaWindow Quota;
            public bool IsStale;
            public RingControl Control;
        }

        private UserSettings settings;
        private QuotaSnapshot snapshot;
        private CodexRpcClient rpcClient;
        private ProviderState codexState;
        private ProviderState antigravityState;
        private ProviderState geminiState;
        private Window overlay;
        private Window details;
        private StackPanel overlayRingsPanel;
        private StackPanel previewRingsPanel;
        private RingControl fiveHourRing;
        private RingControl weeklyRing;
        private RingControl antigravityFiveHourRing;
        private RingControl antigravityWeeklyRing;
        private RingControl geminiFiveHourRing;
        private RingControl geminiWeeklyRing;
        private ToolTip fiveHourTooltip;
        private ToolTip weeklyTooltip;
        private ToolTip antigravityFiveHourTooltip;
        private ToolTip antigravityWeeklyTooltip;
        private ToolTip geminiFiveHourTooltip;
        private ToolTip geminiWeeklyTooltip;
        private RingControl fiveHourPreview;
        private RingControl weeklyPreview;
        private RingControl antigravityFiveHourPreview;
        private RingControl antigravityWeeklyPreview;
        private RingControl geminiFiveHourPreview;
        private RingControl geminiWeeklyPreview;
        private List<RingSlot> activeSlots = new List<RingSlot>();
        private Forms.NotifyIcon tray;
        private System.Drawing.Icon appIcon;
        private TaskbarHost taskbarHost;
        private QuotaHoverPresenter hoverPresenter;
        private TokenUsageStore tokenStore;
        private TimeZoneInfo tokenZone;
        private TimeZoneInfo TokenZone
        {
            get
            {
                if (tokenZone == null)
                {
                    foreach (var zone_ in TimeZoneInfo.GetSystemTimeZones())
                        if (zone_.Id == settings.TokenTimeZoneId) { tokenZone = zone_; break; }
                    if (tokenZone == null) tokenZone = TimeZoneInfo.FindSystemTimeZoneById("China Standard Time");
                }
                return tokenZone;
            }
        }
        private TokenUsageSnapshot tokenUsageSnapshot;
        private TextBlock tokenUsageLogText;
        private bool tokenReading;
        private DateTime tokenMaintenanceDay = DateTime.MinValue;
        private DateTime tokenReconciliationDay = DateTime.MinValue;
        private DateTimeOffset tokenTodayAttempt = DateTimeOffset.MinValue;
        private void RequestTokenUsage() { UpdateTokenUsage(false); }
        private async void UpdateTokenUsage(bool manual)
        {
            if (isRendering || isClosing || tokenReading || settings == null) return;
            DateTimeOffset now_ = DateTimeOffset.Now;
            TimeZoneInfo zone_ = TokenZone;
            DateTime day_ = TimeZoneInfo.ConvertTime(now_, zone_).Date;
            bool reconcile_ = settings.ShowTokenUsage && IsCodexEnabled();
            bool viewing_ = (hoverPresenter != null && hoverPresenter.Popup.IsOpen && (hoverPresenter.CurrentKey ?? "").StartsWith("codex:", StringComparison.Ordinal)) || (tokenUsageLogText != null && tokenUsageLogText.IsVisible);
            int interval_ = manual ? 15 : saverActive ? 300 : 60;
            bool refreshToday_ = reconcile_ && (viewing_ || manual) && (now_ - tokenTodayAttempt).TotalSeconds >= interval_;
            bool dailyDue_ = tokenMaintenanceDay != day_ || (reconcile_ && tokenReconciliationDay != day_);
            if (!dailyDue_ && !refreshToday_) return;
            tokenReading = true;
            tokenMaintenanceDay = day_;
            if (reconcile_) tokenReconciliationDay = day_;
            if (refreshToday_) tokenTodayAttempt = now_;
            try
            {
                if (tokenStore == null) tokenStore = TokenUsageStore.ForCurrentUser(UserSettings.DataDirectory, zone_);
                var store_ = tokenStore;
                var data_ = await Task.Run(() => store_.Maintain(now_, reconcile_, refreshToday_, interval_));
                if (store_ != tokenStore) return;
                if (data_.LastTodayCheckedAt.HasValue && data_.LastTodayCheckedAt.Value > tokenTodayAttempt) tokenTodayAttempt = data_.LastTodayCheckedAt.Value;
                tokenUsageSnapshot = data_;
                if (!isClosing)
                {
                    if (hoverPresenter != null) hoverPresenter.SetUsage(data_);
                    UpdateTokenUsageLog();
                }
            }
            catch (Exception) { if (tokenUsageLogText != null) tokenUsageLogText.Text = "Token 日志读取失败；可稍后重试。"; }
            finally { tokenReading = false; if (tokenStore == null && zone_ != TokenZone) UpdateTokenUsage(true); }
        }
        private void UpdateTokenUsageLog()
        {
            if (tokenUsageLogText == null) return;
            TokenUsageSnapshot data_ = tokenUsageSnapshot;
            if (data_ == null) { tokenUsageLogText.Text = "本机 Token 日志：尚未核对。"; return; }
            string latestDay_ = null;
            foreach (string day_ in data_.Days.Keys)
                if (String.CompareOrdinal(day_, latestDay_) > 0) latestDay_ = day_;
            tokenUsageLogText.Text = "今日用量：" + (data_.At(data_.DayAt(DateTimeOffset.UtcNow)) == null ? "暂无本机记录" : data_.TodaySum(data_.DayAt(DateTimeOffset.UtcNow)))
                + "\n最近记录日期：" + (latestDay_ ?? "无")
                + "\n今日上次核对：" + (data_.LastTodayCheckedAt.HasValue ? TimeZoneInfo.ConvertTime(data_.LastTodayCheckedAt.Value, data_.Zone).ToString("yyyy-MM-dd HH:mm:ss zzz") : "尚未核对")
                + "\n历史上次核对：" + (data_.LastCheckedAt.HasValue ? TimeZoneInfo.ConvertTime(data_.LastCheckedAt.Value, data_.Zone).ToString("yyyy-MM-dd HH:mm:ss zzz") : "尚未核对")
                + "\n读取状态：" + (data_.TodayCheckComplete ? "本机日志核对完成" : "日志缺失或读取不完整")
                + "\n数据来源：本机 Codex 会话日志，不包含未同步到本机的会话。";
        }
        private async void RefreshCardProvider(string key)
        {
            if(key==null)return; if(key.StartsWith("codex:"))UpdateTokenUsage(true); var state_=key.StartsWith("codex:")?codexState:key.StartsWith("gemini:")?geminiState:antigravityState;
            if(state_==null)return;
            if(networkUnavailable){hoverPresenter.SetRefreshStatus(key,"离线 · 无法刷新",false);return;}
            if(state_.IsRefreshing){hoverPresenter.SetRefreshStatus(key,"正在刷新…",false);return;}
            if(state_.Id=="gemini"&&(DateTimeOffset.UtcNow-state_.LastAttemptAt).TotalSeconds<60){hoverPresenter.SetRefreshStatus(key,"请稍后刷新",false);return;}
            hoverPresenter.SetRefreshStatus(key,"正在刷新…",true); await RefreshProviderAsync(state_); if(!isClosing){hoverPresenter.SetRefreshStatus(key,state_.LastRefreshFailed?"刷新失败 · 重试":"↻  立即刷新",false);}
        }
        private HoverDesignControls hoverDesign;
        private int nativeHoverIndex = -1;
        private Rect lastTaskbarBounds = Rect.Empty;
        private DateTime lastTaskbarSampleAt = DateTime.MinValue;
        private Color? lastTaskbarRgb;
        private Color? appliedTaskbarRgb;
        private Color? candidateTaskbarRgb;
        private bool candidateTaskbarLight;
        private TextBlock taskbarSampleStatusText;
        private StackPanel providerOverviewPanel;
        private bool contextMenuOpen;
        private StartupRegistrationService startupRegistration;
        private double hostScale;
        private int hostWidth, hostHeight;
        private Border frameSurface;
        private StackPanel frameRow;
        private RenderTargetBitmap frameBitmap;
        private string lastClockKey;
        private double frameScale;
        private string diagnosticsPath;
        private DispatcherTimer diagnosticsTimer;
        private long renderedFrames, positionChecks, paletteSamples, providerReads;
        [DllImport("user32.dll")] private static extern uint GetGuiResources(IntPtr process, uint flags);
        private DateTime retryAttachmentAt;
        private string attachmentError;
        private DispatcherTimer refreshTimer;
        private DispatcherTimer activityTimer;
        private bool saverActive;
        private bool performanceActive;
        private bool networkUnavailable;
        private TextBlock powerStatusText;
        private DispatcherTimer clockTimer;
        private DispatcherTimer positionDebounce;
        private DispatcherTimer recoveryTimer;
        private ShellWatcher shellWatcher;
        private QuotaPollScheduler pollScheduler;
        private bool pendingPosition;
        private bool isLocating;
        private bool needsZOrderRefresh;
        private uint taskbarCreatedMessage;
        private DateTimeOffset lastActivityCheck;
        private bool isClosing;
        private string status = "正在连接…";
        private string anchorStatus = "正在定位任务栏…";
        private TextBlock accountText, fiveHourText, weeklyText, updateText, stateText, anchorText;
        private bool isLight;
        private bool isRendering;
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string message);

        [STAThread]
        public static int Main(string[] args)
        {
            NativeMethods.EnableDpiAwareness();
            if (args.Length == 2 && args[0] == "--probe") return Probe(args[1]);
            if(args.Length==2 && (args[0]=="--render-card-dark"||args[0]=="--render-card-light")){RenderCard(args[1], args[0].EndsWith("dark")?"Dark":"Light");return 0;}
            if (args.Length == 2 && args[0] == "--render-preview") { RenderPreview(args[1]); return 0; }
            if (args.Length == 2 && args[0] == "--render-settings") { RenderSettings(args[1]); return 0; }
            if (args.Length == 2 && args[0] == "--render-settings-dark") { RenderSettings(args[1],"Dark"); return 0; }
            if (args.Length == 2 && args[0] == "--render-hover-design") { RenderSettings(args[1],"Light",true); return 0; }
            if (args.Length == 2 && args[0] == "--render-hover-design-dark") { RenderSettings(args[1],"Dark",true); return 0; }
            bool isSmoke_ = args.Length == 2 && args[0] == "--smoke-ui";
            bool isNew_;
            using (Mutex mutex_ = new Mutex(true, isSmoke_ ? "Local\\CodexQuotaSmoke" : "Local\\CodexQuotaV01", out isNew_))
            {
                if (!isNew_) { MessageBox.Show("CodexQuota 已在运行，请从任务栏圆环或系统托盘打开。", "CodexQuota"); return 0; }
                QuotaApplication application_ = new QuotaApplication();
                application_.isRendering = isSmoke_;
                if (args.Length == 2 && args[0] == "--diagnostics") application_.diagnosticsPath = Path.GetFullPath(args[1]);
                application_.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                application_.Startup += application_.Start;
                application_.Exit += application_.Stop;
                if (args.Length == 2 && args[0] == "--smoke-ui")
                {
                    DispatcherTimer smokeTimer_ = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                    smokeTimer_.Tick += delegate
                    {
                        smokeTimer_.Stop();
                        File.WriteAllText(args[1], new JavaScriptSerializer().Serialize(new {
                            ApplicationStarted = true, OverlayCreated = application_.overlay != null,
                            TrayCreated = application_.tray != null, AnchorStatus = application_.anchorStatus,
                            QuotaAvailable = application_.snapshot != null }), new UTF8Encoding(false));
                        application_.Shutdown();
                    };
                    application_.Startup += delegate { smokeTimer_.Start(); };
                }
                application_.DispatcherUnhandledException += delegate(object sender_, DispatcherUnhandledExceptionEventArgs event_)
                {
                    event_.Handled = true;
                    MessageBox.Show("遇到界面错误。请退出后重新运行 CodexQuota。", "CodexQuota");
                    application_.Shutdown(1);
                };
                application_.Run();
                return 0;
            }
        }

        private void EnsureProviderStates()
        {
            DateTimeOffset now_ = DateTimeOffset.UtcNow;
            if (codexState == null)
            {
                codexState = new ProviderState
                {
                    Id = "codex",
                    DisplayName = "Codex",
                    Status = "正在连接 Codex…",
                    Scheduler = pollScheduler ?? new QuotaPollScheduler(settings.RefreshSeconds, settings.AdaptivePolling, now_)
                };
                pollScheduler = codexState.Scheduler;
            }
            if (antigravityState == null)
            {
                antigravityState = new ProviderState
                {
                    Id = "antigravity",
                    DisplayName = "Antigravity",
                    Status = "等待连接 Antigravity CLI…",
                    Scheduler = new QuotaPollScheduler(settings.RefreshSeconds, settings.AdaptivePolling, now_)
                };
            }
            if (geminiState == null)
            {
                geminiState = new ProviderState
                {
                    Id = "gemini",
                    DisplayName = "Gemini",
                    Status = "等待连接 GeminiWebHelper…",
                    Scheduler = new QuotaPollScheduler(Math.Max(120, settings.RefreshSeconds), settings.AdaptivePolling, now_)
                };
            }
        }

        private bool IsCodexEnabled()
        {
            return settings.ShowCodex;
        }

        private bool IsAntigravityEnabled()
        {
            return settings.ShowAntigravity;
        }

        private bool IsGeminiEnabled()
        {
            return settings.ShowGemini;
        }

        private int ActiveProviderCount()
        {
            int count_ = 0;
            if (IsCodexEnabled()) count_++;
            if (IsAntigravityEnabled()) count_++;
            if (IsGeminiEnabled()) count_++;
            return count_;
        }

        private string GetFiveHourMode(string providerId)
        {
            if (providerId == "antigravity") return settings.AntigravityFiveHourMode;
            if (providerId == "gemini") return settings.GeminiFiveHourMode;
            return settings.CodexFiveHourMode;
        }

        private bool ShowFiveHourFor(string providerId, QuotaSnapshot targetSnapshot)
        {
            string mode_ = GetFiveHourMode(providerId);
            return mode_ == "Show" || (mode_ == "Auto" && (targetSnapshot == null || targetSnapshot.FiveHour != null));
        }

        private bool ShowFiveHour()
        {
            if (IsCodexEnabled()) return ShowFiveHourFor("codex", (codexState != null && codexState.Snapshot != null) ? codexState.Snapshot : snapshot);
            if (IsAntigravityEnabled()) return ShowFiveHourFor("antigravity", antigravityState != null ? antigravityState.Snapshot : null);
            return ShowFiveHourFor("gemini", geminiState != null ? geminiState.Snapshot : null);
        }

        private async void Start(object sender, StartupEventArgs eventArgs)
        {
            settings = UserSettings.Load();
            UiTheme.Apply(settings.ThemeMode); isLight = UiTheme.IsLight;
            taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
            EnsureProviderStates();
            networkUnavailable = !System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable();
            ApplyPowerPolicy();
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
            positionDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            positionDebounce.Tick += async delegate { positionDebounce.Stop(); await RepositionAsync(); };
            CreateOverlay(); CreateTray();
            shellWatcher = new ShellWatcher();
            shellWatcher.Changed += OnShellChanged;
            TaskbarAnchor.LayoutChanged += OnAnchorLayoutChanged;
            shellWatcher.Start();
            refreshTimer = new DispatcherTimer();
            refreshTimer.Tick += async delegate
            {
                refreshTimer.Stop();
                await RefreshDueProvidersAsync();
            };
            activityTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(saverActive ? 15 : 5) };
            activityTimer.Tick += delegate { ObserveActivity(); };
            activityTimer.Start();
            clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(saverActive ? 15 : 5) };
            clockTimer.Tick += delegate { TickLocalUi(); };
            clockTimer.Start();
            RequestTokenUsage();
            // Placement checks never query CLI or wait for quota updates.
            recoveryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            recoveryTimer.Tick += delegate
            {
                shellWatcher.RefreshTaskbar();
                if (settings.PositionMode != "Tray") RequestPositionUpdate(false);
            };
            recoveryTimer.Start();
            if (diagnosticsPath != null)
            {
                diagnosticsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
                diagnosticsTimer.Tick += delegate { SampleDiagnostics(); };
                SampleDiagnostics();
                if (diagnosticsPath != null) diagnosticsTimer.Start();
            }
            await RepositionAsync();
            await RefreshDueProvidersAsync();
            ScheduleQuotaWake();
        }

        private bool ReadOnBattery()
        {
            bool battery_ = false;
            try { battery_ = Forms.SystemInformation.PowerStatus.PowerLineStatus == Forms.PowerLineStatus.Offline; } catch { }
            return battery_;
        }

        private int GeminiIntervalSeconds()
        {
            return 60 * (saverActive ? settings.GeminiSaverMinutes : performanceActive ? settings.GeminiPerformanceMinutes : settings.GeminiBalancedMinutes);
        }

        private string PowerStatusLabel()
        {
            return saverActive ? "当前策略：节能" : performanceActive ? "当前策略：性能" : "当前策略：均衡";
        }

        private void ApplyPowerPolicy()
        {
            bool battery_ = ReadOnBattery();
            saverActive = QuotaPollScheduler.ResolveSaver(settings.PowerMode, battery_);
            performanceActive = QuotaPollScheduler.ResolvePerformance(settings.PowerMode, battery_);
            DateTimeOffset now_ = DateTimeOffset.UtcNow;
            int base_ = saverActive ? Math.Max(180, settings.RefreshSeconds * 2) : performanceActive ? settings.RefreshSeconds : Math.Max(60, settings.RefreshSeconds);
            int maximum_ = saverActive ? 900 : performanceActive ? Math.Max(180, base_) : 300;
            codexState.Scheduler.ApplyPolicy(base_, settings.AdaptivePolling, maximum_, !saverActive, 0, now_);
            antigravityState.Scheduler.ApplyPolicy(base_, settings.AdaptivePolling, maximum_, !saverActive, 0, now_);
            geminiState.Scheduler.ApplyPolicy(GeminiIntervalSeconds(), true, 3600, false, 900, now_);
            if (activityTimer != null) activityTimer.Interval = TimeSpan.FromSeconds(saverActive ? 15 : 5);
            UpdateClockCadence();
            if (powerStatusText != null) powerStatusText.Text = PowerStatusLabel();
            ScheduleQuotaWake();
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs eventArgs)
        {
            if (isClosing) return;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (isClosing) return;
                ApplyPowerPolicy();
                RequestPositionUpdate(true);
            }));
        }

        private void OnNetworkAvailabilityChanged(object sender, System.Net.NetworkInformation.NetworkAvailabilityEventArgs eventArgs)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (isClosing) return;
                networkUnavailable = !System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable();
                if (networkUnavailable)
                {
                    foreach (ProviderState state_ in new[] { codexState, antigravityState, geminiState })
                        if (state_ != null && IsProviderEnabled(state_)) state_.LastRefreshFailed = true;
                }
                PaintRings(); UpdateDetailText(); ScheduleQuotaWake();
            }));
        }

        private void CreateOverlay()
        {
            EnsureProviderStates();
            hoverPresenter = new QuotaHoverPresenter();
            hoverPresenter.OpenSettings=ShowDetails;hoverPresenter.RefreshProvider=RefreshCardProvider;hoverPresenter.RequestUsage=RequestTokenUsage;hoverPresenter.Closed=UpdateClockCadence;
            hoverPresenter.TokenExpansionChanged=delegate(int level) { settings.TokenExpansionLevel=level; SaveSettings(); };
            hoverPresenter.SetAppearance(settings.GetHoverAppearance());
            overlay = new Window { Title = "CodexQuota", Width = 78, Height = 36, WindowStyle = WindowStyle.None,
                AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false,
                ResizeMode = ResizeMode.NoResize, Topmost = true, Opacity = isRendering ? 0 : 1 };
            overlayRingsPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
            fiveHourRing = new RingControl { Label = "5h", Margin = new Thickness(0, 0, settings.RingGap, 0) };
            weeklyRing = new RingControl { Label = "周", Margin = new Thickness(0) };
            antigravityFiveHourRing = new RingControl { Label = "5h", Margin = new Thickness(0, 0, settings.RingGap, 0) };
            antigravityWeeklyRing = new RingControl { Label = "周", Margin = new Thickness(0) };
            geminiFiveHourRing = new RingControl { Label = "5h", Margin = new Thickness(0, 0, settings.RingGap, 0) };
            geminiWeeklyRing = new RingControl { Label = "周", Margin = new Thickness(0) };
            fiveHourTooltip = CreateRingTooltip(fiveHourRing, "codex:5h");
            weeklyTooltip = CreateRingTooltip(weeklyRing, "codex:weekly");
            antigravityFiveHourTooltip = CreateRingTooltip(antigravityFiveHourRing, "antigravity:5h");
            antigravityWeeklyTooltip = CreateRingTooltip(antigravityWeeklyRing, "antigravity:weekly");
            geminiFiveHourTooltip = CreateRingTooltip(geminiFiveHourRing, "gemini:5h");
            geminiWeeklyTooltip = CreateRingTooltip(geminiWeeklyRing, "gemini:weekly");
            overlayRingsPanel.Children.Add(fiveHourRing);
            overlayRingsPanel.Children.Add(weeklyRing);
            overlayRingsPanel.Children.Add(antigravityFiveHourRing);
            overlayRingsPanel.Children.Add(antigravityWeeklyRing);
            overlayRingsPanel.Children.Add(geminiFiveHourRing);
            overlayRingsPanel.Children.Add(geminiWeeklyRing);
            overlay.Content = overlayRingsPanel;
            overlay.SourceInitialized += delegate
            {
                IntPtr handle_ = new WindowInteropHelper(overlay).Handle;
                NativeMethods.ConfigureOverlay(handle_);
                HwndSource.FromHwnd(handle_).AddHook(OverlayMessage);
            };
            overlay.MouseLeftButtonUp += delegate { ShowDetails(); };
            overlay.MouseRightButtonUp += delegate { OnNativeHoverChanged(-1); UiTheme.ApplyContextMenuTheme(tray.ContextMenuStrip); tray.ContextMenuStrip.Show(Forms.Cursor.Position); };
            overlay.Closing += delegate(object sender_, System.ComponentModel.CancelEventArgs event_) { if (!isClosing) { event_.Cancel = true; overlay.Hide(); } };
            new WindowInteropHelper(overlay).EnsureHandle();
            PaintRings();
        }

        private void CreateTray()
        {
            using (Stream iconStream_ = Assembly.GetExecutingAssembly().GetManifestResourceStream("CodexQuota.AppIcon"))
                appIcon = new System.Drawing.Icon(iconStream_, 32, 32);
            tray = new Forms.NotifyIcon { Icon = appIcon, Text = "CodexQuota · 正在读取额度", Visible = !isRendering };
            Forms.ContextMenuStrip menu_ = new Forms.ContextMenuStrip();
            menu_.Items.Add("查看额度 / 设置", null, delegate { Dispatcher.BeginInvoke(new Action(ShowDetails)); });
            menu_.Items.Add("立即刷新", null, delegate { Dispatcher.BeginInvoke(new Action(async delegate { await RefreshAsync(); })); });
            menu_.Items.Add(new Forms.ToolStripSeparator());
            menu_.Items.Add("恢复开始按钮左侧显示", null, delegate { Dispatcher.BeginInvoke(new Action(async delegate { settings.PositionMode = "StartLeft"; settings.OffsetX = settings.OffsetY = 0; SaveSettings(); await RepositionAsync(); })); });
            menu_.Items.Add("退出", null, delegate { Dispatcher.BeginInvoke(new Action(delegate { Shutdown(); })); });
            menu_.Opening += delegate { contextMenuOpen = true; OnNativeHoverChanged(-1); UiTheme.ApplyContextMenuTheme(menu_); };
            menu_.Closed += delegate { contextMenuOpen = false; };
            UiTheme.ApplyContextMenuTheme(menu_);
            tray.ContextMenuStrip = menu_;
            tray.DoubleClick += delegate { Dispatcher.BeginInvoke(new Action(ShowDetails)); };
        }

        private void OnAnchorLayoutChanged() { RequestPositionUpdate(false); }
        private void OnShellChanged() { RequestPositionUpdate(true); }

        private void ObserveActivity()
        {
            if (isClosing || (DateTimeOffset.UtcNow - lastActivityCheck).TotalSeconds < 5) return;
            lastActivityCheck = DateTimeOffset.UtcNow;
            bool changed_ = false;
            try
            {
                uint processId_;
                NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out processId_);
                using (Process process_ = Process.GetProcessById((int)processId_))
                {
                    string name_ = process_.ProcessName.ToLowerInvariant();
                    if (name_ == "codex" || name_ == "code" || name_ == "windowsterminal")
                    {
                        DateTimeOffset now_ = DateTimeOffset.UtcNow;
                        if (IsCodexEnabled() && codexState != null)
                        {
                            DateTimeOffset before_ = codexState.Scheduler.NextDueAt;
                            codexState.Scheduler.MarkActivity(now_);
                            changed_ |= before_ != codexState.Scheduler.NextDueAt;
                        }
                    }
                    if (name_ == "agy" || name_ == "antigravity" || name_ == "code" || name_ == "windowsterminal")
                    {
                        DateTimeOffset now_ = DateTimeOffset.UtcNow;
                        if (IsAntigravityEnabled() && antigravityState != null)
                        {
                            DateTimeOffset before_ = antigravityState.Scheduler.NextDueAt;
                            antigravityState.Scheduler.MarkActivity(now_);
                            changed_ |= before_ != antigravityState.Scheduler.NextDueAt;
                        }
                    }
                }
            }
            catch { }
            if (changed_) ScheduleQuotaWake();
        }

        private void RequestPositionUpdate(bool raise)
        {
            if (isClosing || positionDebounce == null) return;
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(delegate { RequestPositionUpdate(raise); })); return; }
            needsZOrderRefresh = needsZOrderRefresh || raise;
            if (!positionDebounce.IsEnabled) positionDebounce.Start();
        }

        private IntPtr OverlayMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (settings == null || isClosing) return IntPtr.Zero;
            if (message == 0x031A || message == 0x001A || message == 0x0015)
            {
                UiTheme.Apply(settings.ThemeMode); isLight = UiTheme.IsLight;
                if (hoverDesign != null) hoverDesign.RefreshPreview();
            }
            if (message == 0x007E || message == 0x02E0 || message == 0x031A || message == 0x001A || (uint)message == taskbarCreatedMessage)
            {
                if (shellWatcher != null) shellWatcher.RefreshTaskbar();
                TaskbarAnchor.InvalidateLayout(); RequestPositionUpdate(true);
            }
            return IntPtr.Zero;
        }

        private void TickLocalUi()
        {
            if (isClosing) return;
            RequestTokenUsage();
            DateTimeOffset now_ = DateTimeOffset.UtcNow;
            bool codexStale_ = IsProviderStale(codexState);
            bool agyStale_ = IsProviderStale(antigravityState);
            bool geminiStale_ = IsProviderStale(geminiState);
            RingControl[] codexRings_ = { fiveHourRing, weeklyRing, fiveHourPreview, weeklyPreview };
            foreach (RingControl ring_ in codexRings_) UpdateRingClock(ring_, codexStale_, now_);
            RingControl[] agyRings_ = { antigravityFiveHourRing, antigravityWeeklyRing, antigravityFiveHourPreview, antigravityWeeklyPreview };
            foreach (RingControl ring_ in agyRings_) UpdateRingClock(ring_, agyStale_, now_);
            RingControl[] geminiRings_ = { geminiFiveHourRing, geminiWeeklyRing, geminiFiveHourPreview, geminiWeeklyPreview };
            foreach (RingControl ring_ in geminiRings_) UpdateRingClock(ring_, geminiStale_, now_);
            for (int i_ = 0; i_ < activeSlots.Count; i_++)
            {
                RingSlot slot_ = activeSlots[i_];
                slot_.IsStale = slot_.ProviderId == "gemini" ? geminiStale_ : slot_.ProviderId == "antigravity" ? agyStale_ : codexStale_;
            }
            UpdateTooltipContent(fiveHourTooltip, FormatTitle("codex", true), fiveHourRing, codexStale_, now_);
            UpdateTooltipContent(weeklyTooltip, FormatTitle("codex", false), weeklyRing, codexStale_, now_);
            UpdateTooltipContent(antigravityFiveHourTooltip, FormatTitle("antigravity", true), antigravityFiveHourRing, agyStale_, now_);
            UpdateTooltipContent(antigravityWeeklyTooltip, FormatTitle("antigravity", false), antigravityWeeklyRing, agyStale_, now_);
            UpdateTooltipContent(geminiFiveHourTooltip, FormatTitle("gemini", true), geminiFiveHourRing, geminiStale_, now_);
            UpdateTooltipContent(geminiWeeklyTooltip, FormatTitle("gemini", false), geminiWeeklyRing, geminiStale_, now_);
            UpdateNativeHover();
            if (details != null && details.IsVisible) UpdateDetailText();
            if (taskbarHost != null && lastClockKey != GetClockKey(now_)) PaintTaskbarFrame();
        }

        private string GetClockKey(DateTimeOffset nowUtc)
        {
            StringBuilder key_ = new StringBuilder();
            foreach (RingSlot slot_ in activeSlots)
                key_.Append(slot_.Key).Append(slot_.IsStale).Append(RingControl.ClockKey(slot_.Label, slot_.Quota,
                    settings.CenterDisplay, settings.ShowResetRing, settings.RingSize * Math.Max(1, hostScale), nowUtc)).Append("|");
            return key_.ToString();
        }

        private void UpdateRingClock(RingControl ring, bool stale, DateTimeOffset nowUtc)
        {
            if (ring == null) return;
            bool staleChanged_ = ring.IsStale != stale;
            string oldKey_ = RingControl.ClockKey(ring.Label, ring.Quota, ring.CenterDisplay, ring.ShowResetRing, ring.Width, ring.NowUtc ?? nowUtc);
            string newKey_ = RingControl.ClockKey(ring.Label, ring.Quota, ring.CenterDisplay, ring.ShowResetRing, ring.Width, nowUtc);
            ring.IsStale = stale;
            if (staleChanged_ || oldKey_ != newKey_)
            {
                ring.NowUtc = nowUtc;
                if (ring.IsVisible) ring.InvalidateVisual();
            }
        }

        private void UpdateTooltipContent(ToolTip tooltip, string title, RingControl ring, bool stale, DateTimeOffset nowUtc)
        {
            if (tooltip != null && tooltip.IsOpen && ring != null)
                tooltip.Content = QuotaHoverPresenter.BuildContent(title, ring.Quota, stale, nowUtc, settings.GetHoverAppearance());
        }

        private bool IsStale()
        {
            return IsProviderStale(codexState);
        }

        private bool IsProviderStale(ProviderState state)
        {
            if (state == null) return false;
            if (networkUnavailable || state.LastRefreshFailed || state.LoginRequired) return true;
            if (state.Snapshot == null || (state.Id == "gemini" && !settings.GeminiBackgroundPolling)) return false;
            return (state.Scheduler == null
                ? (DateTimeOffset.UtcNow - state.Snapshot.UpdatedAt).TotalSeconds > settings.RefreshSeconds * 2 + 15
                : DateTimeOffset.UtcNow > state.Scheduler.NextDueAt.AddSeconds(Math.Max(15, settings.RefreshSeconds)));
        }

        private string FormatTitle(string providerId, bool isFiveHour)
        {
            string prefix_ = "";
            if (ActiveProviderCount() > 1 || providerId != "codex")
            {
                prefix_ = providerId == "antigravity" ? "Antigravity · "
                    : providerId == "gemini" ? "Gemini · "
                    : "Codex · ";
            }
            return prefix_ + (isFiveHour ? "五小时额度" : "周额度");
        }

        private List<RingSlot> BuildActiveSlots()
        {
            List<RingSlot> slots_ = new List<RingSlot>();
            if (IsCodexEnabled())
            {
                QuotaSnapshot codexSnap_ = (codexState != null && codexState.Snapshot != null) ? codexState.Snapshot : snapshot;
                bool codexStale_ = IsProviderStale(codexState);
                if (ShowFiveHourFor("codex", codexSnap_))
                {
                    slots_.Add(new RingSlot
                    {
                        Key = "codex:5h",
                        Title = FormatTitle("codex", true),
                        Label = "5h",
                        ProviderId = "codex",
                        IsFiveHour = true,
                        ColorHex = settings.FiveHourColor,
                        Quota = codexSnap_ == null ? null : codexSnap_.FiveHour,
                        IsStale = codexStale_,
                        Control = fiveHourRing
                    });
                }
                slots_.Add(new RingSlot
                {
                    Key = "codex:weekly",
                    Title = FormatTitle("codex", false),
                    Label = "周",
                    ProviderId = "codex",
                    IsFiveHour = false,
                    ColorHex = settings.WeeklyColor,
                    Quota = codexSnap_ == null ? null : codexSnap_.Weekly,
                    IsStale = codexStale_,
                    Control = weeklyRing
                });
            }
            if (IsAntigravityEnabled())
            {
                QuotaSnapshot agySnap_ = antigravityState != null ? antigravityState.Snapshot : null;
                bool agyStale_ = IsProviderStale(antigravityState);
                if (ShowFiveHourFor("antigravity", agySnap_))
                {
                    slots_.Add(new RingSlot
                    {
                        Key = "antigravity:5h",
                        Title = FormatTitle("antigravity", true),
                        Label = "5h",
                        ProviderId = "antigravity",
                        IsFiveHour = true,
                        ColorHex = settings.AntigravityFiveHourColor,
                        Quota = agySnap_ == null ? null : agySnap_.FiveHour,
                        IsStale = agyStale_,
                        Control = antigravityFiveHourRing
                    });
                }
                slots_.Add(new RingSlot
                {
                    Key = "antigravity:weekly",
                    Title = FormatTitle("antigravity", false),
                    Label = "周",
                    ProviderId = "antigravity",
                    IsFiveHour = false,
                    ColorHex = settings.AntigravityWeeklyColor,
                    Quota = agySnap_ == null ? null : agySnap_.Weekly,
                    IsStale = agyStale_,
                    Control = antigravityWeeklyRing
                });
            }
            if (IsGeminiEnabled())
            {
                QuotaSnapshot geminiSnap_ = geminiState != null ? geminiState.Snapshot : null;
                bool geminiStale_ = IsProviderStale(geminiState);
                if (ShowFiveHourFor("gemini", geminiSnap_))
                {
                    slots_.Add(new RingSlot
                    {
                        Key = "gemini:5h",
                        Title = FormatTitle("gemini", true),
                        Label = "5h",
                        ProviderId = "gemini",
                        IsFiveHour = true,
                        ColorHex = settings.GeminiFiveHourColor,
                        Quota = geminiSnap_ == null ? null : geminiSnap_.FiveHour,
                        IsStale = geminiStale_,
                        Control = geminiFiveHourRing
                    });
                }
                slots_.Add(new RingSlot
                {
                    Key = "gemini:weekly",
                    Title = FormatTitle("gemini", false),
                    Label = "周",
                    ProviderId = "gemini",
                    IsFiveHour = false,
                    ColorHex = settings.GeminiWeeklyColor,
                    Quota = geminiSnap_ == null ? null : geminiSnap_.Weekly,
                    IsStale = geminiStale_,
                    Control = geminiWeeklyRing
                });
            }
            return slots_;
        }

        private int[] GetGroupSizes(List<RingSlot> slots)
        {
            int codexCount_ = 0;
            int agyCount_ = 0;
            int geminiCount_ = 0;
            for (int i_ = 0; i_ < slots.Count; i_++)
            {
                if (slots[i_].ProviderId == "antigravity") agyCount_++;
                else if (slots[i_].ProviderId == "gemini") geminiCount_++;
                else codexCount_++;
            }
            List<int> sizes_ = new List<int>();
            if (codexCount_ > 0) sizes_.Add(codexCount_);
            if (agyCount_ > 0) sizes_.Add(agyCount_);
            if (geminiCount_ > 0) sizes_.Add(geminiCount_);
            return sizes_.ToArray();
        }

        private double GetEffectiveGroupGap()
        {
            return ActiveProviderCount() > 1 ? settings.ProviderGroupGap : 0;
        }

        private void PaintRings()
        {
            EnsureProviderStates();
            activeSlots = BuildActiveSlots();
            int[] groupSizes_ = GetGroupSizes(activeSlots);
            double groupGap_ = GetEffectiveGroupGap();
            double width_ = RingLayout.WindowWidth(settings.RingSize, settings.RingGap, groupSizes_, groupGap_);
            if (overlay != null && overlay.Width != width_) { overlay.Width = width_; RequestPositionUpdate(false); }

            RingControl[] allOverlayRings_ = { fiveHourRing, weeklyRing, antigravityFiveHourRing, antigravityWeeklyRing, geminiFiveHourRing, geminiWeeklyRing };
            for (int i_ = 0; i_ < allOverlayRings_.Length; i_++)
            {
                if (allOverlayRings_[i_] != null) allOverlayRings_[i_].Visibility = Visibility.Collapsed;
            }

            for (int i_ = 0; i_ < activeSlots.Count; i_++)
            {
                RingSlot slot_ = activeSlots[i_];
                if (slot_.Control == null) continue;
                double rightMargin_ = 0;
                if (i_ < activeSlots.Count - 1)
                    rightMargin_ = activeSlots[i_].ProviderId != activeSlots[i_ + 1].ProviderId ? groupGap_ : settings.RingGap;
                slot_.Control.Visibility = Visibility.Visible;
                slot_.Control.Margin = new Thickness(0, 0, rightMargin_, 0);
                slot_.Control.Quota = slot_.Quota;
                slot_.Control.IsStale = slot_.IsStale;
                ApplyRingAppearance(slot_.Control, slot_.ColorHex);
            }

            DateTimeOffset now_ = DateTimeOffset.UtcNow;
            HoverAppearance hover_ = settings.GetHoverAppearance();
            if (fiveHourTooltip != null) fiveHourTooltip.Content = QuotaHoverPresenter.BuildContent(FormatTitle("codex", true), fiveHourRing.Quota, IsProviderStale(codexState), now_, hover_);
            if (weeklyTooltip != null) weeklyTooltip.Content = QuotaHoverPresenter.BuildContent(FormatTitle("codex", false), weeklyRing.Quota, IsProviderStale(codexState), now_, hover_);
            if (antigravityFiveHourTooltip != null) antigravityFiveHourTooltip.Content = QuotaHoverPresenter.BuildContent(FormatTitle("antigravity", true), antigravityFiveHourRing.Quota, IsProviderStale(antigravityState), now_, hover_);
            if (antigravityWeeklyTooltip != null) antigravityWeeklyTooltip.Content = QuotaHoverPresenter.BuildContent(FormatTitle("antigravity", false), antigravityWeeklyRing.Quota, IsProviderStale(antigravityState), now_, hover_);
            if (geminiFiveHourTooltip != null) geminiFiveHourTooltip.Content = QuotaHoverPresenter.BuildContent(FormatTitle("gemini", true), geminiFiveHourRing.Quota, IsProviderStale(geminiState), now_, hover_);
            if (geminiWeeklyTooltip != null) geminiWeeklyTooltip.Content = QuotaHoverPresenter.BuildContent(FormatTitle("gemini", false), geminiWeeklyRing.Quota, IsProviderStale(geminiState), now_, hover_);

            UpdateNativeHover();
            PaintAppearancePreview();
            PaintTaskbarFrame();
            UpdateTrayText();
        }

        private void UpdateTrayText()
        {
            if (tray == null) return;
            bool single_ = ActiveProviderCount() == 1;
            string text_ = "CodexQuota";
            if (IsCodexEnabled())
            {
                QuotaSnapshot cSnap_ = (codexState != null && codexState.Snapshot != null) ? codexState.Snapshot : snapshot;
                text_ += " · C周" + ShortQuota(cSnap_ == null ? null : cSnap_.Weekly);
                if (single_ && ShowFiveHourFor("codex", cSnap_))
                    text_ += " 5h" + ShortQuota(cSnap_ == null ? null : cSnap_.FiveHour);
            }
            if (IsAntigravityEnabled())
            {
                QuotaSnapshot aSnap_ = antigravityState != null ? antigravityState.Snapshot : null;
                text_ += " · A周" + ShortQuota(aSnap_ == null ? null : aSnap_.Weekly);
                if (single_ && ShowFiveHourFor("antigravity", aSnap_))
                    text_ += " 5h" + ShortQuota(aSnap_ == null ? null : aSnap_.FiveHour);
            }
            if (IsGeminiEnabled())
            {
                QuotaSnapshot gSnap_ = geminiState != null ? geminiState.Snapshot : null;
                text_ += " · G周" + ShortQuota(gSnap_ == null ? null : gSnap_.Weekly);
                if (single_ && ShowFiveHourFor("gemini", gSnap_))
                    text_ += " 5h" + ShortQuota(gSnap_ == null ? null : gSnap_.FiveHour);
            }
            if ((IsCodexEnabled() && IsProviderStale(codexState)) || (IsAntigravityEnabled() && IsProviderStale(antigravityState)) || (IsGeminiEnabled() && IsProviderStale(geminiState)))
                text_ += " · 已过期";
            tray.Text = text_.Length > 63 ? text_.Substring(0, 63) : text_;
        }

        private ToolTip CreateRingTooltip(RingControl ring, string key)
        {
            ToolTip tooltip_ = new ToolTip { Placement = System.Windows.Controls.Primitives.PlacementMode.Top, PlacementTarget = ring, StaysOpen = true };
            ring.ToolTip = tooltip_;
            ToolTipService.SetInitialShowDelay(ring, 300);
            ToolTipService.SetBetweenShowDelay(ring, 0);
            ToolTipService.SetShowDuration(ring, 60000);
            ToolTipService.SetShowOnDisabled(ring, true);
            ToolTipService.SetIsEnabled(ring, false);
            ring.MouseEnter += delegate
            {
                int slotIndex_ = FindSlotIndexByKey(key);
                if (slotIndex_ >= 0) BeginRingHover(slotIndex_, ring);
            };
            ring.MouseLeave += delegate { OnNativeHoverChanged(-1); };
            return tooltip_;
        }

        private int FindSlotIndexByKey(string key)
        {
            for (int i_ = 0; i_ < activeSlots.Count; i_++)
            {
                if (activeSlots[i_].Key == key) return i_;
            }
            return -1;
        }

        private void ApplyRingAppearance(RingControl ring, string color)
        {
            ring.Width = ring.Height = settings.RingSize;
            ring.RemainingColor = (Color)ColorConverter.ConvertFromString(color);
            ring.TrackColor = (Color)ColorConverter.ConvertFromString(settings.TrackColor);
            ring.TrackOpacity = settings.TrackOpacity;
            ring.CenterDisplay = settings.CenterDisplay;
            ring.ShowResetRing = settings.ShowResetRing;
            ring.ResetRingPlacement = settings.ResetRingPlacement;
            ring.ResetColor = (Color)ColorConverter.ConvertFromString(settings.ResetColor);
            ring.NowUtc = DateTimeOffset.UtcNow;
            ring.InvalidateVisual();
        }

        private void PaintAppearancePreview()
        {
            if (fiveHourPreview == null || weeklyPreview == null) return;
            RingControl[] previewControls_ = { fiveHourPreview, weeklyPreview, antigravityFiveHourPreview, antigravityWeeklyPreview, geminiFiveHourPreview, geminiWeeklyPreview };
            for (int i_ = 0; i_ < previewControls_.Length; i_++)
                if (previewControls_[i_] != null) previewControls_[i_].Visibility = Visibility.Collapsed;

            for (int i_ = 0; i_ < activeSlots.Count; i_++)
            {
                RingSlot slot_ = activeSlots[i_];
                RingControl target_ = slot_.Key == "codex:5h" ? fiveHourPreview
                    : slot_.Key == "codex:weekly" ? weeklyPreview
                    : slot_.Key == "antigravity:5h" ? antigravityFiveHourPreview
                    : slot_.Key == "antigravity:weekly" ? antigravityWeeklyPreview
                    : slot_.Key == "gemini:5h" ? geminiFiveHourPreview
                    : geminiWeeklyPreview;
                if (target_ == null) continue;
                double rightMargin_ = 0;
                if (i_ < activeSlots.Count - 1)
                    rightMargin_ = activeSlots[i_].ProviderId != activeSlots[i_ + 1].ProviderId ? GetEffectiveGroupGap() : settings.RingGap;
                target_.Visibility = Visibility.Visible;
                target_.Margin = new Thickness(0, 0, rightMargin_, 0);
                target_.Quota = slot_.Quota;
                target_.IsStale = slot_.IsStale;
                ApplyRingAppearance(target_, slot_.ColorHex);
            }
        }

        private sealed class DialogOwner : Forms.IWin32Window
        {
            public IntPtr Handle { get; private set; }
            public DialogOwner(IntPtr handle) { Handle = handle; }
        }

        private void AddColorPicker(Panel panel, string label, Func<string> readColor, Action<string> writeColor)
        {
            DockPanel row_ = new DockPanel { Margin = new Thickness(0, 5, 0, 3) };
            TextBlock name_ = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Width = 140 };
            Button colorButton_ = MakeButton(readColor().Substring(3));
            colorButton_.MinWidth = 110;
            Border swatch_ = new Border { Width = 16, Height = 16, Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(readColor())), Margin = new Thickness(0, 0, 6, 0) };
            StackPanel buttonBody_ = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock colorText_ = new TextBlock { Text = "#" + readColor().Substring(3), VerticalAlignment = VerticalAlignment.Center };
            buttonBody_.Children.Add(swatch_); buttonBody_.Children.Add(colorText_); colorButton_.Content = buttonBody_;
            colorButton_.Click += delegate
            {
                using (Forms.ColorDialog picker_ = new Forms.ColorDialog { FullOpen = true, AnyColor = true })
                {
                    Color current_ = (Color)ColorConverter.ConvertFromString(readColor());
                    picker_.Color = System.Drawing.Color.FromArgb(current_.R, current_.G, current_.B);
                    if (picker_.ShowDialog(new DialogOwner(new WindowInteropHelper(details).Handle)) != Forms.DialogResult.OK) return;
                    string chosen_ = Color.FromRgb(picker_.Color.R, picker_.Color.G, picker_.Color.B).ToString(CultureInfo.InvariantCulture);
                    writeColor(chosen_); swatch_.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(chosen_));
                    colorText_.Text = "#" + chosen_.Substring(3); SaveSettings(); PaintRings();
                }
            };
            row_.Children.Add(name_); row_.Children.Add(colorButton_); panel.Children.Add(row_);
        }

        private void ScheduleQuotaWake()
        {
            if (refreshTimer == null || isClosing) return;
            refreshTimer.Stop();
            if (networkUnavailable) return;
            List<DateTimeOffset> deadlines_ = new List<DateTimeOffset>();
            foreach (ProviderState state_ in new[] { codexState, antigravityState, geminiState })
                if (CanAutoRefresh(state_))
                    deadlines_.Add(GetAutomaticDeadline(state_));
            if (deadlines_.Count == 0) return;
            refreshTimer.Interval = QuotaPollScheduler.WakeDelay(DateTimeOffset.UtcNow, deadlines_.ToArray());
            refreshTimer.Start();
        }

        private bool CanAutoRefresh(ProviderState state)
        {
            return state != null && IsProviderEnabled(state) && !state.IsRefreshing && !state.LoginRequired
                && (state.Id != "gemini" || settings.GeminiBackgroundPolling);
        }

        private DateTimeOffset GetAutomaticDeadline(ProviderState state)
        {
            DateTimeOffset due_ = state.Scheduler.NextDueAt;
            if (state.Id == "gemini" && state.LastAttemptAt != default(DateTimeOffset))
            {
                DateTimeOffset earliest_ = state.LastAttemptAt.AddSeconds(GeminiIntervalSeconds());
                if (earliest_ > due_) due_ = earliest_;
            }
            return due_;
        }

        private async Task RefreshDueProvidersAsync()
        {
            if (isClosing || networkUnavailable) return;
            DateTimeOffset now_ = DateTimeOffset.UtcNow;
            List<Task> tasks_ = new List<Task>();
            foreach (ProviderState state_ in new[] { codexState, antigravityState, geminiState })
                if (CanAutoRefresh(state_) && GetAutomaticDeadline(state_) <= now_)
                    tasks_.Add(RefreshProviderAsync(state_));
            // Slow providers must not block scheduling of the other sources.
            ScheduleQuotaWake();
            if (tasks_.Count > 0) await Task.WhenAll(tasks_.ToArray());
        }

        private async Task RefreshAsync()
        {
            EnsureProviderStates();
            UpdateTokenUsage(true);
            List<Task> tasks_ = new List<Task>();
            if (IsCodexEnabled()) tasks_.Add(RefreshProviderAsync(codexState));
            if (IsAntigravityEnabled()) tasks_.Add(RefreshProviderAsync(antigravityState));
            if (IsGeminiEnabled()) tasks_.Add(RefreshProviderAsync(geminiState));
            ScheduleQuotaWake();
            if (tasks_.Count > 0) await Task.WhenAll(tasks_.ToArray());
        }

        private async Task RefreshProviderAsync(ProviderState state)
        {
            if (state == null || state.IsRefreshing || isClosing || networkUnavailable || !IsProviderEnabled(state)) return;
            // Manual refresh is permitted, but repeated Gemini clicks cannot create a burst of page loads.
            if (state.Id == "gemini" && state.LastAttemptAt != default(DateTimeOffset) &&
                (DateTimeOffset.UtcNow - state.LastAttemptAt).TotalSeconds < 60) return;
            state.LastAttemptAt = DateTimeOffset.UtcNow;
            state.IsRefreshing = true;
            state.Status = "正在刷新 " + state.DisplayName + "…";
            UpdateCombinedStatus();
            UpdateDetailText();
            try
            {
                if (state.Client == null)
                {
                    if (state.Id == "codex")
                    {
                        state.ResolvedPath = CodexLocator.Find(settings.CodexPath);
                        CodexRpcClient client_ = new CodexRpcClient();
                        client_.Start(state.ResolvedPath);
                        state.Client = client_;
                        rpcClient = client_;
                    }
                    else if (state.Id == "antigravity")
                    {
                        state.ResolvedPath = AntigravityLocator.Find(settings.GeminiCliPath);
                        state.Client = new AntigravityQuotaClient(state.ResolvedPath, 15000);
                    }
                    else
                    {
                        state.ResolvedPath = GeminiWebHelperLocator.Find(settings.GeminiWebHelperPath);
                        state.Client = new GeminiWebQuotaClient(state.ResolvedPath, 45000);
                    }
                }
                providerReads++;
                QuotaSnapshot result_ = await state.Client.ReadQuotaAsync();
                if (isClosing || !IsProviderEnabled(state)) return;
                state.Snapshot = result_;
                if (state.Id == "codex") snapshot = result_;
                state.LastRefreshFailed = networkUnavailable;
                state.LoginRequired = false;
                if (state.Scheduler != null) state.Scheduler.RecordSuccess(result_, DateTimeOffset.UtcNow);
                state.Status = result_.FiveHour == null && result_.Weekly == null
                    ? state.DisplayName + " 未返回可识别的额度窗口。"
                    : state.DisplayName + " 已连接 · 显示剩余额度";
            }
            catch (GeminiLoginRequiredException)
            {
                state.LastRefreshFailed = true;
                state.LoginRequired = true;
                if (state.Scheduler != null) state.Scheduler.RecordFailure(DateTimeOffset.UtcNow);
                state.Status = "Gemini 网页端尚未登录或已过期，请在设置中点击“登录 Gemini 账号…”。";
            }
            catch (Exception)
            {
                state.LastRefreshFailed = true;
                if (state.Scheduler != null) state.Scheduler.RecordFailure(DateTimeOffset.UtcNow);
                if (state.Id == "codex")
                {
                    state.Status = state.ResolvedPath == null
                        ? "未找到可用的 Codex，请在下方选择官方 codex.exe。"
                        : "Codex 读取失败。请检查是否已登录及网络状态，保留上次成功数据。";
                    if (state.Client != null) { state.Client.Dispose(); state.Client = null; rpcClient = null; }
                }
                else if (state.Id == "antigravity")
                {
                    state.Status = state.ResolvedPath == null
                        ? "未找到可用的 Antigravity CLI，请在下方选择 agy.exe。"
                        : "Antigravity 读取失败。请检查 agy 是否已登录及网络状态，保留上次成功数据。";
                    if (state.Client != null) { state.Client.Dispose(); state.Client = null; }
                }
                else
                {
                    state.Status = state.ResolvedPath == null
                        ? "未找到 GeminiWebHelper.exe，请先构建或在下方选择。"
                        : "Gemini 网页端读取失败，保留上次成功数据。";
                    if (state.Client != null) { state.Client.Dispose(); state.Client = null; }
                }
            }
            finally
            {
                state.IsRefreshing = false;
                if (!IsProviderEnabled(state)) ReleaseProviderClient(state);
                UpdateCombinedStatus();
                ScheduleQuotaWake();
                if (!isClosing) { PaintRings(); UpdateDetailText(); RequestPositionUpdate(false); }
            }
        }

        private bool IsProviderEnabled(ProviderState state)
        {
            return state.Id == "codex" ? IsCodexEnabled() : state.Id == "antigravity" ? IsAntigravityEnabled() : IsGeminiEnabled();
        }

        private void ReleaseProviderClient(ProviderState state)
        {
            if (state == null || state.Client == null) return;
            IQuotaProvider client_ = state.Client;
            state.Client = null;
            if (object.ReferenceEquals(rpcClient, client_)) rpcClient = null;
            client_.Dispose();
        }

        private void ReleaseDisabledProviders()
        {
            foreach (ProviderState state_ in new[] { codexState, antigravityState, geminiState })
                if (state_ != null && !IsProviderEnabled(state_) && !state_.IsRefreshing) ReleaseProviderClient(state_);
        }

        private void UpdateCombinedStatus()
        {
            if (isRendering) return;
            List<string> lines_ = new List<string>();
            if (IsCodexEnabled() && codexState != null) lines_.Add(codexState.Status);
            if (IsAntigravityEnabled() && antigravityState != null) lines_.Add(antigravityState.Status);
            if (IsGeminiEnabled() && geminiState != null) lines_.Add(geminiState.Status);
            status = string.Join("\n", lines_.ToArray());
        }

        private void ReleaseTaskbarHost()
        {
            if (taskbarHost == null) return;
            if (hoverPresenter != null) hoverPresenter.Close();
            nativeHoverIndex = -1;
            UpdateClockCadence();
            taskbarHost.Dispose(); taskbarHost = null;
            hostWidth = hostHeight = 0;
            frameSurface = null; frameRow = null; frameBitmap = null; lastClockKey = null;
        }

        private void OnNativeHoverChanged(int index)
        {
            BeginRingHover(index, null);
        }

        private void BeginRingHover(int index, RingControl source)
        {
            if (contextMenuOpen) { nativeHoverIndex = -1; UpdateClockCadence(); if (hoverPresenter != null) hoverPresenter.Close(); return; }
            if(index<0){if(hoverPresenter!=null)hoverPresenter.LeaveRing();nativeHoverIndex=-1;UpdateClockCadence();return;}
            nativeHoverIndex = index;
            UpdateClockCadence();
            if (hoverPresenter == null) return;
            if (index < 0 || index >= activeSlots.Count) { hoverPresenter.Close(); return; }
            RingSlot slot_ = activeSlots[index];
            double scale_ = ConfigureHoverAnchor(index, source);
            System.Drawing.Point cursor_ = Forms.Cursor.Position;
            hoverPresenter.SetColors((Color)ColorConverter.ConvertFromString(slot_.ColorHex),(Color)ColorConverter.ConvertFromString(settings.ResetColor));
            hoverPresenter.ShowAfterDelay(slot_.Key, slot_.ProviderId=="codex"&&!slot_.Title.StartsWith("Codex")?"Codex · "+slot_.Title:slot_.Title, slot_.Quota, slot_.IsStale, cursor_.X, cursor_.Y, scale_);
        }

        private void UpdateClockCadence()
        {
            if (clockTimer == null || isClosing) return;
            TimeSpan interval_ = TimeSpan.FromSeconds(nativeHoverIndex >= 0 || (hoverPresenter!=null && hoverPresenter.Popup.IsOpen) || (details != null && details.IsVisible) ? 1 : saverActive ? 15 : 5);
            if (clockTimer.Interval != interval_) clockTimer.Interval = interval_;
        }

        private double ConfigureHoverAnchor(int index, RingControl source)
        {
            double scale_ = hostScale > 0 ? hostScale : 1;
            Rect ringBounds_ = Rect.Empty;
            if (source != null && source.ActualWidth > 0)
            {
                Point first_ = source.PointToScreen(new Point(0, 0));
                Point last_ = source.PointToScreen(new Point(source.ActualWidth, source.ActualHeight));
                ringBounds_ = new Rect(first_, last_);
                scale_ = ringBounds_.Width / source.ActualWidth;
            }
            else if (taskbarHost != null && taskbarHost.IsAlive && index >= 0 && index < activeSlots.Count)
            {
                NativeRect window_;
                if (NativeMethods.GetWindowRect(taskbarHost.Handle, out window_))
                {
                    int[] groupSizes_ = GetGroupSizes(activeSlots);
                    double groupGap_ = GetEffectiveGroupGap();
                    double x_ = RingLayout.RingLeft(window_.Width / scale_, settings.RingSize, settings.RingGap, groupSizes_, groupGap_, index) * scale_;
                    ringBounds_ = new Rect(window_.Left + x_, window_.Top + (window_.Height - settings.RingSize * scale_) / 2, settings.RingSize * scale_, settings.RingSize * scale_);
                }
            }
            if (ringBounds_.IsEmpty) return scale_;
            Rect barBounds_ = lastTaskbarBounds;
            NativeRect bar_;
            if (barBounds_.IsEmpty && NativeMethods.GetWindowRect(NativeMethods.FindWindow("Shell_TrayWnd", null), out bar_))
                barBounds_ = new Rect(bar_.Left, bar_.Top, bar_.Width, bar_.Height);
            Forms.Screen screen_ = Forms.Screen.FromPoint(new System.Drawing.Point((int)ringBounds_.Left, (int)ringBounds_.Top));
            System.Drawing.Rectangle bounds_ = screen_.Bounds;
            hoverPresenter.SetAnchor(ringBounds_, barBounds_, new Rect(bounds_.Left, bounds_.Top, bounds_.Width, bounds_.Height), scale_);
            return scale_;
        }

        private void UpdateNativeHover()
        {
            if (contextMenuOpen || hoverPresenter == null) return;
            int index_=nativeHoverIndex>=0?nativeHoverIndex:FindSlotIndexByKey(hoverPresenter.CurrentKey);
            if(index_<0||index_>=activeSlots.Count){if(hoverPresenter.Popup.IsOpen)hoverPresenter.Close();UpdateClockCadence();return;}
            RingSlot slot_ = activeSlots[index_];
            ConfigureHoverAnchor(index_, taskbarHost != null && taskbarHost.IsAlive ? null : slot_.Control);
            hoverPresenter.SetColors((Color)ColorConverter.ConvertFromString(slot_.ColorHex),(Color)ColorConverter.ConvertFromString(settings.ResetColor));
            hoverPresenter.Update(slot_.Key, slot_.ProviderId=="codex"&&!slot_.Title.StartsWith("Codex")?"Codex · "+slot_.Title:slot_.Title, slot_.Quota, slot_.IsStale);

        }

        private bool TryAttachToTaskbar(AnchorResult anchor, IntPtr parent)
        {
            if (isRendering || settings.DisplayMode != "Taskbar" || anchor.IsFallback) return false;
            IntPtr parent_ = parent;
            NativeRect bar_;
            if (parent_ == IntPtr.Zero || !NativeMethods.GetWindowRect(parent_, out bar_)) return false;
            double visibleWidth_ = RingLayout.GroupWidth(settings.RingSize, settings.RingGap, GetGroupSizes(activeSlots), GetEffectiveGroupGap()) * anchor.Scale;
            double visibleLeft_ = anchor.Left + (anchor.Width - visibleWidth_) / 2;
            double visibleTop_ = anchor.Top + (anchor.Height - settings.RingSize * anchor.Scale) / 2;
            // Native child windows clip to their parent; only painted rings must fit.
            if (visibleLeft_ < bar_.Left || visibleLeft_ + visibleWidth_ > bar_.Right ||
                visibleTop_ < bar_.Top || visibleTop_ + settings.RingSize * anchor.Scale > bar_.Bottom)
            { attachmentError = "偏移超出任务栏，使用悬浮"; return false; }
            if (DateTime.UtcNow < retryAttachmentAt) return false;
            if (taskbarHost == null)
            {
                taskbarHost = new TaskbarHost { UseNativeTooltips = false };
                taskbarHost.HoverChanged += OnNativeHoverChanged;
                taskbarHost.LeftClick += ShowDetails;
                taskbarHost.RightClick += delegate { OnNativeHoverChanged(-1); UiTheme.ApplyContextMenuTheme(tray.ContextMenuStrip); tray.ContextMenuStrip.Show(Forms.Cursor.Position); };
                TaskbarHost createdHost_ = taskbarHost;
                taskbarHost.Destroyed += delegate
                {
                    if (isClosing || Dispatcher.HasShutdownStarted) return;
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (isClosing || !object.ReferenceEquals(taskbarHost, createdHost_)) return;
                        hostWidth = hostHeight = 0; RequestPositionUpdate(true);
                    }));
                };
            }
            string error_;
            IntPtr oldHandle_ = taskbarHost.Handle;
            int width_ = (int)Math.Round(anchor.Width), height_ = (int)Math.Round(anchor.Height);
            if (!taskbarHost.EnsureParent(parent_, out error_) ||
                !taskbarHost.SetBounds((int)Math.Round(anchor.Left), (int)Math.Round(anchor.Top), width_, height_, out error_))
            {
                attachmentError = error_; retryAttachmentAt = DateTime.UtcNow.AddSeconds(5);
                ReleaseTaskbarHost(); return false;
            }
            bool redraw_ = oldHandle_ != taskbarHost.Handle || hostWidth != width_ || hostHeight != height_ || hostScale != anchor.Scale;
            hostWidth = width_; hostHeight = height_; hostScale = anchor.Scale;
            if (redraw_ && !PaintTaskbarFrame())
            {
                retryAttachmentAt = DateTime.UtcNow.AddSeconds(5); ReleaseTaskbarHost(); return false;
            }
            taskbarHost.SetVisible(true);
            if (needsZOrderRefresh) taskbarHost.RaiseWithinTaskbar();
            attachmentError = null;
            return true;
        }

        private bool PaintTaskbarFrame()
        {
            if (taskbarHost == null || !taskbarHost.IsAlive || hostWidth <= 0 || hostHeight <= 0) return false;
            try
            {
                double widthDip_ = hostWidth / hostScale, heightDip_ = hostHeight / hostScale;
                DateTimeOffset now_ = DateTimeOffset.UtcNow;
                if (frameSurface == null)
                {
                    frameRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    frameSurface = new Border { Child = frameRow };
                }
                while (frameRow.Children.Count > activeSlots.Count) frameRow.Children.RemoveAt(frameRow.Children.Count - 1);
                while (frameRow.Children.Count < activeSlots.Count) frameRow.Children.Add(new RingControl());
                frameSurface.Width = widthDip_; frameSurface.Height = heightDip_;
                int[] groupSizes_ = GetGroupSizes(activeSlots);
                double groupGap_ = GetEffectiveGroupGap();
                string[] tooltipTexts_ = new string[activeSlots.Count];
                int[] tooltipLefts_ = new int[activeSlots.Count];
                bool[] tooltipVisibles_ = new bool[activeSlots.Count];
                for (int i_ = 0; i_ < activeSlots.Count; i_++)
                {
                    RingSlot slot_ = activeSlots[i_];
                    double rightMargin_ = 0;
                    if (i_ < activeSlots.Count - 1)
                        rightMargin_ = activeSlots[i_].ProviderId != activeSlots[i_ + 1].ProviderId ? groupGap_ : settings.RingGap;
                    RingControl ring_ = (RingControl)frameRow.Children[i_];
                    ring_.Label = slot_.Label; ring_.Quota = slot_.Quota; ring_.IsStale = slot_.IsStale;
                    ring_.Margin = new Thickness(0, 0, rightMargin_, 0);
                    ApplyRingAppearance(ring_, slot_.ColorHex);
                    ring_.NowUtc = now_;
                    tooltipTexts_[i_] = QuotaDisplayFormatter.FormatHover(slot_.Title, slot_.Quota, slot_.IsStale);
                    tooltipLefts_[i_] = (int)Math.Round(RingLayout.RingLeft(widthDip_, settings.RingSize, settings.RingGap, groupSizes_, groupGap_, i_) * hostScale);
                    tooltipVisibles_[i_] = true;
                }
                frameSurface.Measure(new Size(widthDip_, heightDip_)); frameSurface.Arrange(new Rect(0, 0, widthDip_, heightDip_)); frameSurface.UpdateLayout();
                if (frameBitmap == null || frameBitmap.PixelWidth != hostWidth || frameBitmap.PixelHeight != hostHeight || frameScale != hostScale)
                {
                    frameBitmap = new RenderTargetBitmap(hostWidth, hostHeight, 96 * hostScale, 96 * hostScale, PixelFormats.Pbgra32);
                    frameScale = hostScale;
                }
                frameBitmap.Clear();
                frameBitmap.Render(frameSurface);
                string error_;
                if (!taskbarHost.Render(frameBitmap, out error_)) { attachmentError = error_; hostWidth = 0; RequestPositionUpdate(false); return false; }
                int ringSize_ = (int)Math.Round(settings.RingSize * hostScale);
                taskbarHost.SetTooltipSlots(tooltipTexts_, tooltipLefts_, (hostHeight - ringSize_) / 2, ringSize_, tooltipVisibles_);
                lastClockKey = GetClockKey(now_);
                renderedFrames++;
                return true;
            }
            catch (Exception exception_) { attachmentError = exception_.Message; hostWidth = 0; RequestPositionUpdate(false); return false; }
        }

        private async Task RepositionAsync()
        {
            if (isClosing) return;
            if (isLocating) { pendingPosition = true; return; }
            if (settings.PositionMode == "Tray") { overlay.Hide(); ReleaseTaskbarHost(); anchorStatus = "仅托盘显示"; if (recoveryTimer != null) recoveryTimer.Interval = TimeSpan.FromSeconds(2); return; }
            isLocating = true;
            double width_ = overlay.Width;
            string mode_ = settings.PositionMode;
            double offsetX_ = settings.OffsetX, offsetY_ = settings.OffsetY;
            double ringSize_ = settings.RingSize;
            double ringGap_ = settings.RingGap;
            int ringCount_ = Math.Max(1, activeSlots.Count);
            bool hideFullscreen_ = settings.HideFullscreen;
            try
            {
                positionChecks++;
                AnchorResult anchor_ = await Task.Run(() => TaskbarAnchor.Locate(width_, 36, ringSize_, mode_, offsetX_, offsetY_, hideFullscreen_, ringGap_, ringCount_));
                if (isClosing || settings.PositionMode == "Tray") return;
                ApplyAnchor(anchor_, NativeMethods.FindWindow("Shell_TrayWnd", null));
                if (recoveryTimer != null)
                    recoveryTimer.Interval = TimeSpan.FromMilliseconds(anchor_.IsReliable && !anchor_.IsHidden && taskbarHost != null && taskbarHost.IsAlive ? (saverActive ? 5000 : 2000) : 500);
            }
            catch { anchorStatus = "正在重试定位，保留原位置"; if (recoveryTimer != null) recoveryTimer.Interval = TimeSpan.FromMilliseconds(500); }
            finally { isLocating = false; if (pendingPosition) { pendingPosition = false; RequestPositionUpdate(false); } }
        }

        private void ApplyAnchor(AnchorResult anchor, IntPtr taskbarParent)
        {
            anchorStatus = anchor.Description;
            if (!anchor.IsReliable) return;
            NativeRect barBounds_;
            if (taskbarParent != IntPtr.Zero && NativeMethods.GetWindowRect(taskbarParent, out barBounds_))
            {
                lastTaskbarBounds = new Rect(barBounds_.Left, barBounds_.Top, barBounds_.Width, barBounds_.Height);
                SampleAndApplyTaskbarPalette(barBounds_, anchor, false);
            }
            if (anchor.IsHidden)
            {
                if (overlay.IsVisible) overlay.Hide();
                if (taskbarHost != null) taskbarHost.SetVisible(false);
                return;
            }
            if (TryAttachToTaskbar(anchor, taskbarParent))
            {
                if (overlay.IsVisible) overlay.Hide();
                anchorStatus += " · 已附着任务栏";
            }
            else
            {
                ReleaseTaskbarHost();
                bool wasHidden_ = !overlay.IsVisible;
                if (wasHidden_) overlay.Show();
                NativeMethods.SetPhysicalBounds(new WindowInteropHelper(overlay).Handle, (int)Math.Round(anchor.Left), (int)Math.Round(anchor.Top), (int)Math.Round(anchor.Width), (int)Math.Round(anchor.Height), wasHidden_ || needsZOrderRefresh);
                anchorStatus += " · 悬浮" + (settings.DisplayMode == "Taskbar" && !anchor.IsFallback && !string.IsNullOrEmpty(attachmentError) ? "（" + attachmentError + "）" : "");
            }
            anchorStatus += "\nX / Y 偏移 " + settings.OffsetX.ToString("0.#", CultureInfo.InvariantCulture) + " / " + settings.OffsetY.ToString("0.#", CultureInfo.InvariantCulture) + " DIP" + (anchor.IsXClamped || anchor.IsYClamped ? "（已到可见屏幕边界）" : "");
            needsZOrderRefresh = false;
        }

        private void SampleAndApplyTaskbarPalette(NativeRect barBounds, AnchorResult anchor, bool force)
        {
            if (!settings.FollowTaskbarColor)
            {
                candidateTaskbarRgb = null;
                if (force) UiTheme.ApplyAdaptiveTaskbar(null, false);
                UpdateTaskbarSampleLabel();
                return;
            }
            DateTime now_ = DateTime.UtcNow;
            double minInterval_ = candidateTaskbarRgb.HasValue ? 0.15 : 5.0;
            if (!force && (now_ - lastTaskbarSampleAt).TotalSeconds < minInterval_) return;
            lastTaskbarSampleAt = now_;
            paletteSamples++;
            NativeRect exclude_ = new NativeRect();
            if (anchor != null && anchor.IsReliable && !anchor.IsHidden && !anchor.IsFallback)
            {
                exclude_.Left = (int)Math.Round(anchor.Left);
                exclude_.Top = (int)Math.Round(anchor.Top);
                exclude_.Right = (int)Math.Round(anchor.Left + anchor.Width);
                exclude_.Bottom = (int)Math.Round(anchor.Top + anchor.Height);
            }
            Color? sampled_ = AdaptivePalette.SampleTaskbarRgb(barBounds, exclude_);
            if (!sampled_.HasValue)
            {
                candidateTaskbarRgb = null;
                if (force) UiTheme.ApplyAdaptiveTaskbar(appliedTaskbarRgb, true);
                UpdateTaskbarSampleLabel();
                return;
            }
            Color rgb_ = sampled_.Value;
            if (!force && lastTaskbarRgb.HasValue && lastTaskbarRgb.Value == rgb_ && !candidateTaskbarRgb.HasValue)
                return;
            lastTaskbarRgb = rgb_;
            if (!force && appliedTaskbarRgb.HasValue)
            {
                Color prev_ = appliedTaskbarRgb.Value;
                int maxDiff_ = Math.Max(Math.Abs(rgb_.R - prev_.R), Math.Max(Math.Abs(rgb_.G - prev_.G), Math.Abs(rgb_.B - prev_.B)));
                if (maxDiff_ <= 2)
                {
                    candidateTaskbarRgb = null;
                    UpdateTaskbarSampleLabel();
                    return;
                }
            }
            bool currentLight_ = UiTheme.IsAdaptiveLight;
            bool nextLight_ = (candidateTaskbarRgb.HasValue && candidateTaskbarRgb.Value == rgb_)
                ? candidateTaskbarLight
                : AdaptivePalette.IsLight(rgb_, currentLight_);
            if (!force && appliedTaskbarRgb.HasValue && nextLight_ != currentLight_ && (!candidateTaskbarRgb.HasValue || candidateTaskbarLight != nextLight_))
            {
                candidateTaskbarRgb = rgb_;
                candidateTaskbarLight = nextLight_;
                return;
            }
            candidateTaskbarRgb = null;
            appliedTaskbarRgb = rgb_;
            UiTheme.ApplyAdaptiveTaskbar(rgb_, true);
            UpdateTaskbarSampleLabel();
        }

        private void UpdateTaskbarSampleLabel()
        {
            if (taskbarSampleStatusText == null) return;
            if (!settings.FollowTaskbarColor)
            {
                taskbarSampleStatusText.Text = "自适应背景已关闭（使用设置主题颜色）";
                return;
            }
            string raw_ = lastTaskbarRgb.HasValue
                ? string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", lastTaskbarRgb.Value.R, lastTaskbarRgb.Value.G, lastTaskbarRgb.Value.B)
                : "等待采样";
            string card_ = "默认";
            if (Application.Current != null)
            {
                SolidColorBrush brush_ = Application.Current.Resources["QuotaTooltipSurface"] as SolidColorBrush;
                if (brush_ != null)
                    card_ = string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", brush_.Color.R, brush_.Color.G, brush_.Color.B);
            }
            taskbarSampleStatusText.Text = "任务栏 " + raw_ + " · 卡片 " + card_ + " · " + (UiTheme.IsAdaptiveLight ? "浅色" : "深色");
        }

        private void ShowDetails()
        {
            EnsureProviderStates();
            OnNativeHoverChanged(-1);
            if (details != null) { details.Show(); details.Activate(); UpdateDetailText(); UpdateClockCadence(); return; }
            UiTheme.Apply(settings.ThemeMode); isLight = UiTheme.IsLight;
            double availableWidth_ = Math.Max(280, SystemParameters.WorkArea.Width - 32);
            double availableHeight_ = Math.Max(160, SystemParameters.WorkArea.Height - 60);
            details = new Window { Title = "CodexQuota v0.9.1 · 额度与设置", Width = Math.Min(820, availableWidth_), Height = Math.Min(740, availableHeight_),
                MinWidth = Math.Min(390, availableWidth_), MaxWidth = availableWidth_, MinHeight = Math.Min(420, availableHeight_), MaxHeight = availableHeight_,
                ResizeMode = ResizeMode.CanResize, WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ShowInTaskbar = false, ShowActivated = !isRendering, Opacity = isRendering ? 0 : 1, Topmost = true, Background = new SolidColorBrush(isLight ? Color.FromRgb(246, 246, 246) : Color.FromRgb(35, 35, 35)),
                Foreground = isLight ? Brushes.Black : Brushes.Gainsboro, FontFamily = new FontFamily("Segoe UI, Microsoft YaHei"), FontSize = 13 };
            using (Stream iconStream_ = Assembly.GetExecutingAssembly().GetManifestResourceStream("CodexQuota.AppIcon"))
                details.Icon = BitmapFrame.Create(iconStream_, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            UiTheme.ApplyWindow(details);
            Grid root_ = new Grid { Name = "DetailsLayout", Margin = new Thickness(20) };
            root_.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root_.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid columns_ = new Grid { Name = "DetailsColumns" };
            root_.Children.Add(columns_);
            StackPanel quotaPanel_ = new StackPanel { Margin = new Thickness(0, 0, 12, 12) };
            quotaPanel_.Children.Add(new TextBlock { Text = "额度概览", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
            providerOverviewPanel = new StackPanel();
            quotaPanel_.Children.Add(providerOverviewPanel);
            accountText = new TextBlock { Visibility = Visibility.Collapsed };
            fiveHourText = new TextBlock { Visibility = Visibility.Collapsed };
            weeklyText = new TextBlock { Visibility = Visibility.Collapsed };
            updateText = new TextBlock { Visibility = Visibility.Collapsed };
            stateText = new TextBlock { Visibility = Visibility.Collapsed };
            anchorText = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), LineHeight = 16 };
            anchorText.SetResourceReference(TextBlock.ForegroundProperty, "QuotaTooltipSecondary");
            quotaPanel_.Children.Add(anchorText);
            StackPanel logPanel_ = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            tokenUsageLogText = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
            tokenUsageLogText.SetResourceReference(TextBlock.ForegroundProperty, "QuotaTooltipSecondary");
            var zones_ = TimeZoneInfo.GetSystemTimeZones();
            var names_ = new string[zones_.Count];
            int selectedZone_ = 0;
            for (int i_ = 0; i_ < zones_.Count; i_++)
            {
                names_[i_] = zones_[i_].DisplayName;
                if (zones_[i_].Id == TokenZone.Id) selectedZone_ = i_;
            }
            ComboBox zoneChoice_ = AddChoice(logPanel_, "Token 统计时区（每日 00:00 分界）", names_, selectedZone_);
            zoneChoice_.Name = "TokenTimeZone";
            zoneChoice_.MaxDropDownHeight = 300;
            Button applyZone_ = MakeButton("应用时区并重算本机记录");
            applyZone_.IsEnabled = false;
            zoneChoice_.SelectionChanged += delegate {
                applyZone_.IsEnabled = zoneChoice_.SelectedIndex >= 0 && zones_[zoneChoice_.SelectedIndex].Id != TokenZone.Id;
            };
            applyZone_.Click += delegate {
                tokenZone = zones_[zoneChoice_.SelectedIndex];
                settings.TokenTimeZoneId = tokenZone.Id;
                SaveSettings();
                applyZone_.IsEnabled = false;
                tokenStore = null;
                tokenUsageSnapshot = null;
                tokenMaintenanceDay = tokenReconciliationDay = DateTime.MinValue;
                tokenTodayAttempt = DateTimeOffset.MinValue;
                if (hoverPresenter != null) hoverPresenter.SetUsage(null);
                tokenUsageLogText.Text = "按新时区核对本机日志中…";
                UpdateTokenUsage(true);
            };
            logPanel_.Children.Add(applyZone_);
            AddText(logPanel_, "仅影响 Token 统计。切换时按现有日志重算，已删除的日志无法重建。", 11);
            logPanel_.Children.Add(tokenUsageLogText);
            Button refreshLog_ = MakeButton("核对本机 Token 日志");
            refreshLog_.Margin = new Thickness(0, 6, 0, 0);
            refreshLog_.Click += delegate { UpdateTokenUsage(true); };
            logPanel_.Children.Add(refreshLog_);
            Expander logExpander_ = new Expander { Header = "日志与 Token 统计", Content = logPanel_, Margin = new Thickness(0, 10, 0, 0) };
            logExpander_.Expanded += delegate { UpdateTokenUsageLog(); UpdateTokenUsage(false); };
            quotaPanel_.Children.Add(logExpander_);
            UpdateTokenUsageLog();
            quotaPanel_.Children.Add(new Separator { Margin = new Thickness(0, 12, 0, 10) });
            AddVerticalAdjustment(quotaPanel_);
            AddHorizontalAdjustment(quotaPanel_);
            ScrollViewer quotaScroll_ = new ScrollViewer { Name = "QuotaScroll", Content = quotaPanel_, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            StackPanel panel_ = new StackPanel { Margin = new Thickness(0, 0, 12, 12) };
            panel_.Children.Add(new TextBlock { Text = "显示与设置", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
            ScrollViewer settingsScroll_ = new ScrollViewer { Name = "SettingsScroll", Content = panel_, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            columns_.Children.Add(quotaScroll_); columns_.Children.Add(settingsScroll_);
            Action<bool> arrangeColumns_ = delegate(bool narrow_)
            {
                columns_.ColumnDefinitions.Clear(); columns_.RowDefinitions.Clear();
                if (narrow_)
                {
                    columns_.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    columns_.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                    columns_.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.3, GridUnitType.Star) });
                    Grid.SetColumn(quotaScroll_, 0); Grid.SetRow(quotaScroll_, 0);
                    Grid.SetColumn(settingsScroll_, 0); Grid.SetRow(settingsScroll_, 1);
                    quotaScroll_.Margin = new Thickness(0, 0, 0, 12); settingsScroll_.Margin = new Thickness(0);
                }
                else
                {
                    columns_.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
                    columns_.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    columns_.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                    Grid.SetColumn(quotaScroll_, 0); Grid.SetRow(quotaScroll_, 0);
                    Grid.SetColumn(settingsScroll_, 1); Grid.SetRow(settingsScroll_, 0);
                    quotaScroll_.Margin = new Thickness(0, 0, 16, 0); settingsScroll_.Margin = new Thickness(0);
                }
            };
            bool narrowLayout_ = details.Width < 700;
            arrangeColumns_(narrowLayout_);
            details.SizeChanged += delegate
            {
                bool nextNarrow_ = details.ActualWidth < 700;
                if (nextNarrow_ != narrowLayout_) { narrowLayout_ = nextNarrow_; arrangeColumns_(narrowLayout_); }
            };

            AddText(panel_, "显示数据源与各自五小时圆环", 12);
            CheckBox showCodex_ = new CheckBox { Name = "ShowCodexCheck", Content = "Codex", IsChecked = settings.ShowCodex, Margin = new Thickness(0, 6, 0, 2) };
            CheckBox showAgy_ = new CheckBox { Name = "ShowAntigravityCheck", Content = "Antigravity (agy)", IsChecked = settings.ShowAntigravity, Margin = new Thickness(0, 6, 0, 2) };
            CheckBox showGemini_ = new CheckBox { Name = "ShowGeminiCheck", Content = "Gemini (网页版)", IsChecked = settings.ShowGemini, Margin = new Thickness(0, 6, 0, 2) };
            RoutedEventHandler providerToggleChanged_ = async delegate
            {
                if (showCodex_.IsChecked != true && showAgy_.IsChecked != true && showGemini_.IsChecked != true)
                    showCodex_.IsChecked = true;
                settings.ShowCodex = showCodex_.IsChecked == true;
                settings.ShowAntigravity = showAgy_.IsChecked == true;
                settings.ShowGemini = showGemini_.IsChecked == true;
                settings.Normalize();
                ReleaseDisabledProviders();
                ScheduleQuotaWake();
                SaveSettings();
                PaintRings();
                await RepositionAsync();
                UpdateDetailText();
                await RefreshDueProvidersAsync();
            };
            showCodex_.Click += providerToggleChanged_;
            showAgy_.Click += providerToggleChanged_;
            showGemini_.Click += providerToggleChanged_;

            panel_.Children.Add(showCodex_);
            ComboBox fiveMode_ = AddChoice(panel_, "Codex 五小时圆环", new[] { "自动（按接口返回）", "始终显示", "隐藏" }, settings.CodexFiveHourMode == "Show" ? 1 : settings.CodexFiveHourMode == "Hide" ? 2 : 0);
            fiveMode_.SelectionChanged += async delegate { settings.CodexFiveHourMode = new[] { "Auto", "Show", "Hide" }[fiveMode_.SelectedIndex]; settings.FiveHourMode = settings.CodexFiveHourMode; SaveSettings(); PaintRings(); await RepositionAsync(); };

            panel_.Children.Add(showAgy_);
            ComboBox agyFiveMode_ = AddChoice(panel_, "Antigravity 五小时圆环", new[] { "自动（按接口返回）", "始终显示", "隐藏" }, settings.AntigravityFiveHourMode == "Show" ? 1 : settings.AntigravityFiveHourMode == "Hide" ? 2 : 0);
            agyFiveMode_.SelectionChanged += async delegate { settings.AntigravityFiveHourMode = new[] { "Auto", "Show", "Hide" }[agyFiveMode_.SelectedIndex]; SaveSettings(); PaintRings(); await RepositionAsync(); };

            panel_.Children.Add(showGemini_);
            ComboBox geminiFiveMode_ = AddChoice(panel_, "Gemini 五小时圆环", new[] { "自动（按接口返回）", "始终显示", "隐藏" }, settings.GeminiFiveHourMode == "Show" ? 1 : settings.GeminiFiveHourMode == "Hide" ? 2 : 0);
            geminiFiveMode_.SelectionChanged += async delegate { settings.GeminiFiveHourMode = new[] { "Auto", "Show", "Hide" }[geminiFiveMode_.SelectedIndex]; SaveSettings(); PaintRings(); await RepositionAsync(); };
            ComboBox theme_ = AddChoice(panel_, "设置界面主题", new[] { "跟随系统应用主题", "浅色", "深色" }, settings.ThemeMode == "Light" ? 1 : settings.ThemeMode == "Dark" ? 2 : 0);
            theme_.SelectionChanged += delegate { settings.ThemeMode = new[] { "System", "Light", "Dark" }[theme_.SelectedIndex]; UiTheme.Apply(settings.ThemeMode); isLight = UiTheme.IsLight; SaveSettings(); if (hoverDesign != null) hoverDesign.RefreshPreview(); };
            AddStartupControl(panel_);
            hoverDesign = new HoverDesignControls(settings, delegate { SaveSettings(); ApplyHoverDesign(); });
            panel_.Children.Add(hoverDesign);

            StackPanel appearance_ = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            Expander appearanceExpander_ = new Expander { Header = "圆环外观", IsExpanded = true, Content = appearance_, Margin = new Thickness(0, 10, 0, 4) };
            panel_.Children.Add(appearanceExpander_);
            double[] sizes_ = { 16, 18, 20, 22, 24, 28 };
            int selectedSize_ = Array.IndexOf(sizes_, settings.RingSize);
            ComboBox size_ = AddChoice(appearance_, "圆环直径", new[] { "16 DIP", "18 DIP", "20 DIP（默认）", "22 DIP", "24 DIP", "28 DIP（旧版大小）" }, selectedSize_ < 0 ? 2 : selectedSize_);
            size_.SelectionChanged += delegate { settings.RingSize = sizes_[size_.SelectedIndex]; SaveSettings(); PaintRings(); RequestPositionUpdate(false); };
            AddText(appearance_, "同组圆环间距（DIP，0–40）", 12);
            DockPanel gapRow_ = new DockPanel { Margin = new Thickness(0, 4, 0, 6) };
            TextBox gapInput_ = new TextBox { Name = "RingGapInput", Text = settings.RingGap.ToString("0.#", CultureInfo.InvariantCulture), Width = 54, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            DockPanel.SetDock(gapInput_, Dock.Left); gapRow_.Children.Add(gapInput_);
            Slider gap_ = new Slider { Name = "RingGapSlider", Minimum = 0, Maximum = 40, Value = settings.RingGap, TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
            gapRow_.Children.Add(gap_); appearance_.Children.Add(gapRow_);
            bool changingGap_ = false;
            Action<double> changeGap_ = delegate(double value_)
            {
                if (changingGap_) return;
                changingGap_ = true;
                settings.RingGap = Math.Max(0, Math.Min(40, value_));
                gap_.Value = settings.RingGap;
                changingGap_ = false;
                SaveSettings(); PaintRings(); RequestPositionUpdate(false);
            };
            gap_.ValueChanged += delegate
            {
                if (changingGap_) return;
                changeGap_(gap_.Value);
                gapInput_.Text = settings.RingGap.ToString("0.#", CultureInfo.InvariantCulture);
            };
            gapInput_.TextChanged += delegate
            {
                double value_;
                if (!changingGap_ && double.TryParse(gapInput_.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value_) && !double.IsNaN(value_) && !double.IsInfinity(value_) && value_ >= 0 && value_ <= 40) changeGap_(value_);
            };
            gapInput_.LostKeyboardFocus += delegate { gapInput_.Text = settings.RingGap.ToString("0.#", CultureInfo.InvariantCulture); };

            AddText(appearance_, "软件组间间距（同时显示时，DIP，0–40）", 12);
            DockPanel groupGapRow_ = new DockPanel { Margin = new Thickness(0, 4, 0, 6) };
            TextBox groupGapInput_ = new TextBox { Name = "ProviderGroupGapInput", Text = settings.ProviderGroupGap.ToString("0.#", CultureInfo.InvariantCulture), Width = 54, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            DockPanel.SetDock(groupGapInput_, Dock.Left); groupGapRow_.Children.Add(groupGapInput_);
            Slider groupGapSlider_ = new Slider { Name = "ProviderGroupGapSlider", Minimum = 0, Maximum = 40, Value = settings.ProviderGroupGap, TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
            groupGapRow_.Children.Add(groupGapSlider_); appearance_.Children.Add(groupGapRow_);
            bool changingGroupGap_ = false;
            Action<double> changeGroupGap_ = delegate(double value_)
            {
                if (changingGroupGap_) return;
                changingGroupGap_ = true;
                settings.ProviderGroupGap = Math.Max(0, Math.Min(40, value_));
                groupGapSlider_.Value = settings.ProviderGroupGap;
                changingGroupGap_ = false;
                SaveSettings(); PaintRings(); RequestPositionUpdate(false);
            };
            groupGapSlider_.ValueChanged += delegate
            {
                if (changingGroupGap_) return;
                changeGroupGap_(groupGapSlider_.Value);
                groupGapInput_.Text = settings.ProviderGroupGap.ToString("0.#", CultureInfo.InvariantCulture);
            };
            groupGapInput_.TextChanged += delegate
            {
                double value_;
                if (!changingGroupGap_ && double.TryParse(groupGapInput_.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value_) && !double.IsNaN(value_) && !double.IsInfinity(value_) && value_ >= 0 && value_ <= 40) changeGroupGap_(value_);
            };
            groupGapInput_.LostKeyboardFocus += delegate { groupGapInput_.Text = settings.ProviderGroupGap.ToString("0.#", CultureInfo.InvariantCulture); };

            ComboBox center_ = AddChoice(appearance_, "圆环中心", new[] { "时间窗口标签：5h / 周", "额度剩余百分比数字", "重置时间剩余百分比数字", "不显示文字" }, settings.CenterDisplay == "Percent" ? 1 : settings.CenterDisplay == "ResetPercent" ? 2 : settings.CenterDisplay == "None" ? 3 : 0);
            center_.SelectionChanged += delegate { settings.CenterDisplay = new[] { "Label", "Percent", "ResetPercent", "None" }[center_.SelectedIndex]; SaveSettings(); PaintRings(); };
            CheckBox resetRing_ = new CheckBox { Content = "显示重置时间细环", IsChecked = settings.ShowResetRing, Margin = new Thickness(0, 6, 0, 4) };
            resetRing_.Click += delegate { settings.ShowResetRing = resetRing_.IsChecked == true; SaveSettings(); PaintRings(); };
            appearance_.Children.Add(resetRing_);
            ComboBox resetPlacement_ = AddChoice(appearance_, "重置时间细环位置", new[] { "外侧", "内侧" }, settings.ResetRingPlacement == "Inner" ? 1 : 0);
            resetPlacement_.SelectionChanged += delegate { settings.ResetRingPlacement = resetPlacement_.SelectedIndex == 1 ? "Inner" : "Outer"; SaveSettings(); PaintRings(); };
            AddColorPicker(appearance_, "Codex 五小时弧段", () => settings.FiveHourColor, value_ => settings.FiveHourColor = value_);
            AddColorPicker(appearance_, "Codex 周额度弧段", () => settings.WeeklyColor, value_ => settings.WeeklyColor = value_);
            AddColorPicker(appearance_, "Antigravity 五小时弧段", () => settings.AntigravityFiveHourColor, value_ => settings.AntigravityFiveHourColor = value_);
            AddColorPicker(appearance_, "Antigravity 周额度弧段", () => settings.AntigravityWeeklyColor, value_ => settings.AntigravityWeeklyColor = value_);
            AddColorPicker(appearance_, "Gemini 五小时弧段", () => settings.GeminiFiveHourColor, value_ => settings.GeminiFiveHourColor = value_);
            AddColorPicker(appearance_, "Gemini 周额度弧段", () => settings.GeminiWeeklyColor, value_ => settings.GeminiWeeklyColor = value_);
            AddColorPicker(appearance_, "重置时间细环", () => settings.ResetColor, value_ => settings.ResetColor = value_);
            AddColorPicker(appearance_, "空环轨道", () => settings.TrackColor, value_ => settings.TrackColor = value_);
            TextBlock opacityText_ = AddText(appearance_, "空环不透明度：" + Math.Round(settings.TrackOpacity * 100) + "%", 12);
            Slider opacity_ = new Slider { Minimum = 0, Maximum = 100, Value = settings.TrackOpacity * 100, TickFrequency = 5, IsSnapToTickEnabled = true, Margin = new Thickness(0, 6, 0, 6) };
            opacity_.ValueChanged += delegate { settings.TrackOpacity = opacity_.Value / 100; opacityText_.Text = "空环不透明度：" + Math.Round(opacity_.Value) + "%"; PaintRings(); };
            opacity_.LostMouseCapture += delegate { SaveSettings(); };
            opacity_.PreviewKeyUp += delegate { SaveSettings(); };
            appearance_.Children.Add(opacity_);
            Border previewSurface_ = new Border { Background = new SolidColorBrush(Color.FromRgb(36, 36, 36)), Padding = new Thickness(10), CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 2, 0, 4) };
            previewSurface_.SetResourceReference(Border.BackgroundProperty, "QuotaPreview");
            previewRingsPanel = new StackPanel { Orientation = Orientation.Horizontal };
            fiveHourPreview = new RingControl { Label = "5h" };
            weeklyPreview = new RingControl { Label = "周" };
            antigravityFiveHourPreview = new RingControl { Label = "5h" };
            antigravityWeeklyPreview = new RingControl { Label = "周" };
            geminiFiveHourPreview = new RingControl { Label = "5h" };
            geminiWeeklyPreview = new RingControl { Label = "周" };
            previewRingsPanel.Children.Add(fiveHourPreview);
            previewRingsPanel.Children.Add(weeklyPreview);
            previewRingsPanel.Children.Add(antigravityFiveHourPreview);
            previewRingsPanel.Children.Add(antigravityWeeklyPreview);
            previewRingsPanel.Children.Add(geminiFiveHourPreview);
            previewRingsPanel.Children.Add(geminiWeeklyPreview);
            previewSurface_.Child = previewRingsPanel;
            appearance_.Children.Add(previewSurface_);
            AddText(appearance_, "粗环为额度剩余，细环为时间剩余；悬停查看详情。", 11);

            StackPanel connection_ = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            panel_.Children.Add(new Expander { Header = "位置、任务栏附着与连接", IsExpanded = false, Content = connection_, Margin = new Thickness(0, 10, 0, 4) });
            ComboBox integration_ = AddChoice(connection_, "任务栏显示方式", new[] { "任务栏附着（推荐）", "独立悬浮（兼容）" }, settings.DisplayMode == "Floating" ? 1 : 0);
            integration_.SelectionChanged += delegate { settings.DisplayMode = integration_.SelectedIndex == 1 ? "Floating" : "Taskbar"; retryAttachmentAt = DateTime.MinValue; SaveSettings(); RequestPositionUpdate(true); };
            AddText(connection_, "附着模式随任务栏显示。偏移超出任务栏或附着失败时自动使用悬浮。", 11);
            ComboBox position_ = AddChoice(connection_, "显示位置", new[] { "开始按钮左侧（不足时移至上方）", "通知区域左侧（托盘旁）", "任务栏上方", "仅系统托盘" }, settings.PositionMode == "TrayLeft" ? 1 : settings.PositionMode == "Above" ? 2 : settings.PositionMode == "Tray" ? 3 : 0);
            position_.SelectionChanged += async delegate { settings.PositionMode = new[] { "StartLeft", "TrayLeft", "Above", "Tray" }[position_.SelectedIndex]; SaveSettings(); await RepositionAsync(); };
            CheckBox followTaskbarColor_ = new CheckBox { Content = "悬停卡片背景跟随任务栏颜色（自适应）", IsChecked = settings.FollowTaskbarColor, Margin = new Thickness(0, 6, 0, 4) };
            followTaskbarColor_.Click += delegate
            {
                settings.FollowTaskbarColor = followTaskbarColor_.IsChecked == true;
                SaveSettings();
                NativeRect bar_;
                IntPtr trayHwnd_ = NativeMethods.FindWindow("Shell_TrayWnd", null);
                if (trayHwnd_ != IntPtr.Zero && NativeMethods.GetWindowRect(trayHwnd_, out bar_))
                    SampleAndApplyTaskbarPalette(bar_, null, true);
                else
                    UiTheme.ApplyAdaptiveTaskbar(null, settings.FollowTaskbarColor);
                UpdateTaskbarSampleLabel();
                ApplyHoverDesign();
            };
            connection_.Children.Add(followTaskbarColor_);
            taskbarSampleStatusText = AddText(connection_, "", 11);
            UpdateTaskbarSampleLabel();
            int[] intervals_ = { 30, 60, 120, 300 };
            int selected_ = Array.IndexOf(intervals_, settings.RefreshSeconds);
            ComboBox interval_ = AddChoice(connection_, "刷新间隔", new[] { "30 秒", "60 秒", "120 秒", "300 秒" }, selected_ < 0 ? 1 : selected_);
            interval_.SelectionChanged += delegate { settings.RefreshSeconds = intervals_[interval_.SelectedIndex]; ConfigureQuotaPolling(); SaveSettings(); };
            CheckBox adaptive_ = new CheckBox { Content = "自适应额度查询（无变化时降低频率）", IsChecked = settings.AdaptivePolling, Margin = new Thickness(0, 6, 0, 4) };
            adaptive_.Click += delegate { settings.AdaptivePolling = adaptive_.IsChecked == true; ConfigureQuotaPolling(); SaveSettings(); };
            connection_.Children.Add(adaptive_);
            ComboBox power_ = AddChoice(connection_, "性能策略", new[] { "自动（接电性能 / 电池节能）", "性能", "均衡", "节能" }, settings.PowerMode == "Performance" ? 1 : settings.PowerMode == "Balanced" ? 2 : settings.PowerMode == "Saver" ? 3 : 0);
            power_.Name = "PowerModeChoice";
            power_.SelectionChanged += delegate { settings.PowerMode = new[] { "Auto", "Performance", "Balanced", "Saver" }[power_.SelectedIndex]; ApplyPowerPolicy(); SaveSettings(); RequestPositionUpdate(false); };
            powerStatusText = AddText(connection_, PowerStatusLabel(), 11);
            CheckBox geminiAuto_ = new CheckBox { Name = "GeminiBackgroundPollingCheck", Content = "允许 Gemini 网页后台定时读取（非官方接口）", IsChecked = settings.GeminiBackgroundPolling, Margin = new Thickness(0, 6, 0, 4) };
            geminiAuto_.Click += delegate { settings.GeminiBackgroundPolling = geminiAuto_.IsChecked == true; SaveSettings(); ScheduleQuotaWake(); };
            connection_.Children.Add(geminiAuto_);
            AddText(connection_, "默认静默读取 Gemini；无变化时自动延长间隔。登录失效暂停自动读取；可关闭后台读取。", 11);
            AddGeminiIntervalChoice(connection_, "Gemini 性能模式间隔", new[] { 5, 10, 15, 30, 60 }, settings.GeminiPerformanceMinutes, delegate(int minutes_) { settings.GeminiPerformanceMinutes = minutes_; });
            AddGeminiIntervalChoice(connection_, "Gemini 均衡模式间隔", new[] { 5, 10, 15, 30, 60 }, settings.GeminiBalancedMinutes, delegate(int minutes_) { settings.GeminiBalancedMinutes = minutes_; });
            AddGeminiIntervalChoice(connection_, "Gemini 节能模式间隔", new[] { 10, 15, 30, 60 }, settings.GeminiSaverMinutes, delegate(int minutes_) { settings.GeminiSaverMinutes = minutes_; });
            CheckBox fullscreen_ = new CheckBox { Content = "真正全屏应用时隐藏圆环", IsChecked = settings.HideFullscreen, Margin = new Thickness(0, 4, 0, 4) };
            fullscreen_.Click += delegate { settings.HideFullscreen = fullscreen_.IsChecked == true; SaveSettings(); RequestPositionUpdate(true); };
            connection_.Children.Add(fullscreen_);
            AddText(connection_, "X / Y 在左侧额度栏即时微调。X 向右为正，Y 向下为正。", 11);

            Button codexPath_ = MakeButton("选择官方 codex.exe…"); codexPath_.Margin = new Thickness(0, 12, 0, 0);
            codexPath_.Click += async delegate
            {
                OpenFileDialog picker_ = new OpenFileDialog { Filter = "Codex 可执行文件 (*.exe)|*.exe", Title = "选择官方 Codex CLI", CheckFileExists = true };
                if (picker_.ShowDialog(details) != true) return;
                if (codexState.IsRefreshing) { MessageBox.Show(details, "正在刷新 Codex，请稍后再更改路径。", "CodexQuota"); return; }
                settings.CodexPath = picker_.FileName; SaveSettings();
                if (codexState.Client != null) { codexState.Client.Dispose(); codexState.Client = null; rpcClient = null; }
                codexState.Snapshot = null; snapshot = null; codexState.ResolvedPath = null;
                if (IsCodexEnabled()) await RefreshProviderAsync(codexState);
            };
            connection_.Children.Add(codexPath_);

            Button agyPath_ = MakeButton("选择 Antigravity CLI (agy.exe)…"); agyPath_.Margin = new Thickness(0, 8, 0, 0);
            agyPath_.Click += async delegate
            {
                OpenFileDialog picker_ = new OpenFileDialog { Filter = "Antigravity CLI (*.exe;*.cmd)|*.exe;*.cmd", Title = "选择 Antigravity CLI (agy)", CheckFileExists = true };
                if (picker_.ShowDialog(details) != true) return;
                if (antigravityState.IsRefreshing) { MessageBox.Show(details, "正在刷新 Antigravity，请稍后再更改路径。", "CodexQuota"); return; }
                settings.GeminiCliPath = picker_.FileName; SaveSettings();
                if (antigravityState.Client != null) { antigravityState.Client.Dispose(); antigravityState.Client = null; }
                antigravityState.Snapshot = null; antigravityState.ResolvedPath = null;
                if (IsAntigravityEnabled()) await RefreshProviderAsync(antigravityState);
            };
            connection_.Children.Add(agyPath_);

            Button geminiLogin_ = MakeButton("登录 Gemini 账号…"); geminiLogin_.Margin = new Thickness(0, 8, 0, 0);
            geminiLogin_.Click += delegate
            {
                try { GeminiWebQuotaClient.LaunchLogin(settings.GeminiWebHelperPath); }
                catch (Exception ex_) { MessageBox.Show(details, "无法启动 Gemini 登录窗口：" + ex_.Message, "CodexQuota"); }
            };
            connection_.Children.Add(geminiLogin_);

            Button geminiHelperPath_ = MakeButton("选择 GeminiWebHelper.exe…"); geminiHelperPath_.Margin = new Thickness(0, 8, 0, 0);
            geminiHelperPath_.Click += async delegate
            {
                OpenFileDialog picker_ = new OpenFileDialog { Filter = "GeminiWebHelper (*.exe)|*.exe", Title = "选择 GeminiWebHelper.exe", CheckFileExists = true };
                if (picker_.ShowDialog(details) != true) return;
                if (geminiState.IsRefreshing) { MessageBox.Show(details, "正在刷新 Gemini，请稍后再更改路径。", "CodexQuota"); return; }
                settings.GeminiWebHelperPath = picker_.FileName; SaveSettings();
                if (geminiState.Client != null) { geminiState.Client.Dispose(); geminiState.Client = null; }
                geminiState.Snapshot = null; geminiState.ResolvedPath = null;
                if (IsGeminiEnabled()) await RefreshProviderAsync(geminiState);
            };
            connection_.Children.Add(geminiHelperPath_);

            StackPanel actions_ = new StackPanel { Name = "DetailsActions", Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            Button refresh_ = MakeButton("立即刷新"); refresh_.Click += async delegate { await RefreshAsync(); };
            Button close_ = MakeButton("关闭"); close_.Margin = new Thickness(8, 0, 0, 0); close_.Click += delegate { details.Close(); };
            actions_.Children.Add(refresh_); actions_.Children.Add(close_); Grid.SetRow(actions_, 1); root_.Children.Add(actions_);
            details.Content = root_;
            details.Closed += delegate
            {
                if (hoverDesign != null) { hoverDesign.Dispose(); hoverDesign = null; }
                details = null;
                accountText = fiveHourText = weeklyText = updateText = stateText = anchorText = null;
                tokenUsageLogText = null;
                taskbarSampleStatusText = null;
                powerStatusText = null;
                providerOverviewPanel = null;
                fiveHourPreview = weeklyPreview = antigravityFiveHourPreview = antigravityWeeklyPreview = geminiFiveHourPreview = geminiWeeklyPreview = null;
                previewRingsPanel = null;
                UpdateClockCadence();
            };
            PaintAppearancePreview(); UpdateDetailText(); details.Show();
            UpdateClockCadence();
        }

        private void ApplyHoverDesign()
        {
            HoverAppearance appearance_ = settings.GetHoverAppearance();
            if (hoverPresenter != null) hoverPresenter.SetAppearance(appearance_);
            DateTimeOffset now_ = DateTimeOffset.UtcNow;
            if (fiveHourTooltip != null) fiveHourTooltip.Content = QuotaHoverPresenter.BuildContent(FormatTitle("codex", true), fiveHourRing.Quota, IsProviderStale(codexState), now_, appearance_);
            if (weeklyTooltip != null) weeklyTooltip.Content = QuotaHoverPresenter.BuildContent(FormatTitle("codex", false), weeklyRing.Quota, IsProviderStale(codexState), now_, appearance_);
            if (antigravityFiveHourTooltip != null) antigravityFiveHourTooltip.Content = QuotaHoverPresenter.BuildContent(FormatTitle("antigravity", true), antigravityFiveHourRing.Quota, IsProviderStale(antigravityState), now_, appearance_);
            if (antigravityWeeklyTooltip != null) antigravityWeeklyTooltip.Content = QuotaHoverPresenter.BuildContent(FormatTitle("antigravity", false), antigravityWeeklyRing.Quota, IsProviderStale(antigravityState), now_, appearance_);
            if (geminiFiveHourTooltip != null) geminiFiveHourTooltip.Content = QuotaHoverPresenter.BuildContent(FormatTitle("gemini", true), geminiFiveHourRing.Quota, IsProviderStale(geminiState), now_, appearance_);
            if (geminiWeeklyTooltip != null) geminiWeeklyTooltip.Content = QuotaHoverPresenter.BuildContent(FormatTitle("gemini", false), geminiWeeklyRing.Quota, IsProviderStale(geminiState), now_, appearance_);
            if (hoverDesign != null) hoverDesign.RefreshPreview();
        }

        private sealed class PreviewStartupStore : IStartupStore
        {
            private string command;
            public string ReadCommand() { return command; }
            public void WriteCommand(string value) { command = value; }
            public void DeleteCommand() { command = null; }
            public bool HasSystemApprovalRecord() { return false; }
        }

        private void AddStartupControl(Panel panel)
        {
            if (startupRegistration == null)
                startupRegistration = new StartupRegistrationService(isRendering ? (IStartupStore)new PreviewStartupStore() : new RegistryStartupStore());
            string executable_ = Assembly.GetExecutingAssembly().Location;
            CheckBox toggle_ = new CheckBox { Name = "StartupToggle", Content = "开机自启（当前用户）", Margin = new Thickness(0, 8, 0, 2) };
            TextBlock state_ = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) };
            Action readState_ = delegate
            {
                try
                {
                    StartupStatus value_ = startupRegistration.GetStatus(executable_);
                    toggle_.IsChecked = value_.IsCurrentExecutable;
                    state_.Text = value_.IsCurrentExecutable ? "已登记开机启动" : value_.IsRegistered ? "自启仍指向旧位置，可重新开启" : "未登记开机启动";
                }
                catch { toggle_.IsChecked = false; state_.Text = "无法读取开机启动状态"; }
            };
            toggle_.Click += delegate
            {
                try { startupRegistration.SetEnabled(toggle_.IsChecked == true, executable_); readState_(); }
                catch (Exception exception_) { readState_(); state_.Text = "开机启动更改失败：" + exception_.Message; }
            };
            Button system_ = MakeButton("系统启动应用设置");
            system_.Name = "StartupSystemSettings"; system_.HorizontalAlignment = HorizontalAlignment.Left;
            system_.Click += delegate
            {
                if (isRendering) return;
                try { Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true }); }
                catch { state_.Text = "请在 Windows 设置 → 应用 → 启动中查看。"; }
            };
            readState_(); panel.Children.Add(toggle_); panel.Children.Add(state_); panel.Children.Add(system_);
        }

        private void AddHorizontalAdjustment(Panel panel)
        {
            AddText(panel, "水平偏移 X（DIP）", 12);
            WrapPanel row_ = new WrapPanel { Margin = new Thickness(0, 5, 0, 3) };
            TextBox value_ = new TextBox { Name = "HorizontalOffsetInput", Text = settings.OffsetX.ToString(CultureInfo.InvariantCulture), Width = 54, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 4) };
            value_.TextChanged += delegate
            {
                double x_;
                if (!double.TryParse(value_.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out x_) || double.IsNaN(x_) || double.IsInfinity(x_) || x_ < -500 || x_ > 500) return;
                settings.OffsetX = x_; RequestPositionUpdate(false);
            };
            value_.LostKeyboardFocus += delegate { value_.Text = settings.OffsetX.ToString(CultureInfo.InvariantCulture); SaveSettings(); };
            row_.Children.Add(value_);
            foreach (int step_ in new[] { -1, 1, 0 })
            {
                int delta_ = step_;
                Button button_ = MakeButton(step_ < 0 ? "左移 1" : step_ > 0 ? "右移 1" : "X 归零");
                button_.Margin = new Thickness(0, 0, 4, 4);
                button_.Click += delegate
                {
                    settings.OffsetX = delta_ == 0 ? 0 : Math.Max(-500, Math.Min(500, settings.OffsetX + delta_));
                    value_.Text = settings.OffsetX.ToString(CultureInfo.InvariantCulture); SaveSettings(); RequestPositionUpdate(false);
                };
                row_.Children.Add(button_);
            }
            panel.Children.Add(row_);
            AddText(panel, "负数向左，正数向右；输入数值即预览。", 11);
        }

        private void AddVerticalAdjustment(Panel panel)
        {
            AddText(panel, "垂直偏移 Y（DIP；0 = 对齐开始按钮中心）", 12);
            WrapPanel row_ = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 3) };
            TextBox value_ = new TextBox { Name = "VerticalOffsetInput", Text = settings.OffsetY.ToString(CultureInfo.InvariantCulture), Width = 54, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 4) };
            value_.TextChanged += delegate
            {
                double y_;
                if (!double.TryParse(value_.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out y_) || double.IsNaN(y_) || double.IsInfinity(y_) || y_ < -300 || y_ > 300) return;
                settings.OffsetY = y_; RequestPositionUpdate(false);
            };
            value_.LostKeyboardFocus += delegate { value_.Text = settings.OffsetY.ToString(CultureInfo.InvariantCulture); SaveSettings(); };
            row_.Children.Add(value_);
            foreach (int step_ in new[] { -1, 1, 0 })
            {
                int delta_ = step_;
                Button button_ = MakeButton(step_ < 0 ? "上移 1" : step_ > 0 ? "下移 1" : "对齐开始");
                button_.Margin = new Thickness(0, 0, 4, 4);
                button_.Click += delegate
                {
                    settings.OffsetY = delta_ == 0 ? 0 : Math.Max(-300, Math.Min(300, settings.OffsetY + delta_));
                    value_.Text = settings.OffsetY.ToString(CultureInfo.InvariantCulture); SaveSettings(); RequestPositionUpdate(false);
                };
                row_.Children.Add(button_);
            }
            panel.Children.Add(row_);
            AddText(panel, "负数向上，正数向下；输入数值即预览。", 11);
        }

        private static TextBlock AddText(Panel panel, string text, double size)
        {
            TextBlock block_ = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
            panel.Children.Add(block_); return block_;
        }

        private static ComboBox AddChoice(Panel panel, string label, string[] values, int selected)
        {
            AddText(panel, label, 12);
            ComboBox combo_ = new ComboBox { ItemsSource = values, SelectedIndex = selected, Margin = new Thickness(0, 4, 0, 4), Padding = new Thickness(4) };
            panel.Children.Add(combo_); return combo_;
        }

        private static Button MakeButton(string text)
        {
            return new Button { Content = text, Padding = new Thickness(10, 5, 10, 5), MinHeight = 28 };
        }

        private void UpdateDetailText()
        {
            if (details == null) return;
            EnsureProviderStates();
            List<string> accountLines_ = new List<string>();
            List<string> fiveLines_ = new List<string>();
            List<string> weeklyLines_ = new List<string>();
            List<string> updateLines_ = new List<string>();

            if (providerOverviewPanel != null) providerOverviewPanel.Children.Clear();
            bool multi_ = ActiveProviderCount() > 1;
            if (IsCodexEnabled())
            {
                QuotaSnapshot cSnap_ = codexState.Snapshot ?? snapshot;
                string prefix_ = multi_ ? "Codex " : "";
                string cAccount_ = cSnap_ == null ? "等待账户信息" : (string.IsNullOrWhiteSpace(cSnap_.AccountLabel) ? "Codex 已登录账户" : cSnap_.AccountLabel) + (string.IsNullOrWhiteSpace(cSnap_.PlanType) ? "" : " · " + cSnap_.PlanType);
                accountLines_.Add(prefix_ + cAccount_);
                fiveLines_.Add(prefix_ + "五小时额度：" + FormatQuota(cSnap_ == null ? null : cSnap_.FiveHour));
                weeklyLines_.Add(prefix_ + "周额度：" + FormatQuota(cSnap_ == null ? null : cSnap_.Weekly));
                string cUpdate_ = cSnap_ == null ? "尚无成功数据" : "更新 " + cSnap_.UpdatedAt.ToLocalTime().ToString("MM-dd HH:mm:ss") + (IsProviderStale(codexState) ? "（已过期）" : "");
                if (codexState.Scheduler != null) cUpdate_ += " · 下次 " + codexState.Scheduler.NextDueAt.ToLocalTime().ToString("HH:mm:ss");
                updateLines_.Add(prefix_ + cUpdate_);
                AddProviderOverviewCard("Codex", cAccount_, cSnap_, codexState.Status, cUpdate_);
            }
            if (IsAntigravityEnabled())
            {
                QuotaSnapshot aSnap_ = antigravityState.Snapshot;
                string aAccount_ = aSnap_ == null ? "等待账户信息" : (string.IsNullOrWhiteSpace(aSnap_.AccountLabel) ? "Antigravity 已登录账户" : aSnap_.AccountLabel) + (string.IsNullOrWhiteSpace(aSnap_.PlanType) ? "" : " · " + aSnap_.PlanType);
                accountLines_.Add("Antigravity " + aAccount_);
                fiveLines_.Add("Antigravity 五小时额度：" + FormatQuota(aSnap_ == null ? null : aSnap_.FiveHour));
                weeklyLines_.Add("Antigravity 周额度：" + FormatQuota(aSnap_ == null ? null : aSnap_.Weekly));
                string aUpdate_ = aSnap_ == null ? "尚无成功数据" : "更新 " + aSnap_.UpdatedAt.ToLocalTime().ToString("MM-dd HH:mm:ss") + (IsProviderStale(antigravityState) ? "（已过期）" : "");
                if (antigravityState.Scheduler != null) aUpdate_ += " · 下次 " + antigravityState.Scheduler.NextDueAt.ToLocalTime().ToString("HH:mm:ss");
                updateLines_.Add("Antigravity " + aUpdate_);
                AddProviderOverviewCard("Antigravity", aAccount_, aSnap_, antigravityState.Status, aUpdate_);
            }
            if (IsGeminiEnabled())
            {
                QuotaSnapshot gSnap_ = geminiState.Snapshot;
                string gAccount_ = gSnap_ == null ? "等待账户信息" : (string.IsNullOrWhiteSpace(gSnap_.AccountLabel) ? "Gemini 网页端已登录账户" : gSnap_.AccountLabel) + (string.IsNullOrWhiteSpace(gSnap_.PlanType) ? "" : " · " + gSnap_.PlanType);
                accountLines_.Add("Gemini " + gAccount_);
                fiveLines_.Add("Gemini 五小时额度：" + FormatQuota(gSnap_ == null ? null : gSnap_.FiveHour));
                weeklyLines_.Add("Gemini 周额度：" + FormatQuota(gSnap_ == null ? null : gSnap_.Weekly));
                string gUpdate_ = gSnap_ == null ? "尚无成功数据" : "更新 " + gSnap_.UpdatedAt.ToLocalTime().ToString("MM-dd HH:mm:ss") + (IsProviderStale(geminiState) ? "（已过期）" : "");
                if (geminiState.LoginRequired) gUpdate_ += " · 需要登录";
                else if (!settings.GeminiBackgroundPolling) gUpdate_ += " · 仅手动刷新";
                else if (geminiState.Scheduler != null) gUpdate_ += " · 下次 " + GetAutomaticDeadline(geminiState).ToLocalTime().ToString("HH:mm:ss");
                updateLines_.Add("Gemini " + gUpdate_);
                AddProviderOverviewCard("Gemini", gAccount_, gSnap_, geminiState.Status, gUpdate_);
            }

            accountText.Text = string.Join("\n", accountLines_.ToArray());
            fiveHourText.Text = string.Join("\n", fiveLines_.ToArray());
            weeklyText.Text = string.Join("\n", weeklyLines_.ToArray());
            updateText.Text = string.Join("\n", updateLines_.ToArray());
            stateText.Text = status;
            anchorText.Text = "位置：" + anchorStatus.Replace("\n", " · ") + "\n本机配置：" + UserSettings.DeviceKey;
        }

        private void AddProviderOverviewCard(string name, string account, QuotaSnapshot snap, string providerStatus, string updateLine)
        {
            if (providerOverviewPanel == null) return;
            Border card_ = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 9, 11, 9),
                Margin = new Thickness(0, 0, 0, 8)
            };
            card_.SetResourceReference(Border.BackgroundProperty, "QuotaControl");
            card_.SetResourceReference(Border.BorderBrushProperty, "QuotaBorder");

            StackPanel body_ = new StackPanel();
            Grid header_ = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            header_.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header_.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock title_ = new TextBlock { Text = name, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            title_.SetResourceReference(TextBlock.ForegroundProperty, "QuotaText");
            header_.Children.Add(title_);
            TextBlock acct_ = new TextBlock { Text = account, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(8, 0, 0, 0) };
            acct_.SetResourceReference(TextBlock.ForegroundProperty, "QuotaTooltipSecondary");
            Grid.SetColumn(acct_, 1);
            header_.Children.Add(acct_);
            body_.Children.Add(header_);

            AddOverviewQuotaRow(body_, "5 小时额度", snap == null ? null : snap.FiveHour);
            AddOverviewQuotaRow(body_, "周额度", snap == null ? null : snap.Weekly);

            Border sep_ = new Border { Height = 1, Margin = new Thickness(0, 6, 0, 5), Opacity = 0.55 };
            sep_.SetResourceReference(Border.BackgroundProperty, "QuotaBorder");
            body_.Children.Add(sep_);

            TextBlock meta_ = new TextBlock
            {
                Text = (string.IsNullOrWhiteSpace(providerStatus) ? "" : providerStatus + "\n") + updateLine,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 16
            };
            meta_.SetResourceReference(TextBlock.ForegroundProperty, "QuotaTooltipSecondary");
            body_.Children.Add(meta_);

            card_.Child = body_;
            providerOverviewPanel.Children.Add(card_);
        }

        private void AddOverviewQuotaRow(StackPanel parent, string label, QuotaWindow quota)
        {
            Grid row_ = new Grid { Margin = new Thickness(0, 0, 0, 2) };
            row_.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row_.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock labelBlock_ = new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            labelBlock_.SetResourceReference(TextBlock.ForegroundProperty, "QuotaText");
            row_.Children.Add(labelBlock_);

            string valueText_ = quota == null ? "未知" : "剩余 " + quota.RemainingPercent.ToString("0.#", CultureInfo.InvariantCulture) + "%";
            TextBlock valBlock_ = new TextBlock { Text = valueText_, FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            valBlock_.SetResourceReference(TextBlock.ForegroundProperty, "QuotaText");
            Grid.SetColumn(valBlock_, 1);
            row_.Children.Add(valBlock_);
            parent.Children.Add(row_);

            if (quota != null && quota.ResetsAt.HasValue)
            {
                string reset_ = "重置 " + quota.ResetsAt.Value.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
                double? frac_ = QuotaDisplayFormatter.TimeRemainingFraction(quota, DateTimeOffset.UtcNow);
                if (frac_.HasValue) reset_ += " · 时间剩余 " + (frac_.Value * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%";
                TextBlock sub_ = new TextBlock { Text = reset_, FontSize = 11, Margin = new Thickness(0, 0, 0, 4) };
                sub_.SetResourceReference(TextBlock.ForegroundProperty, "QuotaTooltipSecondary");
                parent.Children.Add(sub_);
            }
            else
            {
                TextBlock sub_ = new TextBlock { Text = "重置时间未知", FontSize = 11, Margin = new Thickness(0, 0, 0, 4) };
                sub_.SetResourceReference(TextBlock.ForegroundProperty, "QuotaTooltipSecondary");
                parent.Children.Add(sub_);
            }
        }

        private void AddGeminiIntervalChoice(Panel panel, string label, int[] values, int selected, Action<int> apply)
        {
            string[] labels_ = Array.ConvertAll(values, delegate(int minutes_) { return minutes_ + " 分钟"; });
            int index_ = Array.IndexOf(values, selected);
            ComboBox choice_ = AddChoice(panel, label, labels_, index_ < 0 ? 0 : index_);
            choice_.SelectionChanged += delegate { apply(values[choice_.SelectedIndex]); ApplyPowerPolicy(); SaveSettings(); UpdateDetailText(); };
        }

        private void ConfigureQuotaPolling()
        {
            EnsureProviderStates();
            ApplyPowerPolicy();
            UpdateDetailText();
        }

        private void SaveSettings()
        {
            if (isRendering) return;
            try { settings.Save(); } catch { status = "设置保存失败，本次运行仍生效。"; UpdateDetailText(); }
        }

        private static string ShortQuota(QuotaWindow quota)
        {
            return quota == null ? "未知" : quota.RemainingPercent.ToString("0.#", CultureInfo.InvariantCulture) + "%";
        }

        private static string FormatQuota(QuotaWindow quota)
        {
            if (quota == null) return "未返回 / 未知";
            string text_ = "剩余 " + ShortQuota(quota);
            if (quota.ResetsAt.HasValue)
            {
                DateTimeOffset reset_ = quota.ResetsAt.Value;
                text_ += "\n重置：" + reset_.ToLocalTime().ToString("MM-dd HH:mm");
                if (reset_ <= DateTimeOffset.UtcNow) text_ += "（等待服务端确认）";
                double? timeFraction_ = QuotaDisplayFormatter.TimeRemainingFraction(quota, DateTimeOffset.UtcNow);
                if (timeFraction_.HasValue) text_ += " · 时间剩余 " + (timeFraction_.Value * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%";
            }
            return text_;
        }

        private void SampleDiagnostics()
        {
            if (diagnosticsPath == null) return;
            try
            {
                using (Process process_ = Process.GetCurrentProcess())
                {
                    process_.Refresh();
                    bool header_ = !File.Exists(diagnosticsPath) || new FileInfo(diagnosticsPath).Length == 0;
                    using (StreamWriter writer_ = new StreamWriter(diagnosticsPath, true, new UTF8Encoding(false)))
                    {
                        if (header_) writer_.WriteLine("Utc,Pid,PrivateBytes,WorkingSetBytes,ManagedBytes,Handles,GdiObjects,UserObjects,Threads,CpuMilliseconds,Gen0,Gen1,Gen2,Frames,PositionChecks,PaletteSamples,ProviderReads,UiaQueries");
                        writer_.WriteLine(string.Join(",", new[] { DateTimeOffset.UtcNow.ToString("o"), process_.Id.ToString(),
                            process_.PrivateMemorySize64.ToString(), process_.WorkingSet64.ToString(), GC.GetTotalMemory(false).ToString(),
                            process_.HandleCount.ToString(), GetGuiResources(process_.Handle, 0).ToString(), GetGuiResources(process_.Handle, 1).ToString(),
                            process_.Threads.Count.ToString(), process_.TotalProcessorTime.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture),
                            GC.CollectionCount(0).ToString(), GC.CollectionCount(1).ToString(), GC.CollectionCount(2).ToString(),
                            renderedFrames.ToString(), positionChecks.ToString(), paletteSamples.ToString(), providerReads.ToString(), TaskbarAnchor.QueryCount.ToString() }));
                    }
                }
            }
            catch (Exception)
            {
                diagnosticsPath = null;
                if (diagnosticsTimer != null) diagnosticsTimer.Stop();
            }
        }

        private void Stop(object sender, ExitEventArgs eventArgs)
        {
            isClosing = true;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
            if (diagnosticsTimer != null) { diagnosticsTimer.Stop(); SampleDiagnostics(); }
            if (refreshTimer != null) refreshTimer.Stop();
            if (activityTimer != null) activityTimer.Stop();
            if (clockTimer != null) clockTimer.Stop();
            if (recoveryTimer != null) recoveryTimer.Stop();
            if (positionDebounce != null) positionDebounce.Stop();
            TaskbarAnchor.LayoutChanged -= OnAnchorLayoutChanged;
            if (shellWatcher != null) { shellWatcher.Changed -= OnShellChanged; shellWatcher.Dispose(); }
            if (codexState != null && codexState.Client != null) codexState.Client.Dispose();
            if (antigravityState != null && antigravityState.Client != null) antigravityState.Client.Dispose();
            if (geminiState != null && geminiState.Client != null) geminiState.Client.Dispose();
            if (rpcClient != null) { try { rpcClient.Dispose(); } catch { } }
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            if (appIcon != null) appIcon.Dispose();
            ReleaseTaskbarHost();
            if (hoverPresenter != null) hoverPresenter.Dispose();
            if (details != null) details.Close();
            if (overlay != null) overlay.Close();
        }

        private static int Probe(string outputPath)
        {
            object report_;
            int exitCode_ = 0;
            try
            {
                string path_ = CodexLocator.Find("");
                using (CodexRpcClient client_ = new CodexRpcClient())
                {
                    client_.Start(path_);
                    QuotaSnapshot result_ = client_.ReadQuotaAsync().GetAwaiter().GetResult();
                    report_ = new { Success = true, CodexPath = path_, AccountAvailable = !string.IsNullOrWhiteSpace(result_.AccountLabel), Plan = result_.PlanType,
                        FiveHourRemaining = result_.FiveHour == null ? (double?)null : result_.FiveHour.RemainingPercent,
                        WeeklyRemaining = result_.Weekly == null ? (double?)null : result_.Weekly.RemainingPercent,
                        UpdatedAt = result_.UpdatedAt.ToString("o") };
                }
            }
            catch (Exception exception_) { report_ = new { Success = false, ErrorType = exception_.GetType().Name, Message = exception_.Message }; exitCode_ = 1; }
            File.WriteAllText(outputPath, new JavaScriptSerializer().Serialize(report_), new UTF8Encoding(false));
            return exitCode_;
        }

        private static void RenderPreview(string outputPath)
        {
            StackPanel panel_ = new StackPanel { Width = 340, Background = new SolidColorBrush(Color.FromRgb(35, 35, 35)), Margin = new Thickness(0) };
            TextBlock title_ = new TextBlock { Text = "CodexQuota · v0.9.1", Foreground = Brushes.Gainsboro, FontSize = 20, Margin = new Thickness(20, 18, 20, 8) };
            panel_.Children.Add(title_);
            panel_.Children.Add(new TextBlock { Text = "界面验证 · 以下为示例数据", Foreground = Brushes.DarkGray, FontSize = 12, Margin = new Thickness(20, 0, 20, 16) });
            foreach (string mode_ in new[] { "Label", "Percent", "ResetPercent", "None" })
            {
                StackPanel rings_ = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 0, 20, 16) };
                rings_.Children.Add(new RingControl { Label = "5h", CenterDisplay = mode_, ShowResetRing = true, ResetColor = Color.FromRgb(120, 166, 205), Quota = new QuotaWindow { UsedPercent = 28, WindowDurationMins = 300, ResetsAt = DateTimeOffset.UtcNow.AddHours(2) }, Margin = new Thickness(0, 0, 8, 0) });
                rings_.Children.Add(new RingControl { Label = "周", CenterDisplay = mode_, ShowResetRing = true, ResetColor = Color.FromRgb(120, 166, 205), Quota = new QuotaWindow { UsedPercent = 62, WindowDurationMins = 10080, ResetsAt = DateTimeOffset.UtcNow.AddDays(3) } });
                rings_.Children.Add(new TextBlock { Text = mode_ == "Label" ? "标签" : mode_ == "Percent" ? "额度剩余百分比" : mode_ == "ResetPercent" ? "时间剩余百分比" : "不显示文字", Foreground = Brushes.Gainsboro, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) });
                panel_.Children.Add(rings_);
            }
            foreach (string text_ in new[] { "粗环：额度剩余 · 细环：重置时间剩余", "时间细环可放外侧或内侧", "悬停查看额度、重置时间和倒计时" })
                panel_.Children.Add(new TextBlock { Text = text_, Foreground = Brushes.Gainsboro, FontSize = 13, Margin = new Thickness(20, 0, 20, 12) });
            panel_.Measure(new Size(340, double.PositiveInfinity)); panel_.Arrange(new Rect(panel_.DesiredSize)); panel_.UpdateLayout();
            RenderTargetBitmap bitmap_ = new RenderTargetBitmap((int)Math.Ceiling(panel_.ActualWidth), (int)Math.Ceiling(panel_.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap_.Render(panel_);
            PngBitmapEncoder encoder_ = new PngBitmapEncoder(); encoder_.Frames.Add(BitmapFrame.Create(bitmap_));
            using (FileStream stream_ = File.Create(outputPath)) encoder_.Save(stream_);
        }

        private static void RenderCard(string outputPath,string theme)
        {
            var application_=new Application();UiTheme.Apply(theme);
            var appearance_=new HoverAppearance();var card_=new QuotaCardView(appearance_,true,null,null,null);
            var now_=new DateTimeOffset(2026,12,26,21,42,51,TimeSpan.FromHours(8));card_.Update("Codex · 五小时额度",new QuotaWindow{UsedPercent=79,WindowDurationMins=300,ResetsAt=now_.AddSeconds(10998)},false,now_,Color.FromRgb(131,184,255),Color.FromRgb(180,190,200));
            var data_=new TokenUsageSnapshot{Available=true};for(int i_=0;i_<90;i_++)if(i_%7!=2)data_.Days[DateTime.Today.AddDays(-i_).ToString("yyyy-MM-dd")]=new TokenTotals{Total=(i_*91231L+128400)%400000};card_.UpdateUsage(data_);card_.SetExpansionLevel(2);
            var surface_=new ContentControl{Content=card_,Padding=new Thickness(20,18,20,18),BorderThickness=new Thickness(1)};surface_.SetResourceReference(FrameworkElement.StyleProperty,"QuotaHoverCardStyle");surface_.Measure(new Size(appearance_.ContentWidth+42,Double.PositiveInfinity));surface_.Arrange(new Rect(new Point(),surface_.DesiredSize));surface_.UpdateLayout();
            var bitmap_=new RenderTargetBitmap((int)Math.Ceiling(surface_.ActualWidth),(int)Math.Ceiling(surface_.ActualHeight),96,96,PixelFormats.Pbgra32);bitmap_.Render(surface_);var encoder_=new PngBitmapEncoder();encoder_.Frames.Add(BitmapFrame.Create(bitmap_));using(var stream_=File.Create(outputPath))encoder_.Save(stream_);application_.Shutdown();
        }
        private static void RenderSettings(string outputPath, string themeMode = "Light", bool showHoverDesign = false)
        {
            QuotaApplication application_ = new QuotaApplication { settings = new UserSettings { ThemeMode = themeMode, RingSize = 22 }, isLight = themeMode != "Dark", isRendering = true,
                status = "界面验证 · 示例数据", anchorStatus = "开始按钮左侧",
                snapshot = new QuotaSnapshot { AccountLabel = "示例账户", PlanType = "plus", UpdatedAt = DateTimeOffset.UtcNow,
                    FiveHour = new QuotaWindow { UsedPercent = 28, WindowDurationMins = 300, ResetsAt = DateTimeOffset.UtcNow.AddHours(2) }, Weekly = new QuotaWindow { UsedPercent = 62, WindowDurationMins = 10080, ResetsAt = DateTimeOffset.UtcNow.AddDays(3) } } };
            application_.EnsureProviderStates();
            application_.codexState.Snapshot = application_.snapshot;
            application_.ShowDetails();
            if (showHoverDesign) application_.hoverDesign.IsExpanded = true;
            application_.details.UpdateLayout();
            if (showHoverDesign) { application_.hoverDesign.BringIntoView(); application_.details.UpdateLayout(); }
            FrameworkElement content_ = (FrameworkElement)application_.details.Content;
            Border surface_ = new Border { Background = application_.details.Background, Child = null, Width = application_.details.ActualWidth, Height = content_.ActualHeight + 40 };
            application_.details.Content = null;
            surface_.Child = content_;
            surface_.Measure(new Size(surface_.Width, surface_.Height)); surface_.Arrange(new Rect(0, 0, surface_.Width, surface_.Height)); surface_.UpdateLayout();
            RenderTargetBitmap bitmap_ = new RenderTargetBitmap((int)Math.Ceiling(surface_.ActualWidth), (int)Math.Ceiling(surface_.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap_.Render(surface_);
            PngBitmapEncoder encoder_ = new PngBitmapEncoder(); encoder_.Frames.Add(BitmapFrame.Create(bitmap_));
            using (FileStream stream_ = File.Create(outputPath)) encoder_.Save(stream_);
            application_.details.Close(); application_.Shutdown();
        }
    }
}
