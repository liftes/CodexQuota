using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;
using CodexQuota;

internal static class HoverTests
{
    [StructLayout(LayoutKind.Sequential)]
    private struct WindowBounds { internal int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out WindowBounds bounds);

    private static int count;
    private static void Check(bool condition, string message)
    {
        count++;
        if (!condition) throw new Exception(message);
    }
    private static void PumpFor(int milliseconds)
    {
        DispatcherFrame frame_ = new DispatcherFrame();
        DispatcherTimer timer_ = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer_.Tick += delegate { timer_.Stop(); frame_.Continue = false; };
        timer_.Start(); Dispatcher.PushFrame(frame_);
    }
    private static List<TextBlock> Blocks(FrameworkElement element)
    {
        List<TextBlock> result_ = new List<TextBlock>();
        TextBlock block_ = element as TextBlock;
        if (block_ != null) result_.Add(block_);
        Panel panel_ = element as Panel;
        if (panel_ != null) foreach (FrameworkElement child_ in panel_.Children) result_.AddRange(Blocks(child_));
        ContentControl content_ = element as ContentControl;
        if (content_ != null && content_.Content is FrameworkElement) result_.AddRange(Blocks((FrameworkElement)content_.Content));
        Decorator decorator_=element as Decorator; if(decorator_!=null && decorator_.Child is FrameworkElement)result_.AddRange(Blocks((FrameworkElement)decorator_.Child));
        return result_;
    }
    private static string Text(FrameworkElement element)
    {
        List<string> text_ = new List<string>();
        foreach (TextBlock block_ in Blocks(element)) text_.Add(block_.Text);
        return String.Join("\n", text_);
    }
    private static bool HasNamed(FrameworkElement element, string name)
    {
        return FindNamed(element,name)!=null;
    }
    private static FrameworkElement FindNamed(FrameworkElement element,string name)
    {
        if (element.Name == name) return element;
        Panel panel_ = element as Panel;
        if (panel_ != null) foreach (FrameworkElement child_ in panel_.Children) {var match_=FindNamed(child_,name);if(match_!=null)return match_;}
        ContentControl content_ = element as ContentControl;
        if(content_!=null && content_.Content is FrameworkElement)return FindNamed((FrameworkElement)content_.Content,name);
        Decorator decorator_=element as Decorator;return decorator_!=null && decorator_.Child is FrameworkElement?FindNamed((FrameworkElement)decorator_.Child,name):null;
    }
    private static double Linear(byte channel)
    {
        double component_ = channel / 255.0;
        return component_ <= .04045 ? component_ / 12.92 : Math.Pow((component_ + .055) / 1.055, 2.4);
    }
    private static double Contrast(Brush first, Brush second)
    {
        Color first_ = ((SolidColorBrush)first).Color, second_ = ((SolidColorBrush)second).Color;
        double a_ = .2126 * Linear(first_.R) + .7152 * Linear(first_.G) + .0722 * Linear(first_.B);
        double b_ = .2126 * Linear(second_.R) + .7152 * Linear(second_.G) + .0722 * Linear(second_.B);
        return (Math.Max(a_, b_) + .05) / (Math.Min(a_, b_) + .05);
    }

