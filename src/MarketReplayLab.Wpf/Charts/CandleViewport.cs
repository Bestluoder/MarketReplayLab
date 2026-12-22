using System;
using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;

namespace MarketReplayLab.Wpf.Charts
{
    /// <summary>Pure display state over supplied (possibly replay-prefix) data; never trading state.</summary>
    public sealed class CandleViewport
    {
        private Bar firstBar;
        private IReadOnlyList<Bar> previousBars;
        private DateTimeOffset? savedTimeAnchor;
        private int total, desiredCount = CandleLayoutCalculator.DefaultVisibleBars;
        // Sparse previews/replay prefixes reserve slots, not fabricated future bars.
        private int? horizontalCapacity;
        private int minimumZoomOutCapacity;
        public int HorizontalCapacity => horizontalCapacity ?? VisibleCount;
        internal void PrepareLayout()
        {
            if (total == 0) return;
            if (!horizontalCapacity.HasValue)
            {
                horizontalCapacity = VisibleCount < 20 ? 60 : VisibleCount;
                minimumZoomOutCapacity = horizontalCapacity.Value;
            }
            desiredCount = horizontalCapacity.Value;
            FirstIndex = FollowLatest ? total - VisibleCount : Clamp(FirstIndex);
        }
        public int FirstIndex { get; private set; }
        public int VisibleCount => Math.Min(total, desiredCount);
        public bool FollowLatest { get; private set; } = true;
        public bool IsAutoFit { get; private set; } = true;
        public decimal MinimumPrice { get; private set; }
        public decimal MaximumPrice { get; private set; } = 1m;

