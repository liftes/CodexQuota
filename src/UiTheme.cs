using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using DrawingColor = System.Drawing.Color;

namespace CodexQuota
{
    public static class UiTheme
    {
        private static bool stylesInstalled;
        private static bool adaptiveLight;
        private static Color? lastTaskbarRgb;
        private static bool lastFollowTaskbarColor;
        public static bool IsLight { get; private set; }
        public static bool IsAdaptiveLight { get { return adaptiveLight; } }
        public static event Action ThemeChanged;
        public static void Apply(string mode)
        {
            bool isLight_ = mode == "Light" || (mode != "Dark" && ReadApplicationLightTheme());
            IsLight = isLight_;
            adaptiveLight = isLight_;
            ResourceDictionary resources_ = Application.Current.Resources;
            SetBrush(resources_,"QuotaSurface",isLight_ ? "#FFF5F5F5" : "#FF232323");
            SetBrush(resources_,"QuotaText",isLight_ ? "#FF202020" : "#FFF0F0F0");
            SetBrush(resources_,"QuotaControl",isLight_ ? "#FFFFFFFF" : "#FF343434");
            SetBrush(resources_,"QuotaBorder",isLight_ ? "#FF8C8C8C" : "#FF777777");
            SetBrush(resources_,"QuotaHover",isLight_ ? "#FFE3E8EE" : "#FF484F58");
            SetBrush(resources_,"QuotaSelected",isLight_ ? "#FFD4E4F6" : "#FF3C526A");
            SetBrush(resources_,"QuotaAccent",isLight_ ? "#FF276FAB" : "#FF8EBCE8");
            SetBrush(resources_,"QuotaPreview",isLight_ ? "#FFE7E7E7" : "#FF161616");
            ApplyTooltipPalette(resources_, BuildBaseTooltipPalette(isLight_));
            if (mode != "Light" && mode != "Dark" && lastFollowTaskbarColor && lastTaskbarRgb.HasValue)
                ApplyAdaptiveTaskbarCore(resources_, lastTaskbarRgb, true);
            if (SystemParameters.HighContrast)
            {
                resources_["QuotaSurface"] = SystemColors.WindowBrush;
                resources_["QuotaText"] = SystemColors.WindowTextBrush;
                resources_["QuotaControl"] = SystemColors.WindowBrush;
                resources_["QuotaBorder"] = SystemColors.WindowTextBrush;
                resources_["QuotaHover"] = SystemColors.HighlightBrush;
                resources_["QuotaSelected"] = SystemColors.HighlightBrush;
                resources_["QuotaAccent"] = SystemColors.HighlightBrush;
            }
            if (!stylesInstalled)
            {
                resources_.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(styleMarkup));
                stylesInstalled = true;
            }
            Action changed_ = ThemeChanged;
            if (changed_ != null) changed_();
        }
        public static void ApplyAdaptiveTaskbar(Color? sampledRgb, bool followTaskbarColor)
        {
            if (Application.Current == null) return;
            lastFollowTaskbarColor = followTaskbarColor;
            if (sampledRgb.HasValue) lastTaskbarRgb = sampledRgb;
            if (SystemParameters.HighContrast) return;
            ResourceDictionary resources_ = Application.Current.Resources;
            if (!followTaskbarColor)
            {
                adaptiveLight = IsLight;
                SetBrush(resources_, "QuotaSurface", IsLight ? "#FFF5F5F5" : "#FF232323");
                SetBrush(resources_, "QuotaText", IsLight ? "#FF202020" : "#FFF0F0F0");
                SetBrush(resources_, "QuotaControl", IsLight ? "#FFFFFFFF" : "#FF343434");
                SetBrush(resources_, "QuotaBorder", IsLight ? "#FF8C8C8C" : "#FF777777");
                SetBrush(resources_, "QuotaHover", IsLight ? "#FFE3E8EE" : "#FF484F58");
                SetBrush(resources_, "QuotaSelected", IsLight ? "#FFD4E4F6" : "#FF3C526A");
                SetBrush(resources_, "QuotaPreview", IsLight ? "#FFE7E7E7" : "#FF161616");
                ApplyTooltipPalette(resources_, BuildBaseTooltipPalette(IsLight));
            }
            else if (lastTaskbarRgb.HasValue)
            {
                ApplyAdaptiveTaskbarCore(resources_, lastTaskbarRgb, true);
            }
            else
            {
                return;
            }
            Action changed_ = ThemeChanged;
            if (changed_ != null) changed_();
        }
        private static void ApplyAdaptiveTaskbarCore(ResourceDictionary resources, Color? sampledRgb, bool follow)
        {
            adaptiveLight = AdaptivePalette.IsLight(sampledRgb, adaptiveLight);
            IsLight = adaptiveLight;
            CardPalette basePalette_ = BuildBaseTooltipPalette(adaptiveLight);
            AdaptivePaletteOptions options_ = new AdaptivePaletteOptions { FollowBar = follow, ProtectBg = true };
            CardPalette adapted_ = AdaptivePalette.Build(basePalette_, sampledRgb, adaptiveLight, options_);
            ApplyTooltipPalette(resources, adapted_);
            // Also adapt the Settings window surfaces and neutral text for matching day/night contrast.
            SetBrush(resources, "QuotaSurface", adapted_.Bg);
            SetBrush(resources, "QuotaControl", adapted_.Panel);
            SetBrush(resources, "QuotaBorder", adapted_.Border);
            SetBrush(resources, "QuotaText", adapted_.Text);
            SetBrush(resources, "QuotaHover", adaptiveLight ? "#FFDCE3EC" : "#FF3B4350");
            SetBrush(resources, "QuotaSelected", adaptiveLight ? "#FFC8DAEE" : "#FF314459");
            SetBrush(resources, "QuotaPreview", adapted_.Panel);
            SetBrush(resources, "QuotaAccent", adaptiveLight ? "#FF276FAB" : "#FF8EBCE8");
        }
        public static void ApplyContextMenuTheme(Forms.ContextMenuStrip menu)
        {
            if (menu == null || Application.Current == null) return;
            DrawingColor bg_ = ReadDrawingColor("QuotaTooltipSurface", DrawingColor.FromArgb(44, 44, 44));
            DrawingColor fg_ = ReadDrawingColor("QuotaTooltipText", DrawingColor.FromArgb(245, 245, 245));
            DrawingColor border_ = ReadDrawingColor("QuotaTooltipBorder", DrawingColor.FromArgb(83, 83, 83));
            DrawingColor hover_ = ReadDrawingColor("QuotaHover", DrawingColor.FromArgb(64, 71, 82));
            menu.BackColor = bg_;
            menu.ForeColor = fg_;
            menu.ShowImageMargin = false;
            menu.Renderer = new AdaptiveMenuRenderer(bg_, fg_, border_, hover_);
            foreach (Forms.ToolStripItem item_ in menu.Items)
            {
                item_.BackColor = bg_;
                item_.ForeColor = fg_;
            }
        }
        private static DrawingColor ReadDrawingColor(string key, DrawingColor fallback)
        {
            SolidColorBrush brush_ = Application.Current.Resources[key] as SolidColorBrush;
            if (brush_ == null) return fallback;
            Color c_ = brush_.Color;
            return DrawingColor.FromArgb(c_.A, c_.R, c_.G, c_.B);
        }
        private sealed class AdaptiveMenuColorTable : Forms.ProfessionalColorTable
        {
            private readonly DrawingColor bg, border, hover;
            internal AdaptiveMenuColorTable(DrawingColor bg, DrawingColor border, DrawingColor hover)
            {
                this.bg = bg;
                this.border = border;
                this.hover = hover;
                UseSystemColors = false;
            }
            public override DrawingColor ToolStripDropDownBackground { get { return bg; } }
            public override DrawingColor MenuBorder { get { return border; } }
            public override DrawingColor MenuItemBorder { get { return hover; } }
            public override DrawingColor MenuItemSelected { get { return hover; } }
            public override DrawingColor MenuItemSelectedGradientBegin { get { return hover; } }
            public override DrawingColor MenuItemSelectedGradientEnd { get { return hover; } }
            public override DrawingColor ImageMarginGradientBegin { get { return bg; } }
            public override DrawingColor ImageMarginGradientMiddle { get { return bg; } }
            public override DrawingColor ImageMarginGradientEnd { get { return bg; } }
            public override DrawingColor SeparatorDark { get { return border; } }
            public override DrawingColor SeparatorLight { get { return bg; } }
        }
        private sealed class AdaptiveMenuRenderer : Forms.ToolStripProfessionalRenderer
        {
            private readonly DrawingColor fg;
            internal AdaptiveMenuRenderer(DrawingColor bg, DrawingColor fg, DrawingColor border, DrawingColor hover)
                : base(new AdaptiveMenuColorTable(bg, border, hover))
            {
                this.fg = fg;
            }
            protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = fg;
                base.OnRenderItemText(e);
            }
        }
        private static CardPalette BuildBaseTooltipPalette(bool isLight)
        {
            return new CardPalette
            {
                Bg = isLight ? "#FFF0F0F0" : "#FF2C2C2C",
                Panel = isLight ? "#FFF7F7F7" : "#FF343434",
                Border = isLight ? "#FFCBCBCB" : "#FF535353",
                Text = isLight ? "#FF151515" : "#FFF7F7F7",
                Muted = isLight ? "#FF555555" : "#FFBDBDBD"
            };
        }
        private static void ApplyTooltipPalette(ResourceDictionary resources, CardPalette palette)
        {
            SetBrush(resources, "QuotaTooltipSurface", palette.Bg);
            SetBrush(resources, "QuotaTooltipText", palette.Text);
            SetBrush(resources, "QuotaTooltipSecondary", palette.Muted);
            SetBrush(resources, "QuotaTooltipBorder", palette.Border);
        }
        public static void ApplyWindow(Window window)
        {
            window.SetResourceReference(Control.ForegroundProperty,"QuotaText");
            window.SetResourceReference(Control.BackgroundProperty,"QuotaSurface");
        }
        private static void SetBrush(ResourceDictionary resources, string key, string color)
        {
            SolidColorBrush brush_ = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush_.Freeze(); resources[key] = brush_;
        }
        private static bool ReadApplicationLightTheme()
        {
            try
            {
                using (RegistryKey key_ = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize"))
                    return key_ == null || Convert.ToInt32(key_.GetValue("AppsUseLightTheme",1),CultureInfo.InvariantCulture) != 0;
            }
            catch { return true; }
        }
        private const string styleMarkup = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
 <Style TargetType='{x:Type TextBlock}'><Setter Property='Foreground' Value='{DynamicResource QuotaText}'/></Style>
 <Style TargetType='{x:Type Button}'>
  <Setter Property='Foreground' Value='{DynamicResource QuotaText}'/><Setter Property='Background' Value='{DynamicResource QuotaControl}'/>
  <Setter Property='BorderBrush' Value='{DynamicResource QuotaBorder}'/><Setter Property='BorderThickness' Value='1'/><Setter Property='Padding' Value='8,4'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type Button}'>
   <Border x:Name='ButtonBorder' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='3'>
    <ContentPresenter Margin='{TemplateBinding Padding}' HorizontalAlignment='Center' VerticalAlignment='Center' RecognizesAccessKey='True'/>
   </Border><ControlTemplate.Triggers>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='ButtonBorder' Property='Background' Value='{DynamicResource QuotaHover}'/></Trigger>
    <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='ButtonBorder' Property='BorderBrush' Value='{DynamicResource QuotaAccent}'/></Trigger>
    <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.55'/></Trigger>
   </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='{x:Type TextBox}'>
  <Setter Property='Foreground' Value='{DynamicResource QuotaText}'/><Setter Property='Background' Value='{DynamicResource QuotaControl}'/>
  <Setter Property='CaretBrush' Value='{DynamicResource QuotaText}'/><Setter Property='BorderBrush' Value='{DynamicResource QuotaBorder}'/>
  <Setter Property='SelectionBrush' Value='{DynamicResource QuotaAccent}'/><Setter Property='Padding' Value='4'/>
 </Style>
 <Style TargetType='{x:Type ComboBoxItem}'>
  <Setter Property='Foreground' Value='{DynamicResource QuotaText}'/><Setter Property='Background' Value='{DynamicResource QuotaControl}'/><Setter Property='Padding' Value='7,5'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type ComboBoxItem}'>
   <Border x:Name='ItemBorder' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border>
   <ControlTemplate.Triggers>
    <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='ItemBorder' Property='Background' Value='{DynamicResource QuotaHover}'/></Trigger>
    <Trigger Property='IsSelected' Value='True'><Setter TargetName='ItemBorder' Property='Background' Value='{DynamicResource QuotaSelected}'/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='{x:Type ComboBox}'>
  <Setter Property='Foreground' Value='{DynamicResource QuotaText}'/><Setter Property='Background' Value='{DynamicResource QuotaControl}'/>
  <Setter Property='BorderBrush' Value='{DynamicResource QuotaBorder}'/><Setter Property='Padding' Value='7,5'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type ComboBox}'>
   <Grid>
    <ToggleButton x:Name='DropToggle' Focusable='False' IsChecked='{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}'>
     <ToggleButton.Template><ControlTemplate TargetType='{x:Type ToggleButton}'>
      <Border x:Name='ToggleBorder' Background='{DynamicResource QuotaControl}' BorderBrush='{DynamicResource QuotaBorder}' BorderThickness='1' CornerRadius='3'>
       <TextBlock Text='&#x25BE;' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,8,0'/>
      </Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='ToggleBorder' Property='Background' Value='{DynamicResource QuotaHover}'/></Trigger></ControlTemplate.Triggers>
     </ControlTemplate></ToggleButton.Template>
    </ToggleButton>
    <ContentPresenter Content='{TemplateBinding SelectionBoxItem}' ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' Margin='8,5,26,5' VerticalAlignment='Center' IsHitTestVisible='False'/>
    <Popup x:Name='PART_Popup' IsOpen='{TemplateBinding IsDropDownOpen}' Placement='Bottom' AllowsTransparency='True' Focusable='False'>
     <Border Background='{DynamicResource QuotaControl}' BorderBrush='{DynamicResource QuotaBorder}' BorderThickness='1' MinWidth='{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}'>
      <ScrollViewer MaxHeight='320' CanContentScroll='True'><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/></ScrollViewer>
     </Border>
    </Popup>
   </Grid><ControlTemplate.Triggers><Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.55'/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='{x:Type Expander}'>
  <Setter Property='Foreground' Value='{DynamicResource QuotaText}'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type Expander}'>
   <StackPanel><ToggleButton IsChecked='{Binding IsExpanded, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}' HorizontalContentAlignment='Stretch'>
    <ToggleButton.Template><ControlTemplate TargetType='{x:Type ToggleButton}'>
     <Border Background='Transparent' Padding='0,5'><DockPanel>
      <TextBlock x:Name='ExpanderGlyph' Text='+' Width='20'/><ContentPresenter/>
     </DockPanel></Border><ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='ExpanderGlyph' Property='Text' Value='&#x2212;'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></ToggleButton.Template><ContentPresenter Content='{TemplateBinding Header}'/>
   </ToggleButton><ContentPresenter x:Name='ExpandedBody' Visibility='Collapsed' ContentSource='Content'/></StackPanel>
   <ControlTemplate.Triggers><Trigger Property='IsExpanded' Value='True'><Setter TargetName='ExpandedBody' Property='Visibility' Value='Visible'/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='{x:Type CheckBox}'>
  <Setter Property='Foreground' Value='{DynamicResource QuotaText}'/><Setter Property='Padding' Value='4,3'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type CheckBox}'>
   <DockPanel Background='Transparent'><Border Width='15' Height='15' Margin='0,0,7,0' VerticalAlignment='Center' Background='{DynamicResource QuotaControl}' BorderBrush='{DynamicResource QuotaBorder}' BorderThickness='1' CornerRadius='2'>
    <TextBlock x:Name='CheckGlyph' Text='&#x2713;' Visibility='Collapsed' HorizontalAlignment='Center' VerticalAlignment='Center'/>
   </Border><ContentPresenter Margin='{TemplateBinding Padding}' VerticalAlignment='Center'/></DockPanel>
   <ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='CheckGlyph' Property='Visibility' Value='Visible'/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='{x:Type Slider}'>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type Slider}'>
   <Grid Height='24' Background='Transparent'>
    <Track x:Name='PART_Track' Minimum='{TemplateBinding Minimum}' Maximum='{TemplateBinding Maximum}' Value='{TemplateBinding Value}' IsDirectionReversed='{TemplateBinding IsDirectionReversed}'>
     <Track.DecreaseRepeatButton><RepeatButton Command='{x:Static Slider.DecreaseLarge}' Focusable='False'><RepeatButton.Template><ControlTemplate TargetType='{x:Type RepeatButton}'><Border Height='3' Background='{DynamicResource QuotaAccent}'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>
     <Track.IncreaseRepeatButton><RepeatButton Command='{x:Static Slider.IncreaseLarge}' Focusable='False'><RepeatButton.Template><ControlTemplate TargetType='{x:Type RepeatButton}'><Border Height='3' Background='{DynamicResource QuotaBorder}'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>
     <Track.Thumb><Thumb Width='14' Height='18'><Thumb.Template><ControlTemplate TargetType='{x:Type Thumb}'><Border Background='{DynamicResource QuotaControl}' BorderBrush='{DynamicResource QuotaAccent}' BorderThickness='1' CornerRadius='3'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
    </Track>
   </Grid>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <ControlTemplate x:Key='QuotaHoverCardTemplate' TargetType='{x:Type ContentControl}'>
  <Border x:Name='TooltipSurface' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='12' Padding='{TemplateBinding Padding}'>
   <ContentPresenter RecognizesAccessKey='False'/>
  </Border>
 </ControlTemplate>
 <Style x:Key='QuotaHoverCardStyle' TargetType='{x:Type ContentControl}'>
  <Setter Property='Background' Value='{DynamicResource QuotaTooltipSurface}'/><Setter Property='Foreground' Value='{DynamicResource QuotaTooltipText}'/>
  <Setter Property='BorderBrush' Value='{DynamicResource QuotaTooltipBorder}'/><Setter Property='BorderThickness' Value='1'/><Setter Property='Padding' Value='14,12'/>
  <Setter Property='Template' Value='{StaticResource QuotaHoverCardTemplate}'/>
 </Style>
 <Style TargetType='{x:Type ToolTip}' BasedOn='{StaticResource QuotaHoverCardStyle}'>
  <Setter Property='HasDropShadow' Value='False'/><Setter Property='MaxWidth' Value='280'/>
 </Style>
 <Style TargetType='{x:Type Separator}'><Setter Property='Background' Value='{DynamicResource QuotaBorder}'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type Separator}'><Border Height='1' Background='{TemplateBinding Background}'/></ControlTemplate></Setter.Value></Setter></Style>
</ResourceDictionary>";
    }
}
