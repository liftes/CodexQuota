using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Media;

namespace CodexQuota
{
    public sealed class AdaptivePaletteOptions
    {
        public bool FollowBar { get; set; }
        public bool ProtectBg { get; set; }
        public int DarkMin { get; set; }
        public int DarkMax { get; set; }
        public int LightMin { get; set; }
        public int LightMax { get; set; }
        public int SatMax { get; set; }
        public bool ForceBg { get; set; }
        public string ForcedDark { get; set; }
        public string ForcedLight { get; set; }

        public AdaptivePaletteOptions()
        {
            FollowBar = true;
            ProtectBg = true;
            DarkMin = 8;
            DarkMax = 22;
            LightMin = 85;
            LightMax = 97;
            SatMax = 35;
            ForceBg = false;
            ForcedDark = "#1B2029";
            ForcedLight = "#F4F6FA";
        }

        public AdaptivePaletteOptions Normalize()
        {
            AdaptivePaletteOptions result_ = new AdaptivePaletteOptions
            {
                FollowBar = FollowBar,
                ProtectBg = ProtectBg,
                DarkMin = DarkMin,
                DarkMax = DarkMax,
                LightMin = LightMin,
                LightMax = LightMax,
                SatMax = SatMax,
                ForceBg = ForceBg,
                ForcedDark = NormalizeHex6(ForcedDark, "#1B2029"),
                ForcedLight = NormalizeHex6(ForcedLight, "#F4F6FA")
            };
            if (result_.DarkMin < 0 || result_.DarkMax > 45 || result_.DarkMin > result_.DarkMax)
            {
                result_.DarkMin = 8;
                result_.DarkMax = 22;
            }
            if (result_.LightMin < 55 || result_.LightMax > 100 || result_.LightMin > result_.LightMax)
            {
                result_.LightMin = 85;
                result_.LightMax = 97;
            }
            if (result_.SatMax < 0 || result_.SatMax > 100) result_.SatMax = 35;
            return result_;
        }

        private static string NormalizeHex6(string value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            string trimmed_ = value.Trim().ToUpperInvariant();
            if (trimmed_.Length == 9 && trimmed_[0] == '#') trimmed_ = "#" + trimmed_.Substring(3);
            if (trimmed_.Length != 7 || trimmed_[0] != '#') return fallback;
            for (int i_ = 1; i_ < 7; i_++)
            {
                char c_ = trimmed_[i_];
                bool hex_ = (c_ >= '0' && c_ <= '9') || (c_ >= 'A' && c_ <= 'F');
                if (!hex_) return fallback;
            }
            return trimmed_ == "#010203" ? fallback : trimmed_;
        }
    }

    public sealed class CardPalette
    {
        public string Bg { get; set; }
        public string Panel { get; set; }
        public string Border { get; set; }
        public string Text { get; set; }
        public string Muted { get; set; }

        public CardPalette Clone()
        {
            return new CardPalette { Bg = Bg, Panel = Panel, Border = Border, Text = Text, Muted = Muted };
        }
    }

    // Mirrors ChinaMarketTaskbar/adaptive_palette.py (read-only reference).
    public static class AdaptivePalette
    {
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int dx, int dy, int w, int h, IntPtr src, int sx, int sy, uint rop);
        [DllImport("gdi32.dll")] private static extern bool GdiFlush();

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfo
        {
            internal uint Size;
            internal int Width, Height;
            internal ushort Planes, BitCount;
            internal uint Compression, SizeImage;
            internal int XPelsPerMeter, YPelsPerMeter;
            internal uint ClrUsed, ClrImportant;
        }

        public static bool IsLight(Color? rgb, bool previous)
        {
            if (!rgb.HasValue) return previous;
            Color c_ = rgb.Value;
            int value_ = Math.Max(c_.R, Math.Max(c_.G, c_.B)) + Math.Min(c_.R, Math.Min(c_.G, c_.B));
            if (value_ <= 510 * 0.45) return false;
            if (value_ >= 510 * 0.55) return true;
            return previous;
        }

        public static double Luminance(Color c)
        {
            return 0.2126 * Linear(c.R / 255.0) + 0.7152 * Linear(c.G / 255.0) + 0.0722 * Linear(c.B / 255.0);
        }

        public static double Contrast(Color a, Color b)
        {
            double x_ = Luminance(a);
            double y_ = Luminance(b);
            return (Math.Max(x_, y_) + 0.05) / (Math.Min(x_, y_) + 0.05);
        }

