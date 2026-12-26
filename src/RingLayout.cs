using System;

namespace CodexQuota
{
    public static class RingLayout
    {
        public static double GroupWidth(double ringSize, double ringGap, int ringCount)
        {
            return ringCount * ringSize + Math.Max(0,ringCount - 1) * ringGap;
        }
        public static double WindowWidth(double ringSize, double ringGap, int ringCount)
        {
            // Preserve the default 78/42 DIP window footprint and calibrated X offset.
            return GroupWidth(ringSize,ringGap,ringCount) + (ringCount > 1 ? 32 : 22);
        }
        public static double RingLeft(double width, double ringSize, double ringGap, int ringCount, int index)
        {
            return (width - GroupWidth(ringSize,ringGap,ringCount)) / 2 + index * (ringSize + ringGap);
        }
        public static double GroupWidth(double ringSize, double ringGap, int[] groupSizes, double groupGap)
        {
            if (groupSizes == null || groupSizes.Length == 0) return 0;
            double total_ = 0;
            int activeGroups_ = 0;
            for (int i_ = 0; i_ < groupSizes.Length; i_++)
            {
                if (groupSizes[i_] <= 0) continue;
                if (activeGroups_ > 0) total_ += groupGap;
                total_ += GroupWidth(ringSize, ringGap, groupSizes[i_]);
                activeGroups_++;
            }
            return total_;
        }
        public static double WindowWidth(double ringSize, double ringGap, int[] groupSizes, double groupGap)
        {
            int totalRings_ = 0;
            if (groupSizes != null)
            {
                for (int i_ = 0; i_ < groupSizes.Length; i_++)
                    if (groupSizes[i_] > 0) totalRings_ += groupSizes[i_];
            }
            return GroupWidth(ringSize, ringGap, groupSizes, groupGap) + (totalRings_ > 1 ? 32 : 22);
        }
        public static double RingLeft(double width, double ringSize, double ringGap, int[] groupSizes, double groupGap, int flatIndex)
        {
            double start_ = (width - GroupWidth(ringSize, ringGap, groupSizes, groupGap)) / 2;
            if (groupSizes == null || flatIndex < 0) return start_;
            double x_ = start_;
            int cursor_ = 0;
            bool firstActiveGroup_ = true;
            for (int g_ = 0; g_ < groupSizes.Length; g_++)
            {
                int size_ = groupSizes[g_];
                if (size_ <= 0) continue;
                if (!firstActiveGroup_) x_ += groupGap;
                firstActiveGroup_ = false;
                for (int i_ = 0; i_ < size_; i_++)
                {
                    if (cursor_ == flatIndex) return x_;
                    x_ += ringSize + (i_ < size_ - 1 ? ringGap : 0);
                    cursor_++;
                }
            }
            return x_;
        }
    }
}
