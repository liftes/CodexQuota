using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Media;

namespace CodexQuota
{
    public sealed class UserSettings
    {
        public string FiveHourMode { get; set; }
        public string PositionMode { get; set; }
        public string CodexPath { get; set; }
        public int RefreshSeconds { get; set; }
        public double OffsetX { get; set; }
        public double OffsetY { get; set; }
        public int SettingsVersion { get; set; }
        public double RingSize { get; set; }
        public double RingGap { get; set; }
        public string FiveHourColor { get; set; }
        public string WeeklyColor { get; set; }
        public string TrackColor { get; set; }
        public double TrackOpacity { get; set; }
        public string CenterDisplay { get; set; }
        public string ThemeMode { get; set; }
        public bool ShowResetRing { get; set; }
        public string ResetRingPlacement { get; set; }
        public string ResetColor { get; set; }
        public bool AdaptivePolling { get; set; }
        public bool HideFullscreen { get; set; }
        public string DisplayMode { get; set; }
        public string TokenTimeZoneId { get; set; }
        public bool ShowTokenUsage {get;set;}
        public bool ShowCardRing {get;set;}
        public int TokenExpansionLevel { get; set; }
        public double HoverTitleFontSize { get; set; }
        public double HoverValueFontSize { get; set; }
        public double HoverHeatmapFontSize { get; set; }
        public double HoverDetailFontSize { get; set; }
        public double HoverContentWidth { get; set; }
        public string DisplayProviders { get; set; }
        public bool ShowCodex { get; set; }
        public bool ShowAntigravity { get; set; }
        public bool ShowGemini { get; set; }
        public string CodexFiveHourMode { get; set; }
        public string AntigravityFiveHourMode { get; set; }
        public string GeminiFiveHourMode { get; set; }
        public string GeminiCliPath { get; set; }
        public string GeminiWebHelperPath { get; set; }
        public string AntigravityFiveHourColor { get; set; }
        public string AntigravityWeeklyColor { get; set; }
        public string GeminiFiveHourColor { get; set; }
        public string GeminiWeeklyColor { get; set; }
        public double ProviderGroupGap { get; set; }
        public bool FollowTaskbarColor { get; set; }
        public string PowerMode { get; set; }
        public bool GeminiBackgroundPolling { get; set; }
        public int GeminiPerformanceMinutes { get; set; }
        public int GeminiBalancedMinutes { get; set; }
        public int GeminiSaverMinutes { get; set; }