        public static CardPalette Build(CardPalette basePalette, Color? rgb, bool light, AdaptivePaletteOptions options)
        {
            AdaptivePaletteOptions opts_ = (options ?? new AdaptivePaletteOptions()).Normalize();
            Color sample_;
            if (opts_.ForceBg)
                sample_ = ParseHex(light ? opts_.ForcedLight : opts_.ForcedDark);
            else if (!opts_.FollowBar || !rgb.HasValue)
                return basePalette.Clone();
            else
                sample_ = rgb.Value;

            double h_, level_, sat_;
            RgbToHls(sample_.R / 255.0, sample_.G / 255.0, sample_.B / 255.0, out h_, out level_, out sat_);

            Color bgColor_;
            if (opts_.ProtectBg && !opts_.ForceBg)
            {
                double minL_ = (light ? opts_.LightMin : opts_.DarkMin) / 100.0;
                double maxL_ = (light ? opts_.LightMax : opts_.DarkMax) / 100.0;
                level_ = Math.Min(maxL_, Math.Max(minL_, level_));
                sat_ = Math.Min(sat_, opts_.SatMax / 100.0);
                bgColor_ = Tint(h_, level_, sat_);
            }
            else
            {
                bgColor_ = sample_;
            }

            Color black_ = Color.FromRgb(0, 0, 0);
            Color white_ = Color.FromRgb(255, 255, 255);
            bool darkText_ = Contrast(bgColor_, black_) >= Contrast(bgColor_, white_);
            Color ink_ = darkText_ ? black_ : white_;

            Color panelColor_ = darkText_
                ? Tint(h_, Math.Min(1.0, Math.Max(0.90, level_ + 0.045)), sat_)
                : Tint(h_, Math.Min(0.28, Math.Max(0.12, level_ + 0.05)), sat_);
            Color borderColor_ = darkText_
                ? Tint(h_, Math.Min(0.91, Math.Max(0.78, level_ - 0.065)), sat_)
                : Tint(h_, Math.Min(0.35, Math.Max(0.20, level_ + 0.13)), sat_);

            if (Contrast(borderColor_, ink_) < 4.5)
                borderColor_ = Tint(h_, darkText_ ? 0.82 : 0.18, sat_);
            if (Contrast(panelColor_, ink_) < 4.5)
                panelColor_ = Tint(h_, darkText_ ? 0.92 : 0.11, sat_);

            Color[] surfaces_ = new[] { bgColor_, panelColor_, borderColor_ };
            Color textColor_ = EnsureReadable(ParseHex(basePalette.Text), ink_, darkText_, surfaces_);
            Color mutedColor_ = EnsureReadable(ParseHex(basePalette.Muted), ink_, darkText_, surfaces_);

            return new CardPalette
            {
                Bg = ToArgbHex(bgColor_),
                Panel = ToArgbHex(panelColor_),
                Border = ToArgbHex(borderColor_),
                Text = ToArgbHex(textColor_),
                Muted = ToArgbHex(mutedColor_)
            };
        }

        // Reads a single horizontal scanline inside the taskbar (SRCCOPY | CAPTUREBLT).
        public static Color? SampleTaskbarRgb(NativeRect taskbarBounds, NativeRect excludeBounds)
        {
            if (taskbarBounds.Width < 16 || taskbarBounds.Height < 8) return null;
            int y_ = taskbarBounds.Top + Math.Max(2, taskbarBounds.Height / 4);
            int width_ = Math.Min(taskbarBounds.Width, 4096);
            int x_ = taskbarBounds.Left;
            IntPtr screenDc_ = GetDC(IntPtr.Zero);
            if (screenDc_ == IntPtr.Zero) return null;
            IntPtr memDc_ = IntPtr.Zero;
            IntPtr bitmap_ = IntPtr.Zero;
            IntPtr previous_ = IntPtr.Zero;
            try
            {
                memDc_ = CreateCompatibleDC(screenDc_);
                if (memDc_ == IntPtr.Zero) return null;
                BitmapInfo info_ = new BitmapInfo
                {
                    Size = (uint)Marshal.SizeOf(typeof(BitmapInfo)),
                    Width = width_,
                    Height = -1,
                    Planes = 1,
                    BitCount = 32
                };
                IntPtr bits_;
                bitmap_ = CreateDIBSection(memDc_, ref info_, 0, out bits_, IntPtr.Zero, 0);
                if (bitmap_ == IntPtr.Zero || bits_ == IntPtr.Zero) return null;
                previous_ = SelectObject(memDc_, bitmap_);
                if (previous_ == IntPtr.Zero) return null;
                const uint SRCCOPY_CAPTUREBLT = 0x40CC0020;
                if (!BitBlt(memDc_, 0, 0, width_, 1, screenDc_, x_, y_, SRCCOPY_CAPTUREBLT) || !GdiFlush())
                    return null;
                byte[] raw_ = new byte[width_ * 4];
                Marshal.Copy(bits_, raw_, 0, raw_.Length);
                long sumR_ = 0, sumG_ = 0, sumB_ = 0, count_ = 0;
                // Sample sparse points across the taskbar interior, avoiding the outer 24px edges and excludeBounds.
                int start_ = Math.Min(width_ - 1, 24);
                int end_ = Math.Max(start_ + 1, width_ - 24);
                int step_ = Math.Max(1, (end_ - start_) / 64);
                for (int i_ = start_; i_ < end_; i_ += step_)
                {
                    int sx_ = x_ + i_;
                    if (excludeBounds.Width > 0 && sx_ >= excludeBounds.Left - 8 && sx_ <= excludeBounds.Right + 8)
                        continue;
                    int offset_ = i_ * 4;
                    sumB_ += raw_[offset_];
                    sumG_ += raw_[offset_ + 1];
                    sumR_ += raw_[offset_ + 2];
                    count_++;
                }
                if (count_ == 0) return null;
                return Color.FromRgb((byte)Math.Round(sumR_ / (double)count_), (byte)Math.Round(sumG_ / (double)count_), (byte)Math.Round(sumB_ / (double)count_));
            }
            catch
            {
                return null;
            }
            finally
            {
                if (previous_ != IntPtr.Zero) SelectObject(memDc_, previous_);
                if (bitmap_ != IntPtr.Zero) DeleteObject(bitmap_);
                if (memDc_ != IntPtr.Zero) DeleteDC(memDc_);
                ReleaseDC(IntPtr.Zero, screenDc_);
            }
        }

