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
        private readonly TextBlock heading, value, date, clock, fraction, countdown, status, today, usageCheck;
        private readonly RingControl ring;
        private readonly StackPanel history;
        private readonly Button toggle, refresh;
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
            value=Text("",appearance.ValueFontSize,false);value.Name="QuotaHoverRemaining";value.FontWeight=FontWeights.Bold;value.Margin=new Thickness(0,6,0,0);left_.Children.Add(value);header_.Children.Add(left_);
            ring=new RingControl{Width=72,Height=72,CenterDisplay="None",ShowResetRing=true,ResetRingPlacement="Inner",Margin=new Thickness(10,0,0,0),TrackOpacity=.35};ring.Visibility=appearance.ShowCardRing?Visibility.Visible:Visibility.Collapsed;Grid.SetColumn(ring,1);header_.Children.Add(ring);Children.Add(header_);Line();
            Grid grid_=new Grid();grid_.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.3,GridUnitType.Star)});grid_.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});for(int i_=0;i_<3;i_++)grid_.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            Put(grid_,Text("下次重置",appearance.DetailFontSize,true),0,0);Put(grid_,Text("距重置",appearance.DetailFontSize,true),0,1);
            date=Text("",appearance.DetailFontSize,false);date.Name="QuotaResetDate";date.TextWrapping=TextWrapping.NoWrap;date.TextTrimming=TextTrimming.CharacterEllipsis;date.SizeChanged+=delegate{FitDate();};fraction=Text("",appearance.DetailFontSize,false);Put(grid_,date,1,0);Put(grid_,fraction,1,1);
            double clockSize_=Math.Min(appearance.ValueFontSize,Math.Max(14,appearance.ContentWidth/14));clock=Text("",clockSize_,false);countdown=Text("",clockSize_,false);foreach(var block_ in new[]{clock,countdown}){block_.FontFamily=new FontFamily("Consolas");block_.FontWeight=FontWeights.SemiBold;}
            Put(grid_,clock,2,0);Put(grid_,countdown,2,1);Children.Add(grid_);status=Text("",appearance.DetailFontSize,true);status.Margin=new Thickness(0,6,0,0);Children.Add(status);
            if(showUsage){Line();Grid token_=new Grid();token_.ColumnDefinitions.Add(new ColumnDefinition());token_.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});token_.Children.Add(Text("Token 用量（今日）",appearance.DetailFontSize,false));today=Text("--  ⌄",appearance.DetailFontSize,false);Grid.SetColumn(today,1);token_.Children.Add(today);toggle=ActionButton(token_);toggle.Name="TokenExpansionToggle";toggle.HorizontalContentAlignment=HorizontalAlignment.Stretch;toggle.ToolTip="点击切换：今日 → 近3/7/30天 → 热力图 → 今日";toggle.Click+=delegate{SetExpansionLevel((expansionLevel+1)%3);if(this.expansionChanged!=null)this.expansionChanged(expansionLevel);};Children.Add(toggle);usageCheck=Text("每日核对 · 本机缓存",Math.Max(10,appearance.DetailFontSize-2),true);usageCheck.Margin=new Thickness(0,2,0,0);Children.Add(usageCheck);history=new StackPanel{Visibility=expansionLevel==0?Visibility.Collapsed:Visibility.Visible,Margin=new Thickness(0,14,0,0)};Children.Add(history);}
            Line();Grid footer_=new Grid();footer_.ColumnDefinitions.Add(new ColumnDefinition());footer_.ColumnDefinitions.Add(new ColumnDefinition());Button settings_=ActionButton("⚙  设置");settings_.HorizontalAlignment=HorizontalAlignment.Left;settings_.Click+=delegate{if(settings!=null)settings();};footer_.Children.Add(settings_);refresh=ActionButton("↻  立即刷新");refresh.HorizontalAlignment=HorizontalAlignment.Right;refresh.Click+=delegate{if(refreshAction!=null)refreshAction();};Grid.SetColumn(refresh,1);footer_.Children.Add(refresh);Children.Add(footer_);
        }
        private static TextBlock Text(string text,double size,bool secondary){var t_=new TextBlock{Text=text,FontSize=size,TextWrapping=TextWrapping.Wrap,FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI")};t_.SetResourceReference(TextBlock.ForegroundProperty,secondary?"QuotaTooltipSecondary":"QuotaTooltipText");return t_;}
        private static Button ActionButton(object content){var b_=new Button{Content=content,Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0,5,0,5),Cursor=System.Windows.Input.Cursors.Hand,Focusable=false,FontSize=13};
            var template_=new ControlTemplate(typeof(Button));var border_=new FrameworkElementFactory(typeof(Border));border_.Name="ActionSurface";border_.SetValue(Border.CornerRadiusProperty,new CornerRadius(5));border_.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});var presenter_=new FrameworkElementFactory(typeof(ContentPresenter));presenter_.SetValue(ContentPresenter.MarginProperty,new Thickness(0,5,0,5));presenter_.SetValue(ContentPresenter.HorizontalAlignmentProperty,HorizontalAlignment.Stretch);border_.AppendChild(presenter_);template_.VisualTree=border_;var trigger_=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};trigger_.Setters.Add(new Setter(Border.BackgroundProperty,new DynamicResourceExtension("QuotaHover"),"ActionSurface"));template_.Triggers.Add(trigger_);b_.Template=template_;b_.SetResourceReference(Control.ForegroundProperty,"QuotaTooltipSecondary");return b_;}
        private void Line(){var line_=new Border{Height=1,Opacity=.65,Margin=new Thickness(0,17,0,15)};line_.SetResourceReference(Border.BackgroundProperty,"QuotaTooltipBorder");Children.Add(line_);}
        private static void Put(Grid grid,TextBlock block,int row,int col){block.Margin=new Thickness(col==0?0:6,row==0?0:5,col==0?6:0,0);block.TextAlignment=col==0?TextAlignment.Left:TextAlignment.Right;Grid.SetRow(block,row);Grid.SetColumn(block,col);grid.Children.Add(block);}
        private void FitDate()
        {
            if (date.ActualWidth <= 0 || String.IsNullOrEmpty(date.Text)) return;
            var measured_ = new FormattedText(date.Text, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                new Typeface(date.FontFamily, date.FontStyle, date.FontWeight, date.FontStretch), appearance.DetailFontSize, Brushes.Black, VisualTreeHelper.GetDpi(date).PixelsPerDip);
            date.FontSize = Math.Max(9, Math.Min(appearance.DetailFontSize, appearance.DetailFontSize * date.ActualWidth / Math.Max(1, measured_.WidthIncludingTrailingWhitespace)));
        }
        public static string FormatCountdown(TimeSpan elapsed){long seconds_=(long)Math.Max(0,Math.Ceiling(elapsed.TotalSeconds));return (seconds_/3600).ToString("00",CultureInfo.InvariantCulture)+":"+((seconds_/60)%60).ToString("00")+":"+(seconds_%60).ToString("00");}
        public void Update(string label,QuotaWindow quota,bool stale,DateTimeOffset now,Color color,Color resetColor)
        {
            if(lastLabel!=label||!Object.ReferenceEquals(lastQuota,quota)||lastStale!=stale){ lastLabel=label;lastQuota=quota;lastStale=stale;heading.Text=label;value.Text=quota==null?"额度未知":quota.RemainingPercent.ToString("0.#",CultureInfo.InvariantCulture)+"%";if(quota!=null){var suffix_=new Run("  剩余"){FontSize=appearance.DetailFontSize,FontWeight=FontWeights.Normal};suffix_.SetResourceReference(TextElement.ForegroundProperty,"QuotaTooltipSecondary");value.Inlines.Add(suffix_);}}
            accent=color;ring.Quota=quota;ring.IsStale=stale;ring.RemainingColor=color;ring.ResetColor=resetColor;ring.NowUtc=now;ring.InvalidateVisual();
            bool known_=quota!=null&&quota.ResetsAt.HasValue;double? f_=QuotaDisplayFormatter.TimeRemainingFraction(quota,now);string dateText_=known_?quota.ResetsAt.Value.ToLocalTime().ToString("yyyy年MM月dd日 ddd",CultureInfo.GetCultureInfo("zh-CN")):"重置时间未知";if(date.Text!=dateText_){date.Text=dateText_;date.ToolTip=dateText_;FitDate();}clock.Text=known_?quota.ResetsAt.Value.ToLocalTime().ToString("HH:mm:ss"):"--:--:--";countdown.Text=known_?FormatCountdown(quota.ResetsAt.Value-now):"--:--:--";fraction.Text="时间剩余 "+(f_.HasValue?(f_.Value*100).ToString("0.#")+"%":"--");
            status.Text=(stale?"数据已过期 · 等待刷新  ":"")+(known_&&quota.ResetsAt.Value<=now?"等待服务器确认":quota!=null&&!known_?"未提供重置时间":"");status.Visibility=String.IsNullOrEmpty(status.Text)?Visibility.Collapsed:Visibility.Visible;
        }
        public void SetRefreshStatus(string text,bool busy){refresh.Content=text;refresh.IsEnabled=!busy;}
        public void UpdateUsage(TokenUsageSnapshot snapshot, bool force=false)
        {
            if(today==null)return;
            DateTime day_=DateTime.Today;
            bool changed_=!Object.ReferenceEquals(snapshot,usage)||usageDate!=day_;
            if(!changed_&&!force)return;
            usage=snapshot;usageDate=day_;
            DateTimeOffset? checked_=snapshot==null?null:snapshot.LastTodayCheckedAt??snapshot.LastCheckedAt;
            usageCheck.Text=checked_.HasValue?"上次核对："+checked_.Value.ToLocalTime().ToString("MM-dd HH:mm")+(snapshot.TodayCheckComplete?"":" · 记录可能不完整"):"本机缓存 · 等待读取";
            today.Text=(snapshot==null?"读取中…":snapshot.TodaySum(day_))+(expansionLevel==2?"  ⌃":"  ⌄");
            history.Children.Clear();
            if(expansionLevel==0)return;
            Grid totals_=new Grid { Name="TokenPeriodTotals" };
            for(int i_=0;i_<3;i_++){
                totals_.ColumnDefinitions.Add(new ColumnDefinition());var panel_=new StackPanel();int days_=new[]{3,7,30}[i_];
                panel_.Children.Add(Text("近"+days_+"天",appearance.DetailFontSize,true));
                var t_=Text(snapshot==null?"--":snapshot.Sum(day_,days_),appearance.DetailFontSize+3,false);t_.FontWeight=FontWeights.SemiBold;panel_.Children.Add(t_);Grid.SetColumn(panel_,i_);totals_.Children.Add(panel_);
            }
            history.Children.Add(totals_);
            if(expansionLevel==1)return;
            var heat_=new Grid { Name="TokenHeatmap", Margin=new Thickness(0,16,0,0) };heat_.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(18)});DateTime start_=day_.AddDays(-89);DateTime monday_=start_.AddDays(-((int)start_.DayOfWeek+6)%7);int weeks_=(int)((day_-monday_).TotalDays/7)+1;for(int i_=0;i_<weeks_;i_++)heat_.ColumnDefinitions.Add(new ColumnDefinition());for(int i_=0;i_<8;i_++)heat_.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});double cell_=Math.Max(5,Math.Min(18,(appearance.ContentWidth-20)/weeks_-3));
            long[] levels_=snapshot==null?new long[0]:snapshot.Days.Values.Where(x=>x.Total>0).Select(x=>x.Total).OrderBy(x=>x).ToArray();for(int i_=0;i_<7;i_+=2){var t_=Text(new[]{"一","三","五","日"}[i_/2],10,true);Grid.SetRow(t_,i_+1);heat_.Children.Add(t_);}for(int w_=0;w_<weeks_;w_++){DateTime week_=monday_.AddDays(w_*7);if(w_==0||week_.AddDays(6).Month!=week_.AddDays(-1).Month){var m_=Text(week_.AddDays(6).Month+"月",10,true);m_.TextWrapping=TextWrapping.NoWrap;Grid.SetColumn(m_,w_+1);Grid.SetColumnSpan(m_,Math.Min(3,weeks_-w_));heat_.Children.Add(m_);}for(int d_=0;d_<7;d_++){DateTime dt_=week_.AddDays(d_);if(dt_<start_||dt_>day_)continue;TokenTotals n_=snapshot==null?null:snapshot.At(dt_);int level_=n_==null||n_.Total==0?0:Math.Min(4,1+4*Array.BinarySearch(levels_,n_.Total)/Math.Max(1,levels_.Length));var b_=new Border{MaxWidth=cell_,Height=cell_,Margin=new Thickness(1.5),CornerRadius=new CornerRadius(2),HorizontalAlignment=HorizontalAlignment.Stretch,Opacity=n_==null?.35:1};b_.SetResourceReference(Border.BackgroundProperty,"QuotaTooltipBorder");if(level_>0)b_.Background=new SolidColorBrush(Color.FromArgb((byte)(55+level_*50),accent.R,accent.G,accent.B));if(dt_==day_){b_.BorderThickness=new Thickness(1);b_.SetResourceReference(Border.BorderBrushProperty,"QuotaTooltipText");}b_.ToolTip=dt_.ToString("yyyy-MM-dd")+"  "+(n_==null?"无可用记录":n_.Total.ToString("N0")+" Tokens  · 输入 "+n_.Input.ToString("N0")+" · 输出 "+n_.Output.ToString("N0"));Grid.SetRow(b_,d_+1);Grid.SetColumn(b_,w_+1);heat_.Children.Add(b_);}}history.Children.Add(heat_);
        }
    }
}
