using System;
using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Indicators;

namespace MarketReplayLab.Wpf.Charts
{
    public enum CandleDirection { Bullish, Bearish, Flat }
    public enum ChartMarkerKind { EnterLong, ExitLong, Buy, Sell }

    /// <summary>Immutable display evidence, never a trading instruction. Bar identifies the owning chart candle;
    /// a display projection may use an aggregated candle without changing original run evidence.</summary>
    public sealed class ChartMarker
    {
        public ChartMarker(Bar bar, ChartMarkerKind kind, decimal price, long eventSequence)
        {
            Bar = bar ?? throw new ArgumentNullException(nameof(bar));
            if (!Enum.IsDefined(typeof(ChartMarkerKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));
            if (price <= 0) throw new ArgumentOutOfRangeException(nameof(price));
            if (eventSequence <= 0) throw new ArgumentOutOfRangeException(nameof(eventSequence));
            Kind = kind; Price = price; EventSequence = eventSequence;
        }
        public Bar Bar { get; }
        public ChartMarkerKind Kind { get; }
        public decimal Price { get; }
        public long EventSequence { get; }
    }

    public sealed class MarkerGlyph
    {
        internal MarkerGlyph(double x, double y, double radius, ChartMarkerKind kind)
        { X = x; Y = y; Radius = radius; Kind = kind; }
        public double X { get; }
        public double Y { get; }
        public double Radius { get; }
        public ChartMarkerKind Kind { get; }
    }

    public sealed class CandleGlyph
    {
        internal CandleGlyph(double x, double width, double high, double low, double top, double height,
            double volumeHeight, CandleDirection direction, bool isInspected)
        {
            X = x; Width = width; HighY = high; LowY = low; BodyTop = top; BodyHeight = height;
            VolumeHeight = volumeHeight; Direction = direction; IsInspected = isInspected;
        }
        public double X { get; }
        public double Width { get; }
        public double HighY { get; }
        public double LowY { get; }
        public double BodyTop { get; }
        public double BodyHeight { get; }
        public double VolumeHeight { get; }
        public CandleDirection Direction { get; }
        public bool IsInspected { get; }
    }

    public sealed class SmaLineSegment
    {
        internal SmaLineSegment(double x1, double y1, double x2, double y2)
        { X1 = x1; Y1 = y1; X2 = x2; Y2 = y2; }
        public double X1 { get; }
        public double Y1 { get; }
        public double X2 { get; }
        public double Y2 { get; }
    }