        private static Color EnsureReadable(Color preferred, Color ink, bool darkText, Color[] surfaces)
        {
            double target_ = darkText ? 0.0 : 255.0;
            for (int step_ = 0; step_ <= 10; step_++)
            {
                double t_ = step_ / 10.0;
                byte r_ = ClampByte(Math.Round(preferred.R + (target_ - preferred.R) * t_));
                byte g_ = ClampByte(Math.Round(preferred.G + (target_ - preferred.G) * t_));
                byte b_ = ClampByte(Math.Round(preferred.B + (target_ - preferred.B) * t_));
                Color trial_ = Color.FromRgb(r_, g_, b_);
                bool ok_ = true;
                for (int i_ = 0; i_ < surfaces.Length; i_++)
                {
                    if (Contrast(trial_, surfaces[i_]) < 4.5) { ok_ = false; break; }
                }
                if (ok_) return trial_;
            }
            return ink;
        }

        private static double Linear(double x)
        {
            return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        }

        private static Color Tint(double h, double l, double s)
        {
            double r_, g_, b_;
            HlsToRgb(h, l, s, out r_, out g_, out b_);
            return Color.FromRgb(ClampByte(Math.Round(r_ * 255.0)), ClampByte(Math.Round(g_ * 255.0)), ClampByte(Math.Round(b_ * 255.0)));
        }

        private static byte ClampByte(double v)
        {
            if (v < 0) return 0;
            if (v > 255) return 255;
            return (byte)v;
        }

        private static Color ParseHex(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return Color.FromRgb(35, 35, 35);
            try { return (Color)ColorConverter.ConvertFromString(hex); }
            catch { return Color.FromRgb(35, 35, 35); }
        }

        private static string ToArgbHex(Color c)
        {
            if (c.R == 1 && c.G == 2 && c.B == 3) c = Color.FromRgb(1, 2, 4);
            return string.Format(CultureInfo.InvariantCulture, "#FF{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
        }

        private static void RgbToHls(double r, double g, double b, out double h, out double l, out double s)
        {
            double maxc_ = Math.Max(r, Math.Max(g, b));
            double minc_ = Math.Min(r, Math.Min(g, b));
            l = (minc_ + maxc_) / 2.0;
            if (Math.Abs(minc_ - maxc_) < 1e-9) { h = 0; s = 0; return; }
            double delta_ = maxc_ - minc_;
            s = l <= 0.5 ? delta_ / (maxc_ + minc_) : delta_ / (2.0 - maxc_ - minc_);
            double rc_ = (maxc_ - r) / delta_;
            double gc_ = (maxc_ - g) / delta_;
            double bc_ = (maxc_ - b) / delta_;
            if (Math.Abs(r - maxc_) < 1e-9) h = bc_ - gc_;
            else if (Math.Abs(g - maxc_) < 1e-9) h = 2.0 + rc_ - bc_;
            else h = 4.0 + gc_ - rc_;
            h = (h / 6.0) % 1.0;
            if (h < 0) h += 1.0;
        }

        private static void HlsToRgb(double h, double l, double s, out double r, out double g, out double b)
        {
            if (s <= 1e-9) { r = g = b = l; return; }
            double m2_ = l <= 0.5 ? l * (1.0 + s) : l + s - l * s;
            double m1_ = 2.0 * l - m2_;
            r = HueComponent(m1_, m2_, h + 1.0 / 3.0);
            g = HueComponent(m1_, m2_, h);
            b = HueComponent(m1_, m2_, h - 1.0 / 3.0);
        }

        private static double HueComponent(double m1, double m2, double hue)
        {
            hue = hue % 1.0;
            if (hue < 0) hue += 1.0;
            if (hue < 1.0 / 6.0) return m1 + (m2 - m1) * hue * 6.0;
            if (hue < 0.5) return m2;
            if (hue < 2.0 / 3.0) return m1 + (m2 - m1) * (2.0 / 3.0 - hue) * 6.0;
            return m1;
        }
    }
}