        public void Update(IReadOnlyList<Bar> bars, bool preserveTimeAnchor = false)
        {
            int count = bars?.Count ?? 0;
            bool replaced = count < total || (count > 0 && !ReferenceEquals(firstBar, bars[0]));
            bool sameSymbol = count == 0 || firstBar == null || StringComparer.Ordinal.Equals(firstBar.Symbol, bars[0].Symbol);
            bool retain = preserveTimeAnchor && sameSymbol;
            if (retain && !FollowLatest && previousBars != null && previousBars.Count > 0)
            {
                int center = Math.Min(previousBars.Count - 1, FirstIndex + HorizontalCapacity / 2);
                savedTimeAnchor = previousBars[center].StartTimeUtc;
            }
            total = count; firstBar = count == 0 ? null : bars[0];
            previousBars = bars;
            if (replaced && !retain) Reset();
            if (retain && !FollowLatest && count > 0 && savedTimeAnchor.HasValue)
            {
                // Locate the same watched time in the new interval. Clamp only at available edges.
                int low = 0, high = count - 1, index = 0;
                while (low <= high)
                {
                    int middle = low + (high - low) / 2;
                    if (bars[middle].StartTimeUtc <= savedTimeAnchor.Value)
                    { index = middle; low = middle + 1; }
                    else high = middle - 1;
                }
                FirstIndex = Clamp(index - HorizontalCapacity / 2);
            }
            FirstIndex = FollowLatest ? total - VisibleCount : Clamp(FirstIndex);
        }
        public void Reset()
        {
            desiredCount = CandleLayoutCalculator.DefaultVisibleBars;
            horizontalCapacity = null;
            minimumZoomOutCapacity = 0;
            savedTimeAnchor = null;
            FollowLatest = true; IsAutoFit = true; FirstIndex = total - VisibleCount;
        }
        public bool FocusRange(IReadOnlyList<Bar> bars, ChartDataRange range)
        {
            int first, count;
            if (range == null || !range.TryLocate(bars, out first, out count)) return false;
            Update(bars);
            desiredCount = Math.Min(count, CandleLayoutCalculator.DefaultVisibleBars);
            horizontalCapacity = desiredCount;
            minimumZoomOutCapacity = desiredCount;
            FirstIndex = first + count - VisibleCount;
            FollowLatest = first + count == total; IsAutoFit = true;
            return true;
        }
        public void ZoomX(double factor, double anchorFraction)
        {
            if (total == 0 || !Finite(factor) || factor <= 0 || !Finite(anchorFraction)) return;
            double fraction = Math.Max(0, Math.Min(1, anchorFraction));
            int previousCapacity = HorizontalCapacity;
            double anchor = FirstIndex + previousCapacity * fraction;
            int maximum = Math.Min(Math.Max(total, minimumZoomOutCapacity), CandleLayoutCalculator.MaximumVisibleBars);
            desiredCount = (int)Math.Max(Math.Min(10, total), Math.Min(maximum, Math.Round(previousCapacity * factor)));
            horizontalCapacity = desiredCount;
            FirstIndex = Clamp((int)Math.Round(anchor - desiredCount * fraction));
            FollowLatest = FollowLatest && FirstIndex + VisibleCount == total;
        }
        public void PanX(int bars)
        {
            FirstIndex = (int)Math.Max(0L, Math.Min(total - VisibleCount, (long)FirstIndex + bars));
            FollowLatest = false;
        }
        public void ReturnToLatest()
        {
            FollowLatest = true;
            FirstIndex = Math.Max(0, total - VisibleCount);
        }
        public void FitData()
        {
            if (total == 0) return;
            desiredCount = Math.Min(total, CandleLayoutCalculator.MaximumVisibleBars);
            horizontalCapacity = desiredCount;
            minimumZoomOutCapacity = desiredCount;
            IsAutoFit = true;
            ReturnToLatest();
        }
        public void Reveal(int index)
        {
            if (index < 0 || index >= total || (index >= FirstIndex && index < FirstIndex + VisibleCount)) return;
            FirstIndex = Clamp(index - VisibleCount / 2); FollowLatest = false;
        }
        private int Clamp(int index) => Math.Max(0, Math.Min(total - VisibleCount, index));
        public void EnableAutoPrice() { IsAutoFit = true; }
        public void SetAutoRange(decimal minimum, decimal maximum, bool includePadding = false)
        {
            if (!IsAutoFit) return;
            if (minimum < 0m || maximum < minimum) throw new ArgumentOutOfRangeException(nameof(minimum));
            if (minimum == maximum)
            {
                decimal pad = Math.Max(0.0000000000000000000000000001m, maximum / 100m);
                minimum = Math.Max(0m, minimum - pad);
                maximum = maximum > decimal.MaxValue - pad ? decimal.MaxValue : maximum + pad;
            }
            else if (includePadding)
            {
                decimal pad = (maximum - minimum) / 20m;
                minimum = minimum < pad ? 0m : minimum - pad;
                maximum = maximum > decimal.MaxValue - pad ? decimal.MaxValue : maximum + pad;
            }
            MinimumPrice = minimum; MaximumPrice = maximum;
        }
        public void ZoomY(decimal factor, decimal anchorFraction)
        {
            if (factor <= 0m || anchorFraction < 0m || anchorFraction > 1m) return;
            try
            {
                decimal range = MaximumPrice - MinimumPrice;
                decimal anchor = MinimumPrice + range * anchorFraction;
                decimal span = checked(range * factor);
                SetManual(anchor - span * anchorFraction, anchor + span * (1m - anchorFraction));
            }
            catch (OverflowException) { /* Impossible gesture retains the complete prior viewport. */ }
        }
        public void PanY(decimal fraction)
        {
            try
            {
                decimal offset = checked((MaximumPrice - MinimumPrice) * fraction);
                SetManual(checked(MinimumPrice + offset), checked(MaximumPrice + offset));
            }
            catch (OverflowException) { }
        }
        private void SetManual(decimal minimum, decimal maximum)
        {
            if (minimum < 0m || maximum <= minimum) return;
            MinimumPrice = minimum; MaximumPrice = maximum; IsAutoFit = false;
        }
        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
