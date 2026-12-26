using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CodexQuota
{
    public sealed class QuotaCardView : StackPanel
    {
        private readonly TextBlock heading, value, date, clock, fraction, countdown, status, usageLabel, today, refreshStatus;
        private readonly RingControl ring;
        private readonly StackPanel history;
        private readonly Button toggle, refresh;
        private readonly System.Windows.Shapes.Path toggleIcon;
        private string lastLabel; private QuotaWindow lastQuota; private bool lastStale;
        private readonly Action layoutChanged;
        private readonly HoverAppearance appearance;
        private TokenUsageSnapshot usage;
        private DateTime usageDate;
        private int expansionLevel;
        private readonly Action<int> expansionChanged;
        private Color accent;
        public int ExpansionLevel { get { return expansionLevel; } }
        public void SetExpansionLevel(int value)
        {
            int level_ = Math.Max(0, Math.Min(2, value));
            if (history == null || expansionLevel == level_) return;
            expansionLevel = level_;
            history.Visibility = level_ == 0 ? Visibility.Collapsed : Visibility.Visible;
            UpdateUsage(usage, true);
            UpdateExpansionButton();
            if (layoutChanged != null) layoutChanged();
        }
        public QuotaCardView(HoverAppearance appearance, bool showUsage, Action settings, Action refreshAction, Action layoutChanged, Action<int> expansionChanged = null)
        {
            this.expansionChanged = expansionChanged;
            expansionLevel = showUsage ? appearance.TokenExpansionLevel : 0;
            this.appearance=appearance; this.layoutChanged=layoutChanged; Width=appearance.ContentWidth; MaxWidth=Width;
            UseLayoutRounding=true; SnapsToDevicePixels=true;
            Grid header_=new Grid(); header_.ColumnDefinitions.Add(new ColumnDefinition()); header_.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            StackPanel left_=new StackPanel{VerticalAlignment=VerticalAlignment.Center}; heading=Text("",appearance.TitleFontSize,false); heading.Name="QuotaHoverHeading";heading.FontWeight=FontWeights.SemiBold;left_.Children.Add(heading);
            value=Text("",appearance.ValueFontSize,false);value.Name="QuotaHoverRemaining";value.FontWeight=FontWeights.Bold;value.Margin=new Thickness(0,3,0,0);left_.Children.Add(value);header_.Children.Add(left_);
            ring=new RingControl{Width=60,Height=60,CenterDisplay="None",ShowResetRing=true,ResetRingPlacement="Inner",Margin=new Thickness(10,0,0,0),TrackOpacity=.35};ring.Visibility=appearance.ShowCardRing?Visibility.Visible:Visibility.Collapsed;Grid.SetColumn(ring,1);header_.Children.Add(ring);Children.Add(header_);Line();
            Grid grid_=new Grid();grid_.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.3,GridUnitType.Star)});grid_.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});for(int i_=0;i_<3;i_++)grid_.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            Put(grid_,Text("下次重置",appearance.DetailFontSize,true),0,0);Put(grid_,Text("距重置",appearance.DetailFontSize,true),0,1);
            date=Text("",appearance.DetailFontSize,false);date.Name="QuotaResetDate";date.TextWrapping=TextWrapping.NoWrap;date.TextTrimming=TextTrimming.CharacterEllipsis;date.SizeChanged+=delegate{FitDate();};fraction=Text("",appearance.DetailFontSize,false);Put(grid_,date,1,0);Put(grid_,fraction,1,1);
            double clockSize_=Math.Min(appearance.ValueFontSize,Math.Max(14,appearance.ContentWidth/14));clock=Text("",clockSize_,false);countdown=Text("",clockSize_,false);foreach(var block_ in new[]{clock,countdown}){block_.FontFamily=new FontFamily("Consolas");block_.FontWeight=FontWeights.SemiBold;}
            countdown.TextWrapping=TextWrapping.NoWrap;countdown.TextTrimming=TextTrimming.CharacterEllipsis;countdown.SizeChanged+=delegate{FitCountdown();};Put(grid_,clock,2,0);Put(grid_,countdown,2,1);Children.Add(grid_);status=Text("",appearance.DetailFontSize,true);status.Margin=new Thickness(0,6,0,0);Children.Add(status);
            if (showUsage)
            {
                Line();
                Grid token_ = new Grid { Name="TokenTodayRow", Margin=new Thickness(0,3,0,0) };
                token_.ColumnDefinitions.Add(new ColumnDefinition());
                token_.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
                usageLabel=Text("Token 用量（今日）",appearance.DetailFontSize,false);token_.Children.Add(usageLabel);
                today=Text("--",appearance.DetailFontSize,false);today.TextAlignment=TextAlignment.Right;Grid.SetColumn(today,1);token_.Children.Add(today);
                Children.Add(token_);
                history=new StackPanel{Visibility=expansionLevel==0?Visibility.Collapsed:Visibility.Visible,Margin=new Thickness(0,14,0,0)};Children.Add(history);
            }
            Line(9,4);
            Grid footer_ = new Grid { Name="QuotaCardFooter" };
            footer_.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
            footer_.ColumnDefinitions.Add(new ColumnDefinition());
            footer_.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
            if (showUsage)
            {
                toggle=IconButton("TokenExpansionToggle", "", "M4,6 H20", out toggleIcon);
                toggleIcon.Width=toggleIcon.Height=12;toggleIcon.StrokeThickness=1.25;
                toggle.Click+=delegate { SetExpansionLevel((expansionLevel+1)%3);if(this.expansionChanged!=null)this.expansionChanged(expansionLevel); };
                footer_.Children.Add(toggle);UpdateExpansionButton();
            }
            refreshStatus=Text("",Math.Max(10,appearance.DetailFontSize-2),true);refreshStatus.TextAlignment=TextAlignment.Right;refreshStatus.TextWrapping=TextWrapping.NoWrap;refreshStatus.TextTrimming=TextTrimming.CharacterEllipsis;refreshStatus.VerticalAlignment=VerticalAlignment.Center;refreshStatus.Margin=new Thickness(6,0,8,0);Grid.SetColumn(refreshStatus,1);footer_.Children.Add(refreshStatus);
            StackPanel actions_=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right };
            System.Windows.Shapes.Path icon_;
            Button settings_=IconButton("QuotaSettingsButton","设置","M9.5,3 L14.5,3 L15.2,6 L17.2,7.2 L20.1,6.3 L22.5,10.5 L20.2,12 L20.2,14 L22.5,15.5 L20.1,19.7 L17.2,18.8 L15.2,20 L14.5,23 L9.5,23 L8.8,20 L6.8,18.8 L3.9,19.7 L1.5,15.5 L3.8,14 L3.8,12 L1.5,10.5 L3.9,6.3 L6.8,7.2 L8.8,6 Z M15.5,13 A3.5,3.5 0 1 1 8.5,13 A3.5,3.5 0 1 1 15.5,13",out icon_);
            settings_.Click+=delegate{if(settings!=null)settings();};actions_.Children.Add(settings_);
            refresh=IconButton("QuotaRefreshButton","立即刷新","M20,11 A8,8 0 0 0 6.3,5.3 L3,9 M3,3 V9 H9 M4,13 A8,8 0 0 0 17.7,18.7 L21,15 M15,15 H21 V21",out icon_);
            refresh.Click+=delegate{if(refreshAction!=null)refreshAction();};actions_.Children.Add(refresh);
            Grid.SetColumn(actions_,2);footer_.Children.Add(actions_);Children.Add(footer_);
        }
        private static TextBlock Text(string text,double size,bool secondary){var t_=new TextBlock{Text=text,FontSize=size,TextWrapping=TextWrapping.Wrap,FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI")};t_.SetResourceReference(TextBlock.ForegroundProperty,secondary?"QuotaTooltipSecondary":"QuotaTooltipText");return t_;}
        private static Button IconButton(string name,string label,string geometry,out System.Windows.Shapes.Path icon)
        {
            var b_=new Button { Name=name,Width=30,Height=28,Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0),Cursor=System.Windows.Input.Cursors.Hand,Focusable=false,ToolTip=label,HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(b_,label);
            var template_=new ControlTemplate(typeof(Button));var border_=new FrameworkElementFactory(typeof(Border));border_.Name="ActionSurface";border_.SetValue(Border.CornerRadiusProperty,new CornerRadius(5));border_.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});
            var presenter_=new FrameworkElementFactory(typeof(ContentPresenter));presenter_.SetValue(ContentPresenter.HorizontalAlignmentProperty,HorizontalAlignment.Center);presenter_.SetValue(ContentPresenter.VerticalAlignmentProperty,VerticalAlignment.Center);border_.AppendChild(presenter_);template_.VisualTree=border_;
            var hover_=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};hover_.Setters.Add(new Setter(Border.BackgroundProperty,new DynamicResourceExtension("QuotaHover"),"ActionSurface"));template_.Triggers.Add(hover_);
            var disabled_=new Trigger{Property=UIElement.IsEnabledProperty,Value=false};disabled_.Setters.Add(new Setter(UIElement.OpacityProperty,0.45));template_.Triggers.Add(disabled_);b_.Template=template_;
            icon=new System.Windows.Shapes.Path { Data=Geometry.Parse(geometry),Width=16,Height=16,Stretch=Stretch.Uniform,StrokeThickness=1.4,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round };
            icon.SetResourceReference(Shape.StrokeProperty,"QuotaTooltipSecondary");
            b_.Content=icon;return b_;
        }
        private void UpdateExpansionButton()
        {
            if(toggle==null)return;
            // Fixed 24-unit icon canvas, with the active level distinguished by the line count.
            toggleIcon.Data=Geometry.Parse(expansionLevel==0?"M3,3 H21 V21 H3 Z M6,8 H18":expansionLevel==1?"M3,3 H21 V21 H3 Z M6,8 H18 M6,13 H18":"M3,3 H21 V21 H3 Z M6,8 H18 M6,12 H18 M6,16 H18");
            string current_=new[]{"今日","近3/7/30天","完整热力图"}[expansionLevel];
            string next_=new[]{"近3/7/30天","完整热力图","今日"}[expansionLevel];
            toggle.ToolTip="当前："+current_+"；切换至："+next_;
            System.Windows.Automation.AutomationProperties.SetName(toggle,"切换 Token 详情："+current_+" → "+next_);
        }
        private void Line(double top=13,double bottom=15){var line_=new Border{Height=1,Opacity=.65,Margin=new Thickness(0,top,0,bottom)};line_.SetResourceReference(Border.BackgroundProperty,"QuotaTooltipBorder");Children.Add(line_);}
        private static void Put(Grid grid,TextBlock block,int row,int col){block.Margin=new Thickness(col==0?0:6,row==0?0:5,col==0?6:0,0);block.TextAlignment=col==0?TextAlignment.Left:TextAlignment.Right;Grid.SetRow(block,row);Grid.SetColumn(block,col);grid.Children.Add(block);}
        private void FitDate()
        {
            if (date.ActualWidth <= 0 || String.IsNullOrEmpty(date.Text)) return;
            var measured_ = new FormattedText(date.Text, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                new Typeface(date.FontFamily, date.FontStyle, date.FontWeight, date.FontStretch), appearance.DetailFontSize, Brushes.Black, VisualTreeHelper.GetDpi(date).PixelsPerDip);
            date.FontSize = Math.Max(9, Math.Min(appearance.DetailFontSize, appearance.DetailFontSize * date.ActualWidth / Math.Max(1, measured_.WidthIncludingTrailingWhitespace)));
        }
        private void FitCountdown()
        {
            if(countdown.ActualWidth<=0 || String.IsNullOrEmpty(countdown.Text))return;
            double size_=Math.Min(appearance.ValueFontSize,Math.Max(14,appearance.ContentWidth/14));
            var measured_=new FormattedText(countdown.Text,CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,
                new Typeface(countdown.FontFamily,countdown.FontStyle,countdown.FontWeight,countdown.FontStretch),size_,Brushes.Black,VisualTreeHelper.GetDpi(countdown).PixelsPerDip);
            countdown.FontSize=Math.Max(9,Math.Min(size_,size_*countdown.ActualWidth/Math.Max(1,measured_.WidthIncludingTrailingWhitespace)));
        }
        public static string ResetDate(DateTime reset, DateTime now)
        {
            if (reset.Year != now.Year) return reset.ToString("yyyy年MM月dd日 ddd", CultureInfo.GetCultureInfo("zh-CN"));
            if (reset.Date == now.Date) return "今天";
            if ((reset.Date - now.Date).Days == 1) return "明天";
            return reset.ToString("MM月dd日 ddd", CultureInfo.GetCultureInfo("zh-CN"));
        }

        private void ShowUsageDay(DateTime day)
        {
            bool current_ = day == usageDate;
            usageLabel.Text = current_ ? "Token 用量（今日）" : "Token 用量（" + day.ToString(day.Year == usageDate.Year ? "MM-dd" : "yyyy-MM-dd", CultureInfo.InvariantCulture) + "）";
            today.Text = usage == null ? "读取中…" : usage.At(day) != null ? usage.TodaySum(day)
                : !current_ ? "无记录" : usage.TodayCheckComplete ? "本机暂无记录" : "日志不可用";
        }

        private static string FormatDayTip(DateTime day, TokenTotals totals)
        {
            string date_ = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (totals == null) return date_ + "\n无可用记录";
            return String.Format(CultureInfo.InvariantCulture,
                "{0}\n总计  {1:N0} Tokens\n输入  {2:N0}\n输出  {3:N0}",
                date_, totals.Total, totals.Input, totals.Output);
        }

        private void OnDayEnter(object sender, System.Windows.Input.MouseEventArgs args)
        {
            ShowUsageDay((DateTime)((Border)sender).Tag);
        }

        private void OnDayLeave(object sender, System.Windows.Input.MouseEventArgs args)
        {
            ShowUsageDay(usageDate);
        }

        public static string FormatCountdown(TimeSpan elapsed)
        {
            long seconds_ = (long)Math.Max(0, Math.Ceiling(elapsed.TotalSeconds));
            string days_ = seconds_ >= 86400 ? (seconds_ / 86400).ToString(CultureInfo.InvariantCulture) + "-" : "";
            return days_ + ((seconds_ / 3600) % 24).ToString("00", CultureInfo.InvariantCulture) + ":" + ((seconds_ / 60) % 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (seconds_ % 60).ToString("00", CultureInfo.InvariantCulture);
        }
        public void Update(string label,QuotaWindow quota,bool stale,DateTimeOffset now,Color color,Color resetColor)
        {
            if(lastLabel!=label||!Object.ReferenceEquals(lastQuota,quota)||lastStale!=stale){ lastLabel=label;lastQuota=quota;lastStale=stale;heading.Text=label;value.Text=quota==null?"额度未知":quota.RemainingPercent.ToString("0.#",CultureInfo.InvariantCulture)+"%";if(quota!=null){var suffix_=new Run("  剩余"){FontSize=appearance.DetailFontSize,FontWeight=FontWeights.Normal};suffix_.SetResourceReference(TextElement.ForegroundProperty,"QuotaTooltipSecondary");value.Inlines.Add(suffix_);}}
            accent=color;ring.Quota=quota;ring.IsStale=stale;ring.RemainingColor=color;ring.ResetColor=resetColor;ring.NowUtc=now;ring.InvalidateVisual();
            bool known_=quota!=null&&quota.ResetsAt.HasValue;double? f_=QuotaDisplayFormatter.TimeRemainingFraction(quota,now);string dateText_=known_?ResetDate(quota.ResetsAt.Value.LocalDateTime,now.LocalDateTime):"重置时间未知";if(date.Text!=dateText_){date.Text=dateText_;FitDate();}if(known_ && !Object.Equals(date.Tag,quota.ResetsAt.Value)){date.Tag=quota.ResetsAt.Value;date.ToolTip=quota.ResetsAt.Value.LocalDateTime.ToString("yyyy年MM月dd日 ddd",CultureInfo.GetCultureInfo("zh-CN"));}else if(!known_){date.Tag=null;date.ToolTip=null;}clock.Text=known_?quota.ResetsAt.Value.ToLocalTime().ToString("HH:mm:ss"):"--:--:--";string remaining_=known_?FormatCountdown(quota.ResetsAt.Value-now):"--:--:--";if(countdown.Text!=remaining_){bool fit_=countdown.Text.Length!=remaining_.Length;countdown.Text=remaining_;if(fit_)FitCountdown();}fraction.Text="时间剩余 "+(f_.HasValue?(f_.Value*100).ToString("0.#")+"%":"--");
            status.Text=(stale?"数据已过期 · 等待刷新  ":"")+(known_&&quota.ResetsAt.Value<=now?"等待服务器确认":quota!=null&&!known_?"未提供重置时间":"");status.Visibility=String.IsNullOrEmpty(status.Text)?Visibility.Collapsed:Visibility.Visible;
        }
        public void SetRefreshStatus(string text,bool busy)
        {
            refresh.ToolTip=text;System.Windows.Automation.AutomationProperties.SetName(refresh,text);
            refresh.IsEnabled=!busy;refreshStatus.Text=text.Contains("立即刷新")?"":text;
        }
        public void UpdateUsage(TokenUsageSnapshot snapshot, bool force=false)
        {
            if(today==null)return;
            DateTime day_=snapshot==null?DateTime.Today:snapshot.DayAt(DateTimeOffset.UtcNow);
            bool changed_=!Object.ReferenceEquals(snapshot,usage)||usageDate!=day_;
            if(!changed_&&!force)return;
            usage=snapshot;usageDate=day_;
            ShowUsageDay(day_);
            history.Children.Clear();
            if(expansionLevel==0)return;
            Grid totals_=new Grid { Name="TokenPeriodTotals" };
            for(int i_=0;i_<3;i_++){
                totals_.ColumnDefinitions.Add(new ColumnDefinition());var panel_=new StackPanel{HorizontalAlignment=i_==0?HorizontalAlignment.Left:i_==1?HorizontalAlignment.Center:HorizontalAlignment.Right};int days_=new[]{3,7,30}[i_];
                var label_=Text("近"+days_+"天",appearance.DetailFontSize,true);label_.TextAlignment=i_==0?TextAlignment.Left:i_==1?TextAlignment.Center:TextAlignment.Right;panel_.Children.Add(label_);
                var t_=Text(snapshot==null?"--":snapshot.Sum(day_,days_),appearance.DetailFontSize+3,false);t_.FontWeight=FontWeights.SemiBold;t_.TextAlignment=label_.TextAlignment;panel_.Children.Add(t_);Grid.SetColumn(panel_,i_);totals_.Children.Add(panel_);
            }
            history.Children.Add(totals_);
            if(expansionLevel==1)return;
            var heat_=new Grid { Name="TokenHeatmap", Margin=new Thickness(0,16,0,0) };heat_.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(appearance.HeatmapFontSize+8)});DateTime start_=day_.AddDays(-89);DateTime monday_=start_.AddDays(-((int)start_.DayOfWeek+6)%7);int weeks_=(int)((day_-monday_).TotalDays/7)+1;for(int i_=0;i_<weeks_;i_++)heat_.ColumnDefinitions.Add(new ColumnDefinition());for(int i_=0;i_<8;i_++)heat_.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});double cell_=Math.Max(5,Math.Min(24,(appearance.ContentWidth-appearance.HeatmapFontSize-8)/weeks_-4));
            long[] levels_=snapshot==null?new long[0]:snapshot.Days.Values.Where(x=>x.Total>0).Select(x=>x.Total).OrderBy(x=>x).ToArray();for(int i_=0;i_<7;i_+=2){var t_=Text(new[]{"一","三","五","日"}[i_/2],appearance.HeatmapFontSize,true);t_.VerticalAlignment=VerticalAlignment.Center;Grid.SetRow(t_,i_+1);heat_.Children.Add(t_);}for(int w_=0;w_<weeks_;w_++){DateTime week_=monday_.AddDays(w_*7);if(w_==0||week_.AddDays(6).Month!=week_.AddDays(-1).Month){var m_=Text(week_.AddDays(6).Month+"月",appearance.HeatmapFontSize,true);m_.TextWrapping=TextWrapping.NoWrap;Grid.SetColumn(m_,w_+1);Grid.SetColumnSpan(m_,Math.Min(3,weeks_-w_));heat_.Children.Add(m_);}for(int d_=0;d_<7;d_++){DateTime dt_=week_.AddDays(d_);if(dt_<start_||dt_>day_)continue;TokenTotals n_=snapshot==null?null:snapshot.At(dt_);int level_=n_==null||n_.Total==0?0:Math.Min(4,1+4*Array.BinarySearch(levels_,n_.Total)/Math.Max(1,levels_.Length));var b_=new Border{Width=cell_,Height=cell_,Margin=new Thickness(2),CornerRadius=new CornerRadius(2),HorizontalAlignment=HorizontalAlignment.Center,Opacity=n_==null?.35:1};b_.SetResourceReference(Border.BackgroundProperty,"QuotaTooltipBorder");if(level_>0)b_.Background=new SolidColorBrush(Color.FromArgb((byte)(55+level_*50),accent.R,accent.G,accent.B));if(dt_==day_){b_.BorderThickness=new Thickness(1);b_.SetResourceReference(Border.BorderBrushProperty,"QuotaTooltipText");}b_.Tag=dt_;b_.MouseEnter+=OnDayEnter;b_.MouseLeave+=OnDayLeave;b_.ToolTip=FormatDayTip(dt_,n_);Grid.SetRow(b_,d_+1);Grid.SetColumn(b_,w_+1);heat_.Children.Add(b_);}}history.Children.Add(heat_);
        }
    }
}