    public sealed class CandleLayout
    {
        internal CandleLayout(List<CandleGlyph> candles, decimal min, decimal max, DateTimeOffset? start,
            DateTimeOffset? end, double volumeBottom, double priceBottom, List<MarkerGlyph> markers = null,
            List<Bar> bars = null, int first = 0, double plotWidth = 0,
            List<SmaLineSegment> fast = null, List<SmaLineSegment> slow = null, List<SmaPlot> plots = null, RsiPanelLayout rsiPanel = null, int? horizontalCapacity = null)
        {
            Candles = candles.AsReadOnly(); MinimumPrice = min; MaximumPrice = max;
            StartTimeUtc = start; EndTimeUtc = end; VolumeBottom = volumeBottom; PriceBottom = priceBottom;
            Markers = (markers ?? new List<MarkerGlyph>()).AsReadOnly();
            VisibleBars = (bars ?? new List<Bar>()).AsReadOnly(); FirstIndex = first; PlotWidth = plotWidth;
            FastSmaSegments = (fast ?? new List<SmaLineSegment>()).AsReadOnly();
            SlowSmaSegments = (slow ?? new List<SmaLineSegment>()).AsReadOnly();
            SmaPlots = (plots ?? new List<SmaPlot>()).AsReadOnly();
            RsiPanel = rsiPanel;
            HorizontalCapacity = horizontalCapacity ?? VisibleBars.Count;
        }
        public RsiPanelLayout RsiPanel { get; }
        public double PlotBottom => RsiPanel?.Bottom ?? VolumeBottom;
        public IReadOnlyList<SmaPlot> SmaPlots { get; }
        public IReadOnlyList<SmaLineSegment> FastSmaSegments { get; }
        public IReadOnlyList<SmaLineSegment> SlowSmaSegments { get; }
        public IReadOnlyList<CandleGlyph> Candles { get; }
        public IReadOnlyList<MarkerGlyph> Markers { get; }
        public decimal MinimumPrice { get; }
        public decimal MaximumPrice { get; }
        public DateTimeOffset? StartTimeUtc { get; }
        public DateTimeOffset? EndTimeUtc { get; }
        public double VolumeBottom { get; }
        public double PriceBottom { get; }
        public IReadOnlyList<Bar> VisibleBars { get; }
        public int FirstIndex { get; }
        public double PlotWidth { get; }
        public double PlotLeft => 12;
        public double PlotRight => PlotLeft + PlotWidth;
        public int HorizontalCapacity { get; }
        public double BarSpacing => HorizontalCapacity == 0 ? 0 : PlotWidth / HorizontalCapacity;
        public double BarCoordinate(double x) => BarSpacing <= 0 ? 0 : (x - PlotLeft) / BarSpacing;
        public double PriceTop => 28;
        public int HitTest(double x)
        {
            if (VisibleBars.Count == 0 || double.IsNaN(x) || x < PlotLeft || x >= PlotRight) return -1;
            int index = (int)BarCoordinate(x);
            return index >= VisibleBars.Count ? -1 : FirstIndex + index;
        }
        public double PriceToY(decimal price)
        {
            if (MinimumPrice == MaximumPrice) return (PriceTop + PriceBottom) / 2;
            try { return Math.Max(-1000000, Math.Min(1000000, PriceTop + (double)((MaximumPrice - price) / (MaximumPrice - MinimumPrice)) * (PriceBottom - PriceTop))); }
            catch (OverflowException) { return price > MaximumPrice ? -1000000 : 1000000; }
        }
        public decimal YToPrice(double y)
        {
            decimal fraction = (decimal)Math.Max(0, Math.Min(1, (PriceBottom - y) / (PriceBottom - PriceTop)));
            return MinimumPrice + (MaximumPrice - MinimumPrice) * fraction;
        }
        public string TimeTickLabel(int index)
        {
            var bar = VisibleBars[index];
            var start = bar.StartTimeUtc.ToUniversalTime();
            var duration = bar.EndTimeUtc - bar.StartTimeUtc;
            // Use the displayed candle, never the independently selected run interval.
            // Retain non-midnight origins even for long fixed periods.
            string format = duration >= TimeSpan.FromDays(1) && start.TimeOfDay == TimeSpan.Zero
                ? "yyyy-MM-dd\n'UTC'"
                : duration < TimeSpan.FromMinutes(1) || start.Second != 0
                    ? "yyyy-MM-dd\nHH:mm:ss 'UTC'" : "yyyy-MM-dd\nHH:mm 'UTC'";
            return start.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
        }

        public IReadOnlyList<int> TimeTickIndices(double minimumSpacing = 140)
        {
            var result = new List<int>();
            if (VisibleBars.Count == 0 || minimumSpacing <= 0 || double.IsNaN(minimumSpacing)) return result.AsReadOnly();
            double lastX = double.NegativeInfinity;
            for (int i = 0; i < Candles.Count; i++)
            {
                double x = Math.Max(PlotLeft, Math.Min(PlotRight - 115, Candles[i].X - 45));
                if (x - lastX < minimumSpacing) continue;
                result.Add(i); lastX = x;
            }
            return result.AsReadOnly();
        }
        public IReadOnlyList<double> PriceTickPositions(params double[] reservedY)
        {
            var result = new List<double>();
            if (VisibleBars.Count == 0) return result.AsReadOnly();
            int intervals = Math.Max(1, (int)((PriceBottom - PriceTop) / 45));
            for (int i = 0; i <= intervals; i++)
            {
                double y = PriceTop + (PriceBottom - PriceTop) * i / intervals;
                bool overlaps = false;
                foreach (double reserved in reservedY) if (Math.Abs(y - reserved) < 20) overlaps = true;
                if (!overlaps) result.Add(y);
            }
            return result.AsReadOnly();
        }
    }

    /// <summary>Pure DIP coordinates, no WPF objects. Equally spaced observed bars; gaps are not filled.</summary>
    public sealed class SmaPlot
    {
        internal SmaPlot(IndicatorKind kind, int period, List<SmaLineSegment> segments) { Kind = kind; Period = period; Segments = segments.AsReadOnly(); }
        public IndicatorKind Kind { get; }
        public int Period { get; }
        public IReadOnlyList<SmaLineSegment> Segments { get; }
    }

