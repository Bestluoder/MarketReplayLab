using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using MarketReplayLab.Core.Portfolios;
using MarketReplayLab.Core.Runs;

namespace MarketReplayLab.Wpf.Charts
{
    public sealed class EquityCurvePoint
    {
        internal EquityCurvePoint(DateTimeOffset time, long sequence, PortfolioSnapshot portfolio, bool initial, bool faulted)
        { TimeUtc = time; EventSequence = sequence; Equity = portfolio.Equity; IsInitial = initial; IsFaulted = faulted; }
        public DateTimeOffset TimeUtc { get; }
        public long EventSequence { get; }
        public decimal Equity { get; }
        public bool IsInitial { get; }
        public bool IsFaulted { get; }
    }

    /// <summary>Read-only display projection, not a second account or performance calculator.</summary>
    public sealed class EquityCurveData
    {
        public EquityCurveData(PortfolioSnapshot initial, DateTimeOffset start, IReadOnlyList<HistoricalEquityPoint> history)
        {
            if (initial == null) throw new ArgumentNullException(nameof(initial));
            if (history == null) throw new ArgumentNullException(nameof(history));
            var points = new List<EquityCurvePoint> { new EquityCurvePoint(start.ToUniversalTime(), 0, initial, true, false) };
            var previous = initial;
            foreach (var point in history)
            {
                IsFaulted |= point.IsFaulted;
                // Failed booking preserves the exact previous snapshot: do not invent a close point.
                // A fault after a legitimate commit retains that evidence, explicitly marked as faulted.
                if (!point.IsFaulted || !ReferenceEquals(previous, point.Portfolio))
                    points.Add(new EquityCurvePoint(point.BarEndTimeUtc, point.EventSequence, point.Portfolio, false, point.IsFaulted));
                previous = point.Portfolio;
            }
            Points = points.AsReadOnly();
        }
        public IReadOnlyList<EquityCurvePoint> Points { get; }
        public bool IsFaulted { get; }
        public string Status => IsFaulted
            ? "Faulted: last committed account retained. Red open marker = fault event, not a successful Bar close valuation."
            : "Initial cash + processed Bar close valuations only. Dashed baseline = initial equity. No future Bars.";
    }

    public sealed class EquityCurveLayout
    {
        private EquityCurveLayout(IReadOnlyList<Point> points, decimal minimum, decimal maximum)
        { Points = points; Minimum = minimum; Maximum = maximum; }
        public IReadOnlyList<Point> Points { get; }
        public decimal Minimum { get; }
        public decimal Maximum { get; }
        public static EquityCurveLayout Calculate(EquityCurveData curve, double width, double height)
        {
            if (curve == null || width < 120 || height < 80 || double.IsInfinity(width) || double.IsInfinity(height)
                || double.IsNaN(width) || double.IsNaN(height))
                return new EquityCurveLayout(Array.AsReadOnly(new Point[0]), 0m, 0m);
            decimal min = curve.Points.Min(p => p.Equity), max = curve.Points.Max(p => p.Equity);
            long start = curve.Points[0].TimeUtc.UtcTicks, duration = curve.Points.Last().TimeUtc.UtcTicks - start;
            var points = curve.Points.Select(p => new Point(
                58 + (duration == 0 ? 0 : (double)(p.TimeUtc.UtcTicks - start) / duration) * (width - 78),
                22 + (max == min ? 0.5 : (double)((max - p.Equity) / (max - min))) * (height - 58))).ToList().AsReadOnly();
            return new EquityCurveLayout(points, min, max);
        }
    }

    /// <summary>Native, non-interactive rendering. No account, replay, selection or viewport mutations.</summary>
    public sealed class EquityChart : FrameworkElement
    {
        public static readonly DependencyProperty CurveProperty = DependencyProperty.Register(nameof(Curve), typeof(EquityCurveData),
            typeof(EquityChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public EquityCurveData Curve { get => (EquityCurveData)GetValue(CurveProperty); set => SetValue(CurveProperty, value); }
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            dc.DrawRectangle(Brushes.WhiteSmoke, null, new Rect(RenderSize));
            var layout = EquityCurveLayout.Calculate(Curve, ActualWidth, ActualHeight);
            if (layout.Points.Count == 0) { Text(dc, "No processed strategy equity.", 8, 8); return; }
            var baseline = new Pen(Brushes.Gray, 1) { DashStyle = DashStyles.Dash };
            dc.DrawLine(baseline, layout.Points[0], new Point(ActualWidth - 20, layout.Points[0].Y));
            for (int i = 1; i < layout.Points.Count; i++)
            {
                var pen = new Pen(Curve.Points[i].IsFaulted ? Brushes.Firebrick : Brushes.SteelBlue, 2);
                if (Curve.Points[i].IsFaulted) pen.DashStyle = DashStyles.Dash;
                dc.DrawLine(pen, layout.Points[i - 1], layout.Points[i]);
            }
            dc.DrawEllipse(Brushes.Gray, null, layout.Points[0], 3, 3);
            bool fault = Curve.Points.Last().IsFaulted;
            dc.DrawEllipse(fault ? Brushes.White : Brushes.SteelBlue, new Pen(fault ? Brushes.Firebrick : Brushes.SteelBlue, 1), layout.Points.Last(), 4, 4);
            Text(dc, layout.Maximum.ToString("0.########", CultureInfo.InvariantCulture), 2, 4);
            Text(dc, layout.Minimum.ToString("0.########", CultureInfo.InvariantCulture), 2, ActualHeight - 49);
            Text(dc, "Initial " + Curve.Points[0].Equity.ToString(CultureInfo.InvariantCulture)
                + "   Current " + Curve.Points.Last().Equity.ToString(CultureInfo.InvariantCulture), 90, 2);
            Text(dc, Curve.Points[0].TimeUtc.ToString("MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture), 58, ActualHeight - 25);
            if (ActualWidth > 420) Text(dc, Curve.Points.Last().TimeUtc.ToString("MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture), ActualWidth - 170, ActualHeight - 25);
        }
        private void Text(DrawingContext dc, string text, double x, double y)
        {
            dc.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, Brushes.DimGray, VisualTreeHelper.GetDpi(this).PixelsPerDip), new Point(x, y));
        }
    }
}