    private static void CheckActualPlacement(QuotaWindow quota)
    {
        // Only change WPF's cache inside this test process. Never modify Windows
        // handedness, SPI settings or the registry on the machine running tests.
        bool originalAlignment_ = SystemParameters.MenuDropAlignment;
        FieldInfo alignment_ = typeof(SystemParameters).GetField("_menuDropAlignment", BindingFlags.Static | BindingFlags.NonPublic);
        Check(alignment_ != null, "The test can exercise both WPF menu alignments without changing system settings.");
        System.Drawing.Rectangle monitor_ = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
        Rect screen_ = new Rect(monitor_.Left, monitor_.Top, monitor_.Width, monitor_.Height);
        try
        {
            foreach (bool rightAligned_ in new[] { false, true })
                foreach (double taskbarScale_ in new[] { 1.0, 1.25, 1.5, 2.0 })
                {
                    alignment_.SetValue(null, rightAligned_);
                    using (QuotaHoverPresenter presenter_ = new QuotaHoverPresenter())
                    {
                        presenter_.Surface.Opacity = 0;
                        double ringSize_ = 20 * taskbarScale_;
                        Rect ring_ = new Rect(screen_.Left + screen_.Width / 2 - ringSize_ / 2, screen_.Top + 12 * taskbarScale_, ringSize_, ringSize_);
                        Rect bar_ = new Rect(screen_.Left, screen_.Top, screen_.Width, 48 * taskbarScale_);
                        presenter_.SetAnchor(ring_, bar_, screen_, taskbarScale_);
                        presenter_.ShowAfterDelay("周额度", quota, false, ring_.Left, ring_.Top, taskbarScale_);
                        PumpFor(380);
                        HwndSource source_ = PresentationSource.FromVisual(presenter_.Surface) as HwndSource;
                        WindowBounds actual_;
                        Check(source_ != null && GetWindowRect(source_.Handle, out actual_), "An actual native tooltip window exists for placement verification.");
                        GetWindowRect(source_.Handle, out actual_);
                        double center_ = (actual_.Left + actual_.Right) / 2.0;
                        string context_ = " (right alignment=" + rightAligned_ + ", taskbar scale=" + taskbarScale_ + ")";
                        Check(Math.Abs(center_ - (ring_.Left + ring_.Width / 2)) <= 1.5,
                            "Actual tooltip HWND must center on the hovered ring" + context_ + "; actual=" + center_ + ", expected=" + (ring_.Left + ring_.Width / 2));
                        Check(Math.Abs(actual_.Top - (bar_.Bottom + 8 * taskbarScale_)) <= 1.5,
                            "Actual tooltip HWND must open below the top taskbar" + context_);
                        presenter_.SetAppearance(new HoverAppearance { ContentWidth = 420, ValueFontSize = 31 });
                        PumpFor(40);
                        GetWindowRect(source_.Handle, out actual_);
                        Check(Math.Abs((actual_.Left + actual_.Right) / 2.0 - (ring_.Left + ring_.Width / 2)) <= 1.5,
                            "Live width changes keep the actual tooltip centered" + context_);
                    }
                }
        }
        finally { alignment_.SetValue(null, originalAlignment_); }
        Check(SystemParameters.MenuDropAlignment == originalAlignment_, "Restore the process-local WPF menu alignment cache.");
    }
    private static void CheckExpandedWindow(QuotaWindow quota)
    {
        System.Drawing.Rectangle monitor_=System.Windows.Forms.Screen.PrimaryScreen.Bounds;
        Rect screen_=new Rect(monitor_.Left,monitor_.Top,monitor_.Width,monitor_.Height);
        foreach(bool bottom_ in new[]{false,true})
        {
            using(var presenter_=new QuotaHoverPresenter())
            {
                presenter_.Surface.Opacity=0;
                double scale_=1.5;
                Rect bar_=new Rect(screen_.Left,bottom_?screen_.Bottom-72:screen_.Top,screen_.Width,72);
                Rect ring_=new Rect(screen_.Left+screen_.Width/2-15,bar_.Top+20,30,30);
                presenter_.SetAnchor(ring_,bar_,screen_,scale_);
                presenter_.SetAppearance(new HoverAppearance { ContentWidth=460, DetailFontSize=17 });
                presenter_.ShowAfterDelay("codex:5h","Codex · 五小时额度",quota,false,ring_.Left,ring_.Top,scale_);
                PumpFor(380);
                var view_=((Viewbox)presenter_.Surface.Content);
                var card_=(QuotaCardView)view_.Child;
                var native_=PresentationSource.FromVisual(presenter_.Surface) as HwndSource;
                WindowBounds collapsed_;GetWindowRect(native_.Handle,out collapsed_);
                card_.SetExpansionLevel(2);PumpFor(100);
                WindowBounds full_;GetWindowRect(native_.Handle,out full_);
                Check(full_.Bottom-full_.Top>collapsed_.Bottom-collapsed_.Top,"Native popup HWND actually grows on expansion.");
                Check(full_.Top>=screen_.Top-1 && full_.Bottom<=screen_.Bottom+1 && full_.Left>=screen_.Left-1 && full_.Right<=screen_.Right+1,"Expanded HWND fits monitor bounds.");
                Check(bottom_?Math.Abs(full_.Bottom-bar_.Top+8*scale_)<=2:Math.Abs(full_.Top-bar_.Bottom-8*scale_)<=2,"Expansion preserves the inward taskbar edge.");
                foreach(string name_ in new[]{"TokenHeatmap","QuotaCardFooter","QuotaRefreshButton","QuotaSettingsButton","TokenExpansionToggle"})
                {
                    FrameworkElement element_=FindNamed(card_,name_);
                    Point start_=element_.PointToScreen(new Point(0,0)),end_=element_.PointToScreen(new Point(element_.ActualWidth,element_.ActualHeight));
                    Check(start_.X>=full_.Left-1 && start_.Y>=full_.Top-1 && end_.X<=full_.Right+1 && end_.Y<=full_.Bottom+1,"Expanded content fits actual HWND: "+name_);
                }
                card_.SetExpansionLevel(0);PumpFor(100);
                WindowBounds restored_;GetWindowRect(native_.Handle,out restored_);
                Check(Math.Abs((restored_.Bottom-restored_.Top)-(collapsed_.Bottom-collapsed_.Top))<=2,"Native HWND contracts after closing history.");
            }
        }
    }
    [STAThread]
    private static int Main()
    {
        Application application_ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        QuotaHoverPresenter presenter_ = null;
        try
        {
            UiTheme.Apply("Light");
            DateTimeOffset now_ = new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);
            QuotaWindow quota_ = new QuotaWindow { UsedPercent = 27.5, WindowDurationMins = 300, ResetsAt = now_.AddMinutes(150) };
            FrameworkElement content_ = QuotaHoverPresenter.BuildContent("五小时额度", quota_, false, now_);
            content_.Measure(new Size(460, Double.PositiveInfinity));
            content_.Arrange(new Rect(new Point(), content_.DesiredSize));
            string contentText_ = Text(content_);
            Check(contentText_.Contains("72.5%") && contentText_.Contains("剩余"), "Large value shows the authoritative remaining quota.");
            DateTime localDay_ = new DateTime(2026,12,29);
            Check(QuotaCardView.ResetDate(localDay_,localDay_)=="今天" && QuotaCardView.ResetDate(localDay_.AddDays(1),localDay_)=="明天","Today and tomorrow follow local dates.");
            Check(QuotaCardView.ResetDate(localDay_.AddDays(2),localDay_).StartsWith("12月31日") && QuotaCardView.ResetDate(localDay_.AddDays(3),localDay_.AddDays(2)).StartsWith("2027年01月01日"),"Year boundary takes precedence over tomorrow.");
            Check(contentText_.Contains("02:30:00"), "Countdown uses the supplied clock.");
            Check(contentText_.Contains("50%"), "Time remaining percent uses server duration.");
            Check(contentText_.Contains(quota_.ResetsAt.Value.ToLocalTime().ToString("HH:mm:ss")), "Local reset time includes seconds.");
            Check(content_.DesiredSize.Width==460 && content_.DesiredSize.Height>150,"New card layout uses the expanded default width.");
            Check(QuotaCardView.FormatCountdown(TimeSpan.FromHours(24))=="1-00:00:00" && QuotaCardView.FormatCountdown(TimeSpan.FromHours(23)+TimeSpan.FromSeconds(59))=="23:00:59", "Countdown changes format at midnight-length boundary.");
            Check(QuotaCardView.FormatCountdown(TimeSpan.FromHours(125)+TimeSpan.FromSeconds(3))=="5-05:00:03","Weekly countdown splits days and hours.");
            var invalid_=new HoverAppearance{TitleFontSize=Double.NaN,ValueFontSize=Double.PositiveInfinity,ContentWidth=Double.NaN}.Normalize();
            Check(invalid_.TitleFontSize==17&&invalid_.ValueFontSize==34&&invalid_.ContentWidth==460,"Invalid appearance uses new defaults.");
            var custom_=QuotaHoverPresenter.BuildContent("Gemini · 周额度",quota_,true,now_,new HoverAppearance{ContentWidth=420,TitleFontSize=15,ValueFontSize=31,DetailFontSize=17});
            Check(custom_.Width==420&&Blocks(custom_).Exists(x=>x.Name=="QuotaHoverRemaining"&&x.FontSize==31),"Card preserves custom sizing.");
            Check(!Text(custom_).Contains("Token 用量"),"Other providers do not invent token data.");
            HoverAppearance unchanged_ = new HoverAppearance { TitleFontSize = 2 };
            QuotaHoverPresenter.BuildContent("周额度", null, true, now_, unchanged_);
            Check(unchanged_.TitleFontSize == 2, "Content construction normalizes its copy without mutating the supplied appearance.");
            string unknown_ = Text(QuotaHoverPresenter.BuildContent("周额度", null, true, now_));
            Check(unknown_.Contains("额度未知") && unknown_.Contains("重置时间未知"), "Missing quota and reset time are explicit.");
            Check(unknown_.Contains("数据已过期"), "Stale state is described in neutral text.");
            QuotaWindow expired_ = new QuotaWindow { UsedPercent = 91, WindowDurationMins = 10080, ResetsAt = now_.AddSeconds(-1) };
            string expiredText_ = Text(QuotaHoverPresenter.BuildContent("周额度", expired_, false, now_));
            Check(expiredText_.Contains("9%") && !expiredText_.Contains("100%"), "Local reset expiry never fills quota.");
            Check(expiredText_.Contains("等待服务器确认") && expiredText_.Contains("0%"), "Expired reset retains a zero time fraction and pending-server message.");
            QuotaWindow noReset_ = new QuotaWindow { UsedPercent = 50 };
            Check(Text(QuotaHoverPresenter.BuildContent("周额度", noReset_, false, now_)).Contains("未提供重置时间"), "Absent reset timestamp is distinct from zero countdown.");

            Rect screen_ = new Rect(0, 0, 1920, 1080);
            Size popupSize_ = new Size(390, 250);
            Rect topRing_ = new Rect(600, 10, 24, 24), topBar_ = new Rect(0, 0, 1920, 48);
            Rect top_ = QuotaHoverPresenter.ComputePopupBounds(topRing_, topBar_, screen_, popupSize_, 1);
            Check(top_.Top == 56 && !top_.IntersectsWith(topRing_), "Top taskbar opens the card below the bar with an 8 DIP gap.");
            Check(Math.Abs(top_.Left + top_.Width / 2 - 612) < .01, "Horizontal cards center on the quota ring.");
            Rect bottomRing_ = new Rect(600, 1044, 24, 24);
            Rect bottom_ = QuotaHoverPresenter.ComputePopupBounds(bottomRing_, new Rect(0, 1032, 1920, 48), screen_, popupSize_, 1);
            Check(bottom_.Bottom == 1024 && !bottom_.IntersectsWith(bottomRing_), "Bottom taskbar opens above without covering the ring.");
            Rect leftRing_ = new Rect(12, 500, 24, 24);
            Rect left_ = QuotaHoverPresenter.ComputePopupBounds(leftRing_, new Rect(0, 0, 48, 1080), screen_, popupSize_, 1);
            Check(left_.Left == 56 && !left_.IntersectsWith(leftRing_), "Left taskbar opens toward the screen interior.");
            Rect rightRing_ = new Rect(1884, 500, 24, 24);
            Rect right_ = QuotaHoverPresenter.ComputePopupBounds(rightRing_, new Rect(1872, 0, 48, 1080), screen_, popupSize_, 1);
            Check(right_.Right == 1864 && !right_.IntersectsWith(rightRing_), "Right taskbar opens toward the screen interior.");
            Rect edge_ = QuotaHoverPresenter.ComputePopupBounds(new Rect(1, 10, 24, 24), topBar_, screen_, popupSize_, 1);
            Check(screen_.Contains(edge_) && edge_.Left == 0, "A ring near the screen edge keeps the full card visible.");
            Rect scaled_ = QuotaHoverPresenter.ComputePopupBounds(new Rect(900, 15, 36, 36), new Rect(0, 0, 2880, 72), new Rect(0, 0, 2880, 1620), new Size(585, 375), 1.5);
            Check(scaled_.Top == 84 && scaled_.Width == top_.Width * 1.5 && scaled_.Left == top_.Left * 1.5, "150 percent DPI scales the gap, size and aligned position exactly.");
            Rect tinyScreen_ = new Rect(0, 0, 300, 220);
            Rect tiny_ = QuotaHoverPresenter.ComputePopupBounds(new Rect(100, 10, 24, 24), new Rect(0, 0, 300, 48), tinyScreen_, popupSize_, 1);
            Check(tinyScreen_.Contains(tiny_) && tiny_.Top == 56 && tiny_.Height == 164 && tiny_.Width == 300, "Small screens constrain the card to the inward space.");
            Rect secondaryScreen_ = new Rect(-1920, -1080, 1920, 1080);
            Rect secondaryBounds_ = QuotaHoverPresenter.ComputePopupBounds(new Rect(-1600, -1070, 24, 24), new Rect(-1920, -1080, 1920, 48), secondaryScreen_, popupSize_, 1);
            Check(secondaryScreen_.Contains(secondaryBounds_) && secondaryBounds_.Top == -1024, "Negative monitor coordinates preserve inward taskbar placement.");

            Check(QuotaHoverPresenter.MonitorContentScale(3840,1)>QuotaHoverPresenter.MonitorContentScale(1920,1),"4K at equal DPI grows only moderately.");
            Check(QuotaHoverPresenter.MonitorContentScale(3840,2)==QuotaHoverPresenter.MonitorContentScale(1920,1),"Equivalent logical resolution is not scaled twice.");
            Check(QuotaHoverPresenter.MonitorContentScale(1920,1.5)<1,"Small logical display uses compact card.");
            Size fit_=QuotaHoverPresenter.FitContent(new Size(460,600),new Size(500,400),1,42,38);
            Check(fit_.Height+38<=400.01 && fit_.Width+42<=500 && Math.Abs(fit_.Width/fit_.Height-460.0/600)<.001,"Short displays shrink uniformly without clipping.");
            CheckActualPlacement(quota_);
            CheckExpandedWindow(quota_);

            presenter_ = new QuotaHoverPresenter();
            presenter_.Surface.Opacity = 0;
            presenter_.ShowAfterDelay("五小时额度", quota_, false, 200, 300, 1.5);
            Check(presenter_.IsPending && !presenter_.Popup.IsOpen, "Initial hover waits 300 ms.");
            presenter_.Close();
            PumpFor(340);
            Check(!presenter_.IsPending && !presenter_.Popup.IsOpen, "Mouse leave cancels delayed opening.");
            presenter_.ShowAfterDelay("五小时额度", quota_, false, 200, 300, 1.5);
            PumpFor(180);
            presenter_.SetAppearance(new HoverAppearance());
            presenter_.Update("五小时额度", quota_, true);
            presenter_.ShowAfterDelay("五小时额度", quota_, true, 200, 300, 1.5);
            PumpFor(165);
            Check(presenter_.Popup.IsOpen && !presenter_.IsPending, "Same-ring updates do not postpone the initial hover delay.");
            Check(presenter_.Popup.HorizontalOffset == 0 && presenter_.Popup.VerticalOffset == 0 && presenter_.Popup.PlacementRectangle.Top >= 0,
                "Fallback hover uses a physical screen origin with no DPI-dependent absolute offsets.");
            Check(Text((FrameworkElement)presenter_.Surface.Content).Contains("数据已过期"), "Pending data updates reach opened content.");
            presenter_.SetAnchor(topRing_, topBar_, screen_);
            Check(presenter_.Popup.PlacementRectangle.Top == 56, "An open card immediately follows its new top-taskbar anchor.");
            Check(presenter_.Surface.DesiredSize.Width > 200 && presenter_.Surface.DesiredSize.Height > 100, "Placement measures the compact popup including template padding and border.");
            HoverAppearance liveAppearance_ = new HoverAppearance { TitleFontSize = 15, ValueFontSize = 31, DetailFontSize = 17, ContentWidth = 420 };
            presenter_.SetAppearance(liveAppearance_);
            Check(presenter_.Popup.IsOpen && !presenter_.IsPending && presenter_.Popup.PlacementRectangle.Top == 56, "Live appearance changes remeasure the open popup without restarting delay or changing its anchored side.");
            double chromeWidth_ = presenter_.Surface.Padding.Left + presenter_.Surface.Padding.Right + presenter_.Surface.BorderThickness.Left + presenter_.Surface.BorderThickness.Right;
            Check(Math.Abs(presenter_.Surface.Width - (((Viewbox)presenter_.Surface.Content).Width + chromeWidth_)) < .01, "Live custom width includes the actual template padding exactly once.");
            double customWidth_=presenter_.Surface.Width;
            liveAppearance_.ValueFontSize = 16;
            liveAppearance_.ContentWidth = 240;
            presenter_.Update("五小时额度", quota_, true);
            Check(Math.Abs(presenter_.Surface.Width - customWidth_) < .01, "Presenter retains an independent appearance copy after callers mutate their settings object.");
            foreach (TextBlock block_ in Blocks((FrameworkElement)presenter_.Surface.Content))
                if (block_.Name == "QuotaHoverRemaining") Check(block_.FontSize == 31, "Later data refresh retains the chosen quota text size.");
            presenter_.SetAppearance(null);
            Check(((QuotaCardView)((Viewbox)presenter_.Surface.Content).Child).Width == 460, "Null appearance restores compact defaults immediately.");
            presenter_.ShowAfterDelay("五小时额度", quota_, true, 1500, 900);
            Check(presenter_.Popup.PlacementRectangle.Top == 56, "Anchored placement ignores cursor movement over the same ring.");
            presenter_.SetAnchor(new Rect(100, 10, 24, 24), new Rect(0, 0, 300, 48), tinyScreen_);
            Viewbox scroll_ = presenter_.Surface.Content as Viewbox;
            Matrix popupTransform_ = PresentationSource.FromVisual(presenter_.Surface).CompositionTarget.TransformToDevice;
            Check(scroll_ != null && scroll_.Stretch == Stretch.Uniform && presenter_.Surface.MaxHeight * popupTransform_.M22 <= 164.01 && presenter_.Surface.MaxWidth * popupTransform_.M11 <= 300.01, "Small-screen cards scale the entire content within the available inward area without a scrollbar.");
            presenter_.SetAnchor(topRing_, topBar_, screen_);
            foreach (string mode_ in new[] { "Light", "Dark", "Light" })
            {
                UiTheme.Apply(mode_); PumpFor(20);
                presenter_.Surface.ApplyTemplate();
                Border surface_ = presenter_.Surface.Template.FindName("TooltipSurface", presenter_.Surface) as Border;
                Check(surface_ != null && surface_.CornerRadius.TopLeft == 12, mode_ + " replaces native yellow tooltip chrome with the rounded template.");
                Color background_ = ((SolidColorBrush)presenter_.Surface.Background).Color;
                Color foreground_ = ((SolidColorBrush)presenter_.Surface.Foreground).Color;
                Check(background_.R == background_.G && background_.G == background_.B && foreground_.R == foreground_.G && foreground_.G == foreground_.B, mode_ + " popup uses only neutral gray, black and white.");
                Check(mode_ == "Light" ? background_.R > 200 && foreground_.R < 50 : background_.R < 60 && foreground_.R > 240, mode_ + " popup has the requested light/dark polarity: " + background_ + " / " + foreground_);
                Brush secondary_ = (Brush)application_.Resources["QuotaTooltipSecondary"];
                Check(Contrast(presenter_.Surface.Foreground, presenter_.Surface.Background) >= 7 && Contrast(secondary_, presenter_.Surface.Background) >= 4.5, mode_ + " primary and secondary text remain readable.");
                foreach (TextBlock block_ in Blocks((FrameworkElement)presenter_.Surface.Content))
                    Check(Contrast(block_.Foreground, presenter_.Surface.Background) >= 4.5, mode_ + " existing open popup text follows theme changes.");
            }
            presenter_.Close();
            string refreshedKey_ = null;
            int usageRequests_ = 0;
            presenter_.RefreshProvider = delegate(string key) { refreshedKey_ = key; };
            presenter_.RequestUsage = delegate { usageRequests_++; };
            presenter_.ShowAfterDelay("codex:5h", "Codex · 五小时额度", quota_, false, 200, 300);
            PumpFor(380);
            var card_ = (QuotaCardView)((Viewbox)presenter_.Surface.Content).Child;
            Check(usageRequests_ == 1 && card_.ExpansionLevel==0, "Codex opens collapsed and requests local data once.");
            var data_ = new TokenUsageSnapshot { Available = true };
            data_.Days[DateTime.Today.ToString("yyyy-MM-dd")] = new TokenTotals { Total = 128400 };
            data_.Days[DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd")] = new TokenTotals { Total = 54321 };
            presenter_.SetUsage(new TokenUsageSnapshot { TodayCheckComplete=true });
            Check(Text(card_).Contains("本机暂无记录"),"Missing events are not displayed as a zero charge.");
            presenter_.SetUsage(data_);
            int remembered_ = -1;
            presenter_.TokenExpansionChanged=delegate(int level) { remembered_=level; };
            Button toggle_ = FindNamed(card_,"TokenExpansionToggle") as Button;
            double collapsedHeight_=presenter_.Surface.Height;
            Check(toggle_!=null && Text(card_).Contains("128.4k") && !Text(card_).Contains("近3天"),"Today-only has no historical row.");
            toggle_.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); PumpFor(60);
            double middleHeight_=presenter_.Surface.Height;
            Check(middleHeight_>collapsedHeight_,"Opening period totals increases actual popup height.");
            Check(card_.ExpansionLevel==1 && remembered_==1 && Text(card_).Contains("近3天") && !HasNamed(card_,"TokenHeatmap"),"Second level shows three totals without heatmap.");
            toggle_.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); PumpFor(60);
            Check(presenter_.Surface.Height>middleHeight_,"Opening full heatmap increases actual popup height.");
            Check(card_.ExpansionLevel==2 && remembered_==2 && HasNamed(card_,"TokenHeatmap") && Text(card_).Contains("近3天") && !Text(card_).Contains("最近90天") && !Text(card_).Contains("颜色越明显"),"Third level shows heatmap without explanatory text.");
            presenter_.Update("codex:5h", "Codex · 五小时额度", quota_, false);
            Check(Object.ReferenceEquals(card_, ((Viewbox)presenter_.Surface.Content).Child) && card_.ExpansionLevel==2, "Quota ticks retain the expanded card instance.");
            UiTheme.Apply("Dark"); PumpFor(40);
            card_ = (QuotaCardView)((Viewbox)presenter_.Surface.Content).Child;
            Check(card_.ExpansionLevel==2 && Text(card_).Contains("128.4k"), "Theme changes retain expansion and history.");
            Grid footer_ = (Grid)FindNamed(card_,"QuotaCardFooter");
            Button settingsButton_=(Button)FindNamed(footer_,"QuotaSettingsButton"), refreshButton_=(Button)FindNamed(footer_,"QuotaRefreshButton"), expansionButton_=(Button)FindNamed(footer_,"TokenExpansionToggle");
            Check(settingsButton_.Width==refreshButton_.Width && refreshButton_.Width==expansionButton_.Width && ((FrameworkElement)settingsButton_.Content).Width==((FrameworkElement)refreshButton_.Content).Width,"Footer buttons retain matching hit targets and settings/refresh icons.");
            Check(((FrameworkElement)expansionButton_.Content).Width<((FrameworkElement)settingsButton_.Content).Width && !Text(card_).Contains("上次核对"),"Expansion glyph is quieter and usage check time is omitted from the card.");
            Check(!HasNamed((FrameworkElement)FindNamed(card_,"TokenTodayRow"),"TokenExpansionToggle"),"Today row is not an expansion button.");
            Grid totals_=(Grid)FindNamed(card_,"TokenPeriodTotals");
            Check(totals_.Children[0] is StackPanel && ((StackPanel)totals_.Children[0]).HorizontalAlignment==HorizontalAlignment.Left && ((StackPanel)totals_.Children[1]).HorizontalAlignment==HorizontalAlignment.Center && ((StackPanel)totals_.Children[2]).HorizontalAlignment==HorizontalAlignment.Right,"Period totals align left, center and right.");
            Grid heatmap_=(Grid)FindNamed(card_,"TokenHeatmap");
            Border yesterday_ = null;
            foreach (var child_ in heatmap_.Children)
            {
                var cell_ = child_ as Border;
                if (cell_ != null && Object.Equals(cell_.Tag, DateTime.Today.AddDays(-1))) yesterday_ = cell_;
            }
            var large_ = new TokenUsageSnapshot { TodayCheckComplete = true };
            large_.Days[DateTime.Today.ToString("yyyy-MM-dd")] = new TokenTotals { Total=4503545, Input=4494000, Output=9545 };
            var probe_ = new QuotaCardView(new HoverAppearance { TokenExpansionLevel=2 },true,null,null,null);
            probe_.UpdateUsage(large_);
            var map_ = (Grid)FindNamed(probe_,"TokenHeatmap");
            string tip_ = null;
            foreach (Border cell_ in System.Linq.Enumerable.OfType<Border>(map_.Children))
                if (Object.Equals(cell_.Tag, DateTime.Today)) tip_ = (string)cell_.ToolTip;
            Check(tip_ != null && tip_.EndsWith("\n总计  4,503,545 Tokens\n输入  4,494,000\n输出  9,545"), "All usage fields occupy separate lines.");
            var tooltip_ = new ToolTip { Content=tip_ };
            tooltip_.Measure(new Size(280,Double.PositiveInfinity));
            var label_ = new TextBlock { Text=tip_, FontSize=tooltip_.FontSize, FontFamily=tooltip_.FontFamily };
            label_.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
            Check(label_.DesiredSize.Width+30<=280 && tooltip_.DesiredSize.Height>=label_.DesiredSize.Height,"Four lines fit within the themed tooltip including padding.");
            var mouse_ = System.Windows.Input.Mouse.PrimaryDevice;
            yesterday_.RaiseEvent(new System.Windows.Input.MouseEventArgs(mouse_,0){RoutedEvent=UIElement.MouseEnterEvent});
            presenter_.Update("codex:5h", "Codex · 五小时额度", quota_, false);
            var row_ = (Grid)FindNamed(card_,"TokenTodayRow");
            Check(Text(row_).Contains("54.3k") && Text(row_).Contains(DateTime.Today.AddDays(-1).ToString("MM-dd")), "Hover shows historical values across clock ticks.");
            yesterday_.RaiseEvent(new System.Windows.Input.MouseEventArgs(mouse_,0){RoutedEvent=UIElement.MouseLeaveEvent});
            Check(Text(row_).Contains("今日") && Text(row_).Contains("128.4k"), "Mouse leave restores today's value.");
            Check(Blocks(heatmap_).TrueForAll(x=>x.FontSize==11),"Month and weekday labels use smaller independent text.");
            refreshButton_.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(refreshedKey_ == "codex:5h", "Card refresh dispatches the current provider key.");
            presenter_.Close();
            presenter_.ShowAfterDelay("gemini:weekly", "Gemini · 周额度", quota_, false, 200, 300);
            PumpFor(380);
            Check(usageRequests_ == 1 && !Text((FrameworkElement)presenter_.Surface.Content).Contains("Token 用量"), "Gemini card never requests or presents Codex history.");
            presenter_.Close();
            presenter_.ShowAfterDelay("codex:weekly", "Codex · 周额度", quota_, false, 200, 300);
            PumpFor(380);
            card_ = (QuotaCardView)((Viewbox)presenter_.Surface.Content).Child;
            Check(card_.ExpansionLevel==2,"Closed card and other providers do not forget Codex expansion.");
            toggle_ = (Button)FindNamed(card_,"TokenExpansionToggle");
            toggle_.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); PumpFor(60);
            Check(presenter_.Surface.Height<middleHeight_,"Closing heatmap restores natural popup height.");
            Check(card_.ExpansionLevel==0 && remembered_==0 && !Text(card_).Contains("近3天"),"Third click returns to today only.");
            TextBlock dateBlock_=Blocks(card_).Find(x=>x.Name=="QuotaResetDate");
            Check(dateBlock_!=null && dateBlock_.TextWrapping==TextWrapping.NoWrap,"Date does not wrap even on narrow displays.");
            presenter_.Dispose();
            Check(!presenter_.Popup.IsOpen && !presenter_.IsPending && presenter_.Surface.Content == null, "Dispose closes and releases popup content.");
            presenter_.ShowAfterDelay("周额度", quota_, false, 0, 0);
            Check(!presenter_.IsPending, "Disposed presenter cannot reschedule hover work.");
            Console.WriteLine("PASS: " + count + " themed hover content, placement and lifecycle checks.");
            return 0;
        }
        catch (Exception exception_)
        {
            Console.Error.WriteLine("FAIL: " + exception_);
            return 1;
        }
        finally
        {
            if (presenter_ != null) presenter_.Dispose();
            application_.Shutdown();
        }
    }
}