        public UserSettings()
        {
            FiveHourMode = "Auto"; PositionMode = "StartLeft";
            CodexPath = ""; RefreshSeconds = 60;
            SettingsVersion = 11; RingSize = 20; RingGap = 6; FiveHourColor = "#FFB9BDC5"; WeeklyColor = "#FFB9BDC5";
            TrackColor = "#FF9398A1"; TrackOpacity = 0.25; CenterDisplay = "Label";
            ThemeMode = "System"; ShowResetRing = true; ResetRingPlacement = "Outer";
            ResetColor = "#FF78A6CD"; AdaptivePolling = true; HideFullscreen = true; DisplayMode = "Taskbar";
            TokenTimeZoneId="China Standard Time"; ShowTokenUsage=true; ShowCardRing=true; HoverTitleFontSize = 17; HoverHeatmapFontSize = 11; HoverValueFontSize = 34; HoverDetailFontSize = 13; HoverContentWidth = 460;
            DisplayProviders = "Codex";
            ShowCodex = true; ShowAntigravity = false; ShowGemini = false;
            CodexFiveHourMode = "Auto"; AntigravityFiveHourMode = "Auto"; GeminiFiveHourMode = "Auto";
            GeminiCliPath = ""; GeminiWebHelperPath = "";
            AntigravityFiveHourColor = "#FF6CB4EE"; AntigravityWeeklyColor = "#FF6CB4EE";
            GeminiFiveHourColor = "#FFB9BDC5"; GeminiWeeklyColor = "#FFB9BDC5";
            ProviderGroupGap = 8;
            FollowTaskbarColor = true;
            PowerMode = "Auto";
            GeminiBackgroundPolling = true;
            GeminiPerformanceMinutes = 5; GeminiBalancedMinutes = 10; GeminiSaverMinutes = 15;
        }
        public static string BaseDataDirectory
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexQuota"); }
        }
        public static string DeviceKey
        {
            get
            {
                string raw_ = Environment.MachineName ?? "";
                StringBuilder key_ = new StringBuilder();
                for (int i_ = 0; i_ < raw_.Length && key_.Length < 32; i_++)
                {
                    char c_ = raw_[i_];
                    if ((c_ >= 'a' && c_ <= 'z') || (c_ >= 'A' && c_ <= 'Z') || (c_ >= '0' && c_ <= '9') || c_ == '-' || c_ == '_')
                        key_.Append(c_);
                }
                return key_.Length > 0 ? key_.ToString() : "default";
            }
        }
        // Per-device isolated settings directory so OneDrive-synced binaries never collide across machines.
        public static string DataDirectory
        {
            get { return Path.Combine(BaseDataDirectory, "devices", DeviceKey); }
        }
        public static string CacheDirectory
        {
            get { return Path.Combine(DataDirectory, "cache"); }
        }
        public static UserSettings Load()
        {
            try
            {
                string path_ = Path.Combine(DataDirectory, "settings.json");
                if (File.Exists(path_)) return Parse(File.ReadAllText(path_, Encoding.UTF8));
                string legacyPath_ = Path.Combine(BaseDataDirectory, "settings.json");
                if (File.Exists(legacyPath_)) return Parse(File.ReadAllText(legacyPath_, Encoding.UTF8));
                return new UserSettings();
            }
            catch { return new UserSettings(); }
        }
        public static UserSettings Parse(string json)
        {
            JavaScriptSerializer serializer_ = new JavaScriptSerializer();
            IDictionary<string, object> raw_ = serializer_.DeserializeObject(json) as IDictionary<string, object>;
            UserSettings settings_ = serializer_.Deserialize<UserSettings>(json);
            if (settings_ == null) return new UserSettings();

            int rawVersion_ = 0;
            if (raw_ != null && raw_.ContainsKey("SettingsVersion") && raw_["SettingsVersion"] != null)
            {
                try { rawVersion_ = Convert.ToInt32(raw_["SettingsVersion"], CultureInfo.InvariantCulture); }
                catch { rawVersion_ = 0; }
            }

            if(rawVersion_<10 && settings_.HoverTitleFontSize==12 && settings_.HoverValueFontSize==22 && settings_.HoverDetailFontSize==13 && settings_.HoverContentWidth==300){settings_.HoverTitleFontSize=17;settings_.HoverValueFontSize=34;settings_.HoverContentWidth=460;}
            if (rawVersion_ == 10 && raw_ != null && raw_.ContainsKey("HoverContentWidth"))
                settings_.HoverContentWidth = Math.Round(settings_.HoverContentWidth * 1.2 / 10) * 10;
            if (rawVersion_ < 9)
            {
                bool hasShowCodex_ = raw_ != null && raw_.ContainsKey("ShowCodex");
                bool hasShowAntigravity_ = raw_ != null && raw_.ContainsKey("ShowAntigravity");
                bool hasShowGemini_ = raw_ != null && raw_.ContainsKey("ShowGemini");
                if (!hasShowCodex_ && !hasShowAntigravity_ && !hasShowGemini_)
                {
                    if (settings_.DisplayProviders == "Gemini")
                    {
                        settings_.ShowCodex = false;
                        settings_.ShowAntigravity = true;
                        settings_.ShowGemini = false;
                    }
                    else if (settings_.DisplayProviders == "Both")
                    {
                        settings_.ShowCodex = true;
                        settings_.ShowAntigravity = true;
                        settings_.ShowGemini = false;
                    }
                    else
                    {
                        settings_.ShowCodex = true;
                        settings_.ShowAntigravity = false;
                        settings_.ShowGemini = false;
                    }
                }

                string legacyFive_ = NormalizeFiveHourMode(settings_.FiveHourMode, "Auto");
                if (raw_ == null || !raw_.ContainsKey("CodexFiveHourMode")) settings_.CodexFiveHourMode = legacyFive_;
                if (raw_ == null || !raw_.ContainsKey("AntigravityFiveHourMode")) settings_.AntigravityFiveHourMode = legacyFive_;
                if (raw_ == null || !raw_.ContainsKey("GeminiFiveHourMode")) settings_.GeminiFiveHourMode = legacyFive_;

                if (raw_ != null && !raw_.ContainsKey("AntigravityFiveHourColor") && raw_.ContainsKey("GeminiFiveHourColor"))
                    settings_.AntigravityFiveHourColor = settings_.GeminiFiveHourColor;
                if (raw_ != null && !raw_.ContainsKey("AntigravityWeeklyColor") && raw_.ContainsKey("GeminiWeeklyColor"))
                    settings_.AntigravityWeeklyColor = settings_.GeminiWeeklyColor;
            }

            if (raw_ != null && !raw_.ContainsKey("HoverHeatmapFontSize"))
            {
                settings_.HoverHeatmapFontSize = Math.Max(8, Math.Min(11, settings_.HoverDetailFontSize - 2));
                if (settings_.HoverTitleFontSize == 16 && settings_.HoverValueFontSize == 34 && settings_.HoverDetailFontSize == 13)
                    settings_.HoverTitleFontSize = 17;
            }
            settings_.Normalize();
            return settings_;
        }
        public void Normalize()
        {
            FiveHourMode = NormalizeFiveHourMode(FiveHourMode, "Auto");
            CodexFiveHourMode = NormalizeFiveHourMode(CodexFiveHourMode, FiveHourMode);
            AntigravityFiveHourMode = NormalizeFiveHourMode(AntigravityFiveHourMode, FiveHourMode);
            GeminiFiveHourMode = NormalizeFiveHourMode(GeminiFiveHourMode, FiveHourMode);
            if (!new[] { "StartLeft", "TrayLeft", "Above", "Tray" }.Contains(PositionMode)) PositionMode = "StartLeft";
            RefreshSeconds = Math.Max(30, Math.Min(300, RefreshSeconds));
            SettingsVersion = 11;
            if (PowerMode != "Auto" && PowerMode != "Performance" && PowerMode != "Balanced" && PowerMode != "Saver") PowerMode = "Auto";
            GeminiPerformanceMinutes = Math.Max(5, Math.Min(60, GeminiPerformanceMinutes));
            GeminiBalancedMinutes = Math.Max(5, Math.Min(60, GeminiBalancedMinutes));
            GeminiSaverMinutes = Math.Max(10, Math.Min(60, GeminiSaverMinutes));
            if (!new[] { "Codex", "Gemini", "Both" }.Contains(DisplayProviders)) DisplayProviders = "Codex";
            if (!ShowCodex && !ShowAntigravity && !ShowGemini) ShowCodex = true;
            if (ShowCodex && !ShowAntigravity && !ShowGemini) DisplayProviders = "Codex";
            else if (!ShowCodex && (ShowAntigravity || ShowGemini)) DisplayProviders = "Gemini";
            else DisplayProviders = "Both";
            if (GeminiCliPath == null) GeminiCliPath = "";
            if (GeminiWebHelperPath == null) GeminiWebHelperPath = "";
            if (double.IsNaN(ProviderGroupGap) || double.IsInfinity(ProviderGroupGap)) ProviderGroupGap = 8;
            ProviderGroupGap = Math.Max(0, Math.Min(40, ProviderGroupGap));
            if (!new[] { "Taskbar", "Floating" }.Contains(DisplayMode)) DisplayMode = "Taskbar";
            if (!new[] { "Label", "Percent", "None", "ResetPercent" }.Contains(CenterDisplay)) CenterDisplay = "Label";
            if (!new[] { "System", "Light", "Dark" }.Contains(ThemeMode)) ThemeMode = "System";
            if (!new[] { "Outer", "Inner" }.Contains(ResetRingPlacement)) ResetRingPlacement = "Outer";
            if (double.IsNaN(OffsetX) || double.IsInfinity(OffsetX)) OffsetX = 0;
            if (double.IsNaN(OffsetY) || double.IsInfinity(OffsetY)) OffsetY = 0;
            OffsetX = Math.Max(-500, Math.Min(500, OffsetX)); OffsetY = Math.Max(-300, Math.Min(300, OffsetY));
            if (double.IsNaN(RingSize) || double.IsInfinity(RingSize)) RingSize = 20;
            RingSize = Math.Max(16, Math.Min(28, RingSize));
            if (double.IsNaN(RingGap) || double.IsInfinity(RingGap)) RingGap = 6;
            RingGap = Math.Max(0, Math.Min(40, RingGap));
            if (double.IsNaN(TrackOpacity) || double.IsInfinity(TrackOpacity)) TrackOpacity = 0.25;
            TrackOpacity = Math.Max(0, Math.Min(1, TrackOpacity));
            FiveHourColor = NormalizeColor(FiveHourColor, "#FFB9BDC5");
            WeeklyColor = NormalizeColor(WeeklyColor, "#FFB9BDC5");
            AntigravityFiveHourColor = NormalizeColor(AntigravityFiveHourColor, "#FF6CB4EE");
            AntigravityWeeklyColor = NormalizeColor(AntigravityWeeklyColor, "#FF6CB4EE");
            GeminiFiveHourColor = NormalizeColor(GeminiFiveHourColor, "#FFB9BDC5");
            GeminiWeeklyColor = NormalizeColor(GeminiWeeklyColor, "#FFB9BDC5");
            TrackColor = NormalizeColor(TrackColor, "#FF9398A1");
            ResetColor = NormalizeColor(ResetColor, "#FF78A6CD");
            HoverAppearance hover_ = GetHoverAppearance();
            HoverTitleFontSize = hover_.TitleFontSize; HoverValueFontSize = hover_.ValueFontSize;
            HoverHeatmapFontSize = hover_.HeatmapFontSize; HoverDetailFontSize = hover_.DetailFontSize; HoverContentWidth = hover_.ContentWidth; TokenExpansionLevel = hover_.TokenExpansionLevel;
        }
        public static string NormalizeFiveHourMode(string value, string fallback)
        {
            if (value == "Auto" || value == "Show" || value == "Hide") return value;
            return (fallback == "Auto" || fallback == "Show" || fallback == "Hide") ? fallback : "Auto";
        }
        public HoverAppearance GetHoverAppearance()
        {
            HoverAppearance appearance_ = new HoverAppearance { ShowTokenUsage=ShowTokenUsage, ShowCardRing=ShowCardRing, TokenExpansionLevel=TokenExpansionLevel, TitleFontSize = HoverTitleFontSize, ValueFontSize = HoverValueFontSize, HeatmapFontSize = HoverHeatmapFontSize, DetailFontSize = HoverDetailFontSize, ContentWidth = HoverContentWidth };
            appearance_.Normalize(); return appearance_;
        }
        public static string NormalizeColor(string value, string fallback)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(value) || value[0] != '#' || (value.Length != 7 && value.Length != 9)) return fallback;
                Color color_ = (Color)ColorConverter.ConvertFromString(value);
                return color_.ToString(CultureInfo.InvariantCulture);
            }
            catch { return fallback; }
        }
        public void Save()
        {
            Normalize();
            Directory.CreateDirectory(DataDirectory);
            string target_ = Path.Combine(DataDirectory, "settings.json");
            string temp_ = target_ + ".tmp";
            File.WriteAllText(temp_, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
            if (File.Exists(target_)) File.Replace(temp_, target_, null);
            else File.Move(temp_, target_);
        }
    }

    public static class CodexLocator
    {
        public static string Find(string explicitPath)
        {
            if (!string.IsNullOrWhiteSpace(explicitPath))
            {
                if (File.Exists(explicitPath) && string.Equals(Path.GetExtension(explicitPath), ".exe", StringComparison.OrdinalIgnoreCase)) return Path.GetFullPath(explicitPath);
                throw new InvalidOperationException("指定的 Codex 可执行文件不存在，请在设置中重新选择。");
            }
            string localPath_ = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string profileLocalPath_ = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local");
            foreach (string officialRoot_ in new[] { Path.Combine(localPath_, "OpenAI", "Codex", "bin"), Path.Combine(profileLocalPath_, "OpenAI", "Codex", "bin") }.Distinct())
            {
                if (!Directory.Exists(officialRoot_)) continue;
                string found_ = Directory.GetDirectories(officialRoot_).Select(directory_ => Path.Combine(directory_, "codex.exe"))
                    .Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
                if (found_ != null) return found_;
            }
            foreach (string directory_ in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                try { string path_ = Path.Combine(directory_.Trim('"'), "codex.exe"); if (File.Exists(path_)) return path_; }
                catch (ArgumentException) { }
            }
            string vscodeRoot_ = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".vscode", "extensions");
            if (Directory.Exists(vscodeRoot_))
            {
                foreach (string directory_ in Directory.GetDirectories(vscodeRoot_, "openai.chatgpt-*").OrderByDescending(Directory.GetLastWriteTimeUtc))
                {
                    string path_ = Path.Combine(directory_, "bin", "windows-x86_64", "codex.exe");
                    if (File.Exists(path_)) return path_;
                }
            }
            throw new InvalidOperationException("未找到 Codex CLI。请先安装并登录官方 Codex，或在设置中选择 codex.exe。");
        }
    }
}
