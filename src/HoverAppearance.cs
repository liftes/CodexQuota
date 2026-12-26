using System;

namespace CodexQuota
{
    public sealed class HoverAppearance
    {
        public bool ShowTokenUsage {get;set;}
        public bool ShowCardRing {get;set;}
        public int TokenExpansionLevel { get; set; }
        public double TitleFontSize { get; set; }
        public double ValueFontSize { get; set; }
        public double HeatmapFontSize { get; set; }
        public double DetailFontSize { get; set; }
        public double ContentWidth { get; set; }

        public HoverAppearance()
        {
            ShowTokenUsage=true; ShowCardRing=true; TitleFontSize = 17; HeatmapFontSize = 11;
            ValueFontSize = 34;
            DetailFontSize = 13;
            ContentWidth = 460;
        }

        public HoverAppearance Normalize()
        {
            TitleFontSize = NormalizeNumber(TitleFontSize, 17, 10, 20);
            ValueFontSize = NormalizeNumber(ValueFontSize, 34, 16, 40);
            HeatmapFontSize = NormalizeNumber(HeatmapFontSize, 11, 8, 16);
            DetailFontSize = NormalizeNumber(DetailFontSize, 13, 10, 24);
            ContentWidth = NormalizeNumber(ContentWidth, 460, 240, 600);
            TokenExpansionLevel = Math.Max(0, Math.Min(2, TokenExpansionLevel));
            return this;
        }

        public HoverAppearance Clone()
        {
            return new HoverAppearance { ShowTokenUsage=ShowTokenUsage, ShowCardRing=ShowCardRing, TokenExpansionLevel=TokenExpansionLevel, TitleFontSize = TitleFontSize, ValueFontSize = ValueFontSize, HeatmapFontSize = HeatmapFontSize, DetailFontSize = DetailFontSize, ContentWidth = ContentWidth };
        }

        private static double NormalizeNumber(double value, double fallback, double minimum, double maximum)
        {
            return Double.IsNaN(value) || Double.IsInfinity(value) ? fallback : Math.Max(minimum, Math.Min(maximum, value));
        }
    }
}