    public static class CandleLayoutCalculator
    {
        private sealed class BarIdentityComparer : IEqualityComparer<Bar>
        {
            internal static readonly BarIdentityComparer Instance = new BarIdentityComparer();
            public bool Equals(Bar x, Bar y) => ReferenceEquals(x, y);
            public int GetHashCode(Bar bar) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(bar);
        }
        public const int DefaultVisibleBars = 300;
        public const int MaximumVisibleBars = 600;
        public static CandleLayout Calculate(IReadOnlyList<Bar> bars, double width, double height, Bar inspectedBar = null,
            IReadOnlyList<ChartMarker> markers = null, CandleViewport viewport = null,
            SmaSeries fastSma = null, SmaSeries slowSma = null, IReadOnlyList<IIndicatorSeries> indicatorSeries = null, bool includePricePadding = false)
        {
            var glyphs = new List<CandleGlyph>();
            if (bars == null || bars.Count == 0 || width < 180 || height < 120 ||
                double.IsNaN(width) || double.IsNaN(height) || double.IsInfinity(width) || double.IsInfinity(height))
                return new CandleLayout(glyphs, 0, 0, null, null, 0, 0);
            viewport?.Update(bars);
            viewport?.PrepareLayout();
            int first = viewport == null ? Math.Max(0, bars.Count - DefaultVisibleBars) : viewport.FirstIndex;
            int inspected = -1;
            if (inspectedBar != null)
                for (int i = 0; i < bars.Count; i++) if (ReferenceEquals(bars[i], inspectedBar)) { inspected = i; break; }
            // Only the viewport moves; callers retain the original dataset and replay cursor.
            if (viewport == null && inspected >= 0 && inspected < first) first = Math.Max(0, inspected - DefaultVisibleBars / 2);
            int end = Math.Min(bars.Count, first + (viewport?.VisibleCount ?? DefaultVisibleBars));
            decimal min = bars[first].Low, max = bars[first].High, maxVolume = 0;
            if (!Matches(bars, fastSma)) fastSma = null;
            if (!Matches(bars, slowSma)) slowSma = null;
            var validSeries = new List<IIndicatorSeries>();
            if (indicatorSeries != null)
                foreach (var series in indicatorSeries) if (Matches(bars, series)) validSeries.Add(series);
            var scaleSeries = new List<IIndicatorSeries>();
            bool hasRsi = false;
            foreach (var series in validSeries)
                if (series.Kind == IndicatorKind.RSI) hasRsi = true; else scaleSeries.Add(series);
            if (fastSma != null) scaleSeries.Add(fastSma);
            if (slowSma != null) scaleSeries.Add(slowSma);
            for (int i = first; i < end; i++)
            {
                min = Math.Min(min, bars[i].Low); max = Math.Max(max, bars[i].High);
                maxVolume = Math.Max(maxVolume, bars[i].Volume);
                foreach (var series in scaleSeries)
                    if (series != null && series.Values[i].HasValue)
                    { min = Math.Min(min, series.Values[i].Value); max = Math.Max(max, series.Values[i].Value); }
            }
            var visibleMarkers = new List<KeyValuePair<int, ChartMarker>>();
            if (markers != null)
            {
                var visibleIndices = new Dictionary<Bar, int>(BarIdentityComparer.Instance);
                for (int i = first; i < end; i++)
                    if (!visibleIndices.ContainsKey(bars[i])) visibleIndices.Add(bars[i], i);
                foreach (var marker in markers)
                {
                    if (marker == null) continue;
                    int index;
                    if (!visibleIndices.TryGetValue(marker.Bar, out index)) continue;
                    visibleMarkers.Add(new KeyValuePair<int, ChartMarker>(index, marker));
                    // Slippage can put a fill outside OHLC; do not clamp its price.
                    min = Math.Min(min, marker.Price); max = Math.Max(max, marker.Price);
                }
            }
            // Reserve top/time labels and a 24-DIP separator before splitting plot space.
            // Both panels retain positive height at the minimum supported chart size.
            double plotHeight = height - 84, priceHeight = plotHeight * 0.72;
            double priceBottom = 28 + priceHeight, volumeBottom = height - 32;
            double volumeHeight = plotHeight * 0.28;
            RsiPanelLayout rsiPanel = null;
            if (hasRsi)
            {
                // Shared X geometry; RSI never enters the price autoscale or price pan/zoom.
                // Keep the no-RSI layout byte-for-byte equivalent in its arithmetic.
                double usable = height - 100;
                priceBottom = 28 + usable * 0.50;
                volumeHeight = usable * 0.18;
                volumeBottom = priceBottom + 24 + volumeHeight;
                rsiPanel = new RsiPanelLayout(volumeBottom + 16, height - 32, new List<SmaPlot>());
            }
            if (viewport != null)
            {
                viewport.SetAutoRange(min, max, includePricePadding);
                min = viewport.MinimumPrice; max = viewport.MaximumPrice;
            }
            // Ratios are computed before converting to double; close decimal prices stay distinct.
            // No multiplication in decimal: decimal.MaxValue inputs cannot overflow the scale.
            var visible = new List<Bar>();
            for (int i = first; i < end; i++) visible.Add(bars[i]);
            var coordinates = new CandleLayout(glyphs, min, max, bars[first].StartTimeUtc, bars[end - 1].EndTimeUtc,
                volumeBottom, priceBottom, null, visible, first, width - 120, horizontalCapacity: viewport?.HorizontalCapacity);
            double slot = coordinates.BarSpacing;
            Func<decimal, double> y = coordinates.PriceToY;
            for (int i = first; i < end; i++)
            {
                Bar b = bars[i];
                double open = y(b.Open), close = y(b.Close);
                double bodyHeight = Math.Max(1, Math.Abs(open - close));
                double bodyTop = viewport == null ? Math.Min(priceBottom - bodyHeight, Math.Min(open, close)) : Math.Min(open, close);
                glyphs.Add(new CandleGlyph(12 + (i - first + 0.5) * slot, Math.Max(0.25, slot * 0.65),
                    y(b.High), y(b.Low), bodyTop, bodyHeight,
                    maxVolume == 0 ? 0 : (double)(b.Volume / maxVolume) * volumeHeight,
                    b.Close > b.Open ? CandleDirection.Bullish : b.Close < b.Open ? CandleDirection.Bearish : CandleDirection.Flat, i == inspected));
            }
            var markerGlyphs = new List<MarkerGlyph>();
            foreach (var pair in visibleMarkers)
            {
                bool signal = pair.Value.Kind == ChartMarkerKind.EnterLong || pair.Value.Kind == ChartMarkerKind.ExitLong;
                var candle = glyphs[pair.Key - first];
                double radius = Math.Min(4, slot * 0.07);
                double offset = Math.Min(slot * 0.42, candle.Width / 2 + radius + 5);
                markerGlyphs.Add(new MarkerGlyph(candle.X + (signal ? -offset : offset), y(pair.Value.Price), radius, pair.Value.Kind));
            }
            var plots = new List<SmaPlot>();
            var rsiPlots = new List<SmaPlot>();
            foreach (var series in validSeries)
                if (series.Kind == IndicatorKind.RSI)
                    rsiPlots.Add(new SmaPlot(series.Kind, series.Period, Segments(series, first, end, glyphs, rsiPanel.ValueToY)));
                else plots.Add(new SmaPlot(series.Kind, series.Period, Segments(series, first, end, glyphs, y)));
            if (rsiPanel != null) rsiPanel = new RsiPanelLayout(rsiPanel.Top, rsiPanel.Bottom, rsiPlots);
            return new CandleLayout(glyphs, min, max, bars[first].StartTimeUtc, bars[end - 1].EndTimeUtc,
                volumeBottom, priceBottom, markerGlyphs, visible, first, width - 120,
                Segments(fastSma, first, end, glyphs, y), Segments(slowSma, first, end, glyphs, y), plots, rsiPanel, viewport?.HorizontalCapacity);
        }
        internal static bool Matches(IReadOnlyList<Bar> bars, IIndicatorSeries series)
        {
            if (bars == null || series == null || bars.Count != series.Bars.Count || bars.Count != series.Values.Count) return false;
            for (int i = 0; i < bars.Count; i++) if (!ReferenceEquals(bars[i], series.Bars[i])) return false;
            return true;
        }
        private static List<SmaLineSegment> Segments(IIndicatorSeries series, int first, int end,
            List<CandleGlyph> glyphs, Func<decimal, double> y)
        {
            var result = new List<SmaLineSegment>();
            if (series != null)
                for (int i = first + 1; i < end; i++)
                    if (series.Values[i - 1].HasValue && series.Values[i].HasValue)
                        result.Add(new SmaLineSegment(glyphs[i - first - 1].X, y(series.Values[i - 1].Value),
                            glyphs[i - first].X, y(series.Values[i].Value)));
            return result;
        }
    }

    /// <summary>Pure fixed 0..100 RSI geometry, sharing candle X coordinates. No trading thresholds.</summary>
    public sealed class RsiPanelLayout
    {
        internal RsiPanelLayout(double top, double bottom, List<SmaPlot> plots)
        { Top = top; Bottom = bottom; Plots = plots.AsReadOnly(); }
        public double Top { get; }
        public double Bottom { get; }
        public IReadOnlyList<SmaPlot> Plots { get; }
        public IReadOnlyList<decimal> ReferenceLevels { get; } = Array.AsReadOnly(new[] { 30m, 70m });
        public double ValueToY(decimal value)
        {
            if (value < 0m || value > 100m) throw new ArgumentOutOfRangeException(nameof(value));
            return Top + (double)((100m - value) / 100m) * (Bottom - Top);
        }
        public decimal YToValue(double y) => 100m * (decimal)Math.Max(0, Math.Min(1, (Bottom - y) / (Bottom - Top)));
    }
}
