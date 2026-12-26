using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace CodexQuota
{
    // Both the native taskbar host and the WPF overlay use the same themed content.
    // This presenter owns only a local popup and timer; it never reads the network.
    public sealed class QuotaHoverPresenter : IDisposable
    {
        private readonly DispatcherTimer showTimer;
        private readonly DispatcherTimer leaveTimer;
        private QuotaCardView card;
        private ScrollViewer scroll;
        private Color accent = Color.FromRgb(131,184,255), reset = Color.FromRgb(180,190,200);
        private TokenUsageSnapshot usage;
        public Action OpenSettings;
        public Action<string> RefreshProvider;
        public Action RequestUsage;
        public Action<int> TokenExpansionChanged;
        public Action Closed;
        public string CurrentKey { get { return pendingKey; } }
        public ContentControl Surface { get; private set; }
        public void SetColors(Color color, Color resetColor) { accent=color;reset=resetColor; }
        public void SetUsage(TokenUsageSnapshot snapshot) {usage=snapshot;if(card!=null)card.UpdateUsage(snapshot);}
        public void SetRefreshStatus(string key,string text,bool busy){if(card!=null&&pendingKey==key)card.SetRefreshStatus(text,busy);}
        public void LeaveRing(){if(!Popup.IsOpen){Close();return;}leaveTimer.Start();}
        private void OnLeaveTimer(object sender,EventArgs e){if(!Popup.IsOpen){leaveTimer.Stop();return;} if(Surface.IsMouseOver){leaveTimer.Stop();return;}Close();}
        private string pendingKey;
        private string pendingLabel;
        private QuotaWindow pendingQuota;
        private bool pendingStale;
        private double screenX, screenY, screenScale = 1;
        private Rect ringBounds, taskbarBounds, screenBounds;
        private bool hasAnchor;
        private bool disposed;
        private bool layoutRefreshPending;
        private HoverAppearance appearance = new HoverAppearance();
        public Popup Popup { get; private set; }
        public bool IsPending { get { return pendingLabel != null && showTimer.IsEnabled; } }

        public QuotaHoverPresenter()
        {
            // AbsolutePoint also considers MenuDropAlignment and may align the
            // popup's RIGHT edge to our left edge on tablet/right-aligned systems.
            Popup = new Popup { Placement = PlacementMode.Absolute, StaysOpen = true, AllowsTransparency = true, Focusable = false };
            Surface = new ContentControl { Focusable=false, Padding=new Thickness(20,18,20,18), BorderThickness=new Thickness(1) };
            Surface.SetResourceReference(FrameworkElement.StyleProperty,"QuotaHoverCardStyle");
            Popup.Child=Surface;
            leaveTimer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(450) };leaveTimer.Tick+=OnLeaveTimer;
            Surface.MouseEnter+=delegate{leaveTimer.Stop();};Surface.MouseLeave+=delegate{LeaveRing();};
            Surface.PreviewKeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e){if(e.Key==System.Windows.Input.Key.Escape)Close();};
            Popup.Opened += OnPopupOpened;
            Surface.SizeChanged += OnPopupSizeChanged;
            Surface.SetResourceReference(Control.BackgroundProperty, "QuotaTooltipSurface");
            Surface.SetResourceReference(Control.ForegroundProperty, "QuotaTooltipText");
            UiTheme.ThemeChanged += OnThemeChanged;
            showTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(300) };
            showTimer.Tick += OnShowTimer;
        }

        public void SetAppearance(HoverAppearance hoverAppearance)
        {
            if (disposed) return;
            appearance = (hoverAppearance ?? new HoverAppearance()).Clone().Normalize();
            card=null;
            if (Popup.IsOpen) RefreshContent();
        }

        public void SetAnchor(Rect ringBoundsPhysical, Rect taskbarBoundsPhysical, Rect screenBoundsPhysical, double scale = 1)
        {
            if (hasAnchor && ringBounds == ringBoundsPhysical && taskbarBounds == taskbarBoundsPhysical && screenBounds == screenBoundsPhysical && screenScale == ValidScale(scale)) return;
            ringBounds = ringBoundsPhysical;
            taskbarBounds = taskbarBoundsPhysical;
            screenBounds = screenBoundsPhysical;
            screenScale = ValidScale(scale);
            hasAnchor = IsValidRect(ringBounds) && IsValidRect(taskbarBounds) && IsValidRect(screenBounds);
            if (!disposed && Popup.IsOpen) RefreshContent();
        }

        public void ShowAfterDelay(string label, QuotaWindow quota, bool stale, double physicalX, double physicalY, double scale = 1)
        {
            ShowAfterDelay(label, label, quota, stale, physicalX, physicalY, scale);
        }

        public void ShowAfterDelay(string key, string label, QuotaWindow quota, bool stale, double physicalX, double physicalY, double scale = 1)
        {
            if (disposed) return;
            string effectiveKey_ = key ?? label;
            bool sameCandidate_ = pendingKey == effectiveKey_;
            if (!sameCandidate_) Close();
            leaveTimer.Stop();
            pendingKey = effectiveKey_;
            pendingLabel = label;
            pendingQuota = quota;
            pendingStale = stale;
            screenX = physicalX;
            screenY = physicalY;
            if (!hasAnchor) screenScale = ValidScale(scale);
            if (Popup.IsOpen) RefreshContent();
            else if (!sameCandidate_) showTimer.Start();
        }

        public void Update(string label, QuotaWindow quota, bool stale)
        {
            Update(label, label, quota, stale);
        }

        public void Update(string key, string label, QuotaWindow quota, bool stale)
        {
            string effectiveKey_ = key ?? label;
            if (disposed || pendingKey != effectiveKey_) return;
            pendingLabel = label;
            pendingQuota = quota;
            pendingStale = stale;
            if (Popup.IsOpen) UpdateCard();
        }

        private void OnShowTimer(object sender, EventArgs eventArgs)
        {
            showTimer.Stop();
            if (disposed || pendingLabel == null) return;
            RefreshContent();
            Popup.IsOpen = true;
            if (pendingKey != null && pendingKey.StartsWith("codex",StringComparison.OrdinalIgnoreCase) && RequestUsage!=null) RequestUsage();
        }

        private void RefreshContent()
        {
            Vector popupScale_ = GetPopupScale();
            if(card==null){
                card=new QuotaCardView(appearance,appearance.ShowTokenUsage&&pendingKey!=null&&pendingKey.StartsWith("codex",StringComparison.OrdinalIgnoreCase),
                    delegate{Close();if(OpenSettings!=null)OpenSettings();},delegate{if(RefreshProvider!=null)RefreshProvider(pendingKey);},RefreshContent, delegate(int level) { appearance.TokenExpansionLevel=level; if(TokenExpansionChanged!=null)TokenExpansionChanged(level); });
                scroll=new ScrollViewer{Content=card,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};Surface.Content=scroll;
            }
            UpdateCard();
            FrameworkElement content_=card;
            // Measure the real tooltip template, including its padding and border.
            // A ScrollViewer keeps enlarged text accessible on unusually small screens.
            Surface.ApplyTemplate();
            double horizontalChrome_ = Surface.Padding.Left + Surface.Padding.Right + Surface.BorderThickness.Left + Surface.BorderThickness.Right;
            double desiredWidth_ = appearance.ContentWidth + horizontalChrome_;
            Surface.MaxWidth = hasAnchor ? Math.Max(1, Math.Min(desiredWidth_, screenBounds.Width / popupScale_.X)) : desiredWidth_;
            Surface.MaxHeight = hasAnchor ? Math.Max(1, screenBounds.Height / popupScale_.Y) : Double.PositiveInfinity;
            content_.Width = Math.Max(1, Math.Min(appearance.ContentWidth, Surface.MaxWidth - horizontalChrome_));
            content_.MaxWidth = content_.Width;
            Surface.Measure(new Size(Surface.MaxWidth, Surface.MaxHeight));
            Size measured_ = Surface.DesiredSize;
            if (hasAnchor)
            {
                Rect bounds_ = ComputePopupBounds(ringBounds, taskbarBounds, screenBounds,
                    new Size(measured_.Width * popupScale_.X, measured_.Height * popupScale_.Y), screenScale);
                Surface.MaxWidth = bounds_.Width / popupScale_.X;
                Surface.MaxHeight = bounds_.Height / popupScale_.Y;
                // A vertical scrollbar takes a small part of the available text width.
                content_.Width = Math.Max(1, Math.Min(appearance.ContentWidth, Surface.MaxWidth - horizontalChrome_ - (measured_.Height > Surface.MaxHeight ? SystemParameters.VerticalScrollBarWidth : 0)));
                content_.MaxWidth = content_.Width;
                Surface.Measure(new Size(Surface.MaxWidth, Surface.MaxHeight));
                bounds_ = ComputePopupBounds(ringBounds, taskbarBounds, screenBounds,
                    new Size(Surface.DesiredSize.Width * popupScale_.X, Surface.DesiredSize.Height * popupScale_.Y), screenScale);
                SetPhysicalOrigin(bounds_.Left, bounds_.Top);
            }
            else
            {
                SetPhysicalOrigin(screenX - 18 * popupScale_.X, screenY - (measured_.Height + 8) * popupScale_.Y);
            }
        }

        private Vector GetPopupScale()
        {
            // The native taskbar and WPF popup need not have the same DPI.
            // Before opening there is no HWND; remeasure against its real scale
            // once WPF has connected it, and after a size/DPI transition.
            PresentationSource source_ = PresentationSource.FromVisual(Surface);
            if (source_ != null && source_.CompositionTarget != null)
            {
                Matrix transform_ = source_.CompositionTarget.TransformToDevice;
                return new Vector(ValidScale(transform_.M11), ValidScale(transform_.M22));
            }
            return new Vector(screenScale, screenScale);
        }

        private void SetPhysicalOrigin(double x, double y)
        {
            // WPF's Absolute PlacementRectangle is already in physical screen
            // coordinates. Offsets, in contrast, are transformed by the popup's
            // own DPI. Keep them zero rather than dividing by the taskbar DPI.
            Popup.HorizontalOffset = 0;
            Popup.VerticalOffset = 0;
            Popup.PlacementRectangle = new Rect(x, y, 0, 0);
        }

        private void OnPopupOpened(object sender, EventArgs eventArgs)
        {
            if (!disposed && pendingLabel != null) RefreshContent();
        }

        private void OnPopupSizeChanged(object sender, SizeChangedEventArgs eventArgs)
        {
            if (disposed || !Popup.IsOpen || layoutRefreshPending) return;
            layoutRefreshPending = true;
            Popup.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                layoutRefreshPending = false;
                if (!disposed && Popup.IsOpen && pendingLabel != null) RefreshContent();
            }));
        }

        public static Rect ComputePopupBounds(Rect ring, Rect bar, Rect screen, Size popupSizePhysical, double scale)
        {
            if (!IsValidRect(screen)) return Rect.Empty;
            double gap_ = 8 * ValidScale(scale);
            double width_ = Math.Min(screen.Width, Math.Max(1, popupSizePhysical.Width));
            double height_ = Math.Min(screen.Height, Math.Max(1, popupSizePhysical.Height));
            double x_ = ring.Left + ring.Width / 2 - width_ / 2;
            double y_ = ring.Top + ring.Height / 2 - height_ / 2;
            if (bar.Width >= bar.Height)
            {
                if (Math.Abs(bar.Top - screen.Top) <= Math.Abs(screen.Bottom - bar.Bottom))
                {
                    y_ = Math.Max(bar.Bottom, ring.Bottom) + gap_;
                    height_ = Math.Min(height_, Math.Max(1, screen.Bottom - y_));
                }
                else
                {
                    double edge_ = Math.Min(bar.Top, ring.Top) - gap_;
                    height_ = Math.Min(height_, Math.Max(1, edge_ - screen.Top));
                    y_ = edge_ - height_;
                }
            }
            else
            {
                if (Math.Abs(bar.Left - screen.Left) <= Math.Abs(screen.Right - bar.Right))
                {
                    x_ = Math.Max(bar.Right, ring.Right) + gap_;
                    width_ = Math.Min(width_, Math.Max(1, screen.Right - x_));
                }
                else
                {
                    double edge_ = Math.Min(bar.Left, ring.Left) - gap_;
                    width_ = Math.Min(width_, Math.Max(1, edge_ - screen.Left));
                    x_ = edge_ - width_;
                }
            }
            x_ = Math.Max(screen.Left, Math.Min(screen.Right - width_, x_));
            y_ = Math.Max(screen.Top, Math.Min(screen.Bottom - height_, y_));
            return new Rect(x_, y_, width_, height_);
        }

        private static double ValidScale(double scale)
        {
            return Double.IsNaN(scale) || Double.IsInfinity(scale) || scale <= 0 ? 1 : scale;
        }

        private static bool IsValidRect(Rect bounds)
        {
            return !bounds.IsEmpty && bounds.Width > 0 && bounds.Height > 0 && !Double.IsInfinity(bounds.Width) && !Double.IsInfinity(bounds.Height) && !Double.IsNaN(bounds.X) && !Double.IsNaN(bounds.Y);
        }

        private void OnThemeChanged()
        {
            if (disposed) return;
            // A native-host tooltip has no WPF placement target/logical ancestor.
            // Explicitly refresh its values because resource invalidation does not
            // reach a detached popup when Application.Resources entries change.
            Surface.Background = (System.Windows.Media.Brush)Application.Current.Resources["QuotaTooltipSurface"];
            Surface.Foreground = (System.Windows.Media.Brush)Application.Current.Resources["QuotaTooltipText"];
            Surface.BorderBrush = (System.Windows.Media.Brush)Application.Current.Resources["QuotaTooltipBorder"];
            if (Popup.IsOpen) { card=null; RefreshContent(); }
        }

        public void Close()
        {
            showTimer.Stop(); leaveTimer.Stop();
            bool wasOpen_=Popup.IsOpen; Popup.IsOpen = false; card=null;scroll=null;
            pendingKey = null;
            pendingLabel = null;
            pendingQuota = null;
            Surface.Content = null;
            if(wasOpen_&&Closed!=null)Closed();
        }

        public void Dispose()
        {
            if (disposed) return;
            Close();
            showTimer.Tick -= OnShowTimer; leaveTimer.Tick-=OnLeaveTimer;
            UiTheme.ThemeChanged -= OnThemeChanged;
            Popup.Opened -= OnPopupOpened;
            Surface.SizeChanged -= OnPopupSizeChanged;
            Surface.Content = null;
            disposed = true;
        }

        private void UpdateCard(){if(card==null)return;card.Update(pendingLabel,pendingQuota,pendingStale,DateTimeOffset.UtcNow,accent,reset);card.UpdateUsage(usage);}
        public static FrameworkElement BuildContent(string label, QuotaWindow quota, bool stale, DateTimeOffset now, HoverAppearance hoverAppearance = null)
        {
            var view_=new QuotaCardView((hoverAppearance??new HoverAppearance()).Clone().Normalize(),(hoverAppearance==null||hoverAppearance.ShowTokenUsage)&&label.StartsWith("Codex",StringComparison.OrdinalIgnoreCase),null,null,null);
            view_.Update(label,quota,stale,now,Color.FromRgb(131,184,255),Color.FromRgb(180,190,200));return view_;
        }
    }
}
