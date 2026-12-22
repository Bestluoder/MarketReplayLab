using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Indicators;

namespace MarketReplayLab.Wpf.Charts
{
    /// <summary>Immediate-mode rendering: default 300, at most 600 glyphs, no child controls per candle.</summary>
    public sealed class CandlestickChart : FrameworkElement
    {
        public static readonly DependencyProperty IndicatorSeriesProperty = DependencyProperty.Register(nameof(IndicatorSeries),
            typeof(IReadOnlyList<IIndicatorSeries>), typeof(CandlestickChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public IReadOnlyList<IIndicatorSeries> IndicatorSeries { get => (IReadOnlyList<IIndicatorSeries>)GetValue(IndicatorSeriesProperty); set => SetValue(IndicatorSeriesProperty, value); }
        public static readonly DependencyProperty DataRangeProperty = DependencyProperty.Register(nameof(DataRange),
            typeof(ChartDataRange), typeof(CandlestickChart), new FrameworkPropertyMetadata(null,
                FrameworkPropertyMetadataOptions.AffectsRender, (d, e) =>
                {
                    var chart = (CandlestickChart)d;
                    chart.viewport.FocusRange(chart.Bars, (ChartDataRange)e.NewValue);
                    chart.pointer = null; chart.CrosshairReadout = null; chart.layout = null;
                }));
        public ChartDataRange DataRange { get => (ChartDataRange)GetValue(DataRangeProperty); set => SetValue(DataRangeProperty, value); }
        public static readonly DependencyProperty FastSmaProperty = DependencyProperty.Register(nameof(FastSma), typeof(SmaSeries), typeof(CandlestickChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty SlowSmaProperty = DependencyProperty.Register(nameof(SlowSma), typeof(SmaSeries), typeof(CandlestickChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty ShowFastSmaProperty = DependencyProperty.Register(nameof(ShowFastSma), typeof(bool), typeof(CandlestickChart), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty ShowSlowSmaProperty = DependencyProperty.Register(nameof(ShowSlowSma), typeof(bool), typeof(CandlestickChart), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));
        public SmaSeries FastSma { get => (SmaSeries)GetValue(FastSmaProperty); set => SetValue(FastSmaProperty, value); }
        public SmaSeries SlowSma { get => (SmaSeries)GetValue(SlowSmaProperty); set => SetValue(SlowSmaProperty, value); }
        public bool ShowFastSma { get => (bool)GetValue(ShowFastSmaProperty); set => SetValue(ShowFastSmaProperty, value); }
        public bool ShowSlowSma { get => (bool)GetValue(ShowSlowSmaProperty); set => SetValue(ShowSlowSmaProperty, value); }
        public static readonly DependencyProperty BarsProperty = DependencyProperty.Register(nameof(Bars),
            typeof(IReadOnlyList<Bar>), typeof(CandlestickChart),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnBarsChanged));
        public IReadOnlyList<Bar> Bars { get => (IReadOnlyList<Bar>)GetValue(BarsProperty); set => SetValue(BarsProperty, value); }
        public static readonly DependencyProperty PreserveTimeAnchorProperty = DependencyProperty.Register(nameof(PreserveTimeAnchor),
            typeof(bool), typeof(CandlestickChart), new PropertyMetadata(false));
        public bool PreserveTimeAnchor { get => (bool)GetValue(PreserveTimeAnchorProperty); set => SetValue(PreserveTimeAnchorProperty, value); }
        public static readonly DependencyProperty InspectedBarProperty = DependencyProperty.Register(nameof(InspectedBar),
            typeof(Bar), typeof(CandlestickChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnInspectionChanged));
        public Bar InspectedBar { get => (Bar)GetValue(InspectedBarProperty); set => SetValue(InspectedBarProperty, value); }
        public static readonly DependencyProperty MarkersProperty = DependencyProperty.Register(nameof(Markers),
            typeof(IReadOnlyList<ChartMarker>), typeof(CandlestickChart),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public IReadOnlyList<ChartMarker> Markers { get => (IReadOnlyList<ChartMarker>)GetValue(MarkersProperty); set => SetValue(MarkersProperty, value); }

        public static readonly DependencyProperty ReplayViewModeProperty = DependencyProperty.Register(nameof(ReplayViewMode),
            typeof(string), typeof(CandlestickChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender,
                (d, e) => ((CandlestickChart)d).ResetViewport()));
        public string ReplayViewMode { get => (string)GetValue(ReplayViewModeProperty); set => SetValue(ReplayViewModeProperty, value); }
        public static readonly DependencyProperty ViewportResetTokenProperty = DependencyProperty.Register(nameof(ViewportResetToken),
            typeof(object), typeof(CandlestickChart), new FrameworkPropertyMetadata(null,
                (d, e) => ((CandlestickChart)d).ResetViewport()));
        public object ViewportResetToken { get => GetValue(ViewportResetTokenProperty); set => SetValue(ViewportResetTokenProperty, value); }
        private readonly CandleViewport viewport = new CandleViewport();
        private CandleLayout layout;
        private Point? pointer, dragOrigin;
        private double dragRemainder;
        private bool dragPrice;
        public ICommand ReturnToLatestCommand { get; }
        public ICommand FitDataCommand { get; }
        public ICommand AutoPriceCommand { get; }
        private static readonly DependencyPropertyKey NavigationMessagePropertyKey = DependencyProperty.RegisterReadOnly(
            nameof(NavigationMessage), typeof(string), typeof(CandlestickChart), new PropertyMetadata(null));
        public static readonly DependencyProperty NavigationMessageProperty = NavigationMessagePropertyKey.DependencyProperty;
        public string NavigationMessage => (string)GetValue(NavigationMessageProperty);
        public string CrosshairReadout { get; private set; }
        internal CandleLayout CurrentLayout => layout;
        internal void SetCrosshair(Point point) { pointer = point; InvalidateVisual(); }

        public CandlestickChart()
        {
            AutoPriceCommand = new MarketReplayLab.Wpf.Commands.RelayCommand(() =>
            {
                viewport.EnableAutoPrice(); SetValue(NavigationMessagePropertyKey, "Automatic price range restored.");
                pointer = null; CrosshairReadout = null; layout = null; InvalidateVisual();
            }, () => Bars != null && Bars.Count > 0);
            FitDataCommand = new MarketReplayLab.Wpf.Commands.RelayCommand(() =>
            {
                viewport.Update(Bars); viewport.FitData();
                SetValue(NavigationMessagePropertyKey, Bars.Count <= CandleLayoutCalculator.MaximumVisibleBars
                    ? string.Format(CultureInfo.InvariantCulture, "All {0} published bars fitted.", Bars.Count)
                    : string.Format(CultureInfo.InvariantCulture, "Latest {0} of {1} published bars fitted (display limit).", CandleLayoutCalculator.MaximumVisibleBars, Bars.Count));
                pointer = null; CrosshairReadout = null; layout = null; InvalidateVisual();
            }, () => Bars != null && Bars.Count > 0);
            ReturnToLatestCommand = new MarketReplayLab.Wpf.Commands.RelayCommand(() =>
            {
                viewport.Update(Bars); viewport.ReturnToLatest();
                SetValue(NavigationMessagePropertyKey, null);
                pointer = null; CrosshairReadout = null; layout = null; InvalidateVisual();
            }, () => Bars != null && Bars.Count > 0);
            ClipToBounds = true; Focusable = true;
            ToolTip = "Ctrl+wheel: time zoom | Wheel: page scroll | Drag: time pan | Shift+wheel/drag: price | Double-click: auto-fit + latest";
        }
        private static void OnBarsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var chart = (CandlestickChart)d;
            chart.viewport.Update(chart.Bars, chart.PreserveTimeAnchor); chart.pointer = null; chart.CrosshairReadout = null;
            chart.layout = null;
            chart.SetValue(NavigationMessagePropertyKey, null);
            ((MarketReplayLab.Wpf.Commands.RelayCommand)chart.FitDataCommand)?.RaiseCanExecuteChanged();
            ((MarketReplayLab.Wpf.Commands.RelayCommand)chart.AutoPriceCommand)?.RaiseCanExecuteChanged();
            ((MarketReplayLab.Wpf.Commands.RelayCommand)chart.ReturnToLatestCommand)?.RaiseCanExecuteChanged();
        }
        private static void OnInspectionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var chart = (CandlestickChart)d; chart.viewport.Update(chart.Bars);
            if (chart.Bars != null && e.NewValue != null)
                for (int i = 0; i < chart.Bars.Count; i++)
                    if (ReferenceEquals(chart.Bars[i], e.NewValue)) { chart.viewport.Reveal(i); break; }
            chart.layout = null;
        }
        public void ResetViewport()
        {
            SetValue(NavigationMessagePropertyKey, null);
            viewport.Update(Bars); viewport.Reset(); pointer = null; CrosshairReadout = null;
            layout = null; InvalidateVisual();
        }
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            if (ApplyWheel(e.GetPosition(this), e.Delta, Keyboard.Modifiers)) e.Handled = true;
        }
        internal bool ApplyWheel(Point p, int delta, ModifierKeys modifiers)
        {
            // Leave ordinary wheel events unhandled so the enclosing page can scroll.
            if (delta == 0 || (modifiers != ModifierKeys.Control && modifiers != ModifierKeys.Shift)) return false;
            if (layout == null || layout.Candles.Count == 0) return false;
            if (p.X < layout.PlotLeft || p.X > layout.PlotRight || p.Y < layout.PriceTop || p.Y > layout.PlotBottom) return false;
            double factor = delta > 0 ? 0.8 : 1.25;
            if ((modifiers & ModifierKeys.Shift) != 0)
            {
                if (p.Y > layout.PriceBottom) return false; // RSI Y remains fixed, not a second price axis.
                viewport.ZoomY((decimal)factor, (decimal)Math.Max(0, Math.Min(1, (layout.PriceBottom - p.Y) / (layout.PriceBottom - layout.PriceTop))));
            }
            else
            {
                int previous = viewport.HorizontalCapacity;
                viewport.ZoomX(factor, layout.BarCoordinate(p.X) / layout.HorizontalCapacity);
                SetValue(NavigationMessagePropertyKey, previous == viewport.HorizontalCapacity
                    ? (delta > 0 ? "Maximum zoom-in reached." : "Maximum zoom-out reached (available data / display limit).") : null);
            }
            pointer = p; InvalidateVisual(); return true;
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e); Focus();
            if (e.ClickCount == 2) { ResetViewport(); e.Handled = true; return; }
            if (layout == null || layout.HitTest(e.GetPosition(this).X) < 0) return;
            dragOrigin = e.GetPosition(this); dragRemainder = 0;
            dragPrice = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (dragPrice && (dragOrigin.Value.Y < layout.PriceTop || dragOrigin.Value.Y > layout.PriceBottom)) { dragOrigin = null; return; }
            CaptureMouse(); e.Handled = true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); Point p = e.GetPosition(this); SetCrosshair(p);
            if (dragOrigin.HasValue && IsMouseCaptured && layout != null && layout.Candles.Count > 0)
            {
                Point old = dragOrigin.Value;
                if (dragPrice) viewport.PanY((decimal)((p.Y - old.Y) / (layout.PriceBottom - layout.PriceTop)));
                else
                {
                    dragRemainder += layout.BarCoordinate(old.X) - layout.BarCoordinate(p.X);
                    int bars = (int)dragRemainder;
                    if (bars != 0) { viewport.PanX(bars); dragRemainder -= bars; }
                }
                dragOrigin = p;
            }
            InvalidateVisual();
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        { base.OnMouseLeftButtonUp(e); dragOrigin = null; if (IsMouseCaptured) ReleaseMouseCapture(); }
        protected override void OnLostMouseCapture(MouseEventArgs e)
        { base.OnLostMouseCapture(e); dragOrigin = null; }
        protected override void OnMouseLeave(MouseEventArgs e)
        { base.OnMouseLeave(e); if (!IsMouseCaptured) { pointer = null; CrosshairReadout = null; InvalidateVisual(); } }
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            dc.DrawRectangle(Brushes.WhiteSmoke, null, new Rect(RenderSize));
            layout = CandleLayoutCalculator.Calculate(Bars, ActualWidth, ActualHeight, InspectedBar, Markers, viewport,
                IndicatorSeries == null && ShowFastSma ? FastSma : null, IndicatorSeries == null && ShowSlowSma ? SlowSma : null, IndicatorSeries, includePricePadding: true);
            if (layout.Candles.Count == 0)
            {
                Text(dc, Bars == null || Bars.Count == 0 ? "No complete bars loaded." : "Enlarge the chart to display bars.", 12, 16);
                return;
            }
            DrawAxes(dc);
            dc.PushClip(new RectangleGeometry(new Rect(layout.PlotLeft, layout.PriceTop, layout.PlotWidth, layout.PriceBottom - layout.PriceTop)));
            foreach (CandleGlyph c in layout.Candles)
            {
                if (c.IsInspected)
                {
                    // Hollow frame leaves OHLC direction/body and volume readable.
                    dc.DrawRectangle(null, new Pen(Brushes.DodgerBlue, 2),
                        new Rect(c.X - c.Width / 2 - 3, layout.PriceTop, c.Width + 6, layout.PriceBottom - layout.PriceTop));
                }
                Brush color = c.Direction == CandleDirection.Bullish ? Brushes.SeaGreen
                    : c.Direction == CandleDirection.Bearish ? Brushes.Firebrick : Brushes.SlateGray;
                var pen = new Pen(color, 1);
                dc.DrawLine(pen, new Point(c.X, c.HighY), new Point(c.X, c.LowY));
                if (c.Direction == CandleDirection.Flat)
                    dc.DrawLine(new Pen(color, 2), new Point(c.X - c.Width / 2, c.BodyTop), new Point(c.X + c.Width / 2, c.BodyTop));
                else
                    dc.DrawRectangle(c.Direction == CandleDirection.Bullish ? Brushes.WhiteSmoke : color,
                        pen, new Rect(c.X - c.Width / 2, c.BodyTop, c.Width, c.BodyHeight));
            }
            DrawSma(dc, layout.FastSmaSegments, Brushes.DodgerBlue);
            DrawSma(dc, layout.SlowSmaSegments, Brushes.DarkOrange);
            foreach (var plot in layout.SmaPlots) DrawSma(dc, plot.Segments, SmaPalette.Color(plot.Period, plot.Kind), plot.Kind == IndicatorKind.EMA);
            foreach (var marker in layout.Markers)
            {
                bool up = marker.Kind == ChartMarkerKind.EnterLong || marker.Kind == ChartMarkerKind.Buy;
                bool signal = marker.Kind == ChartMarkerKind.EnterLong || marker.Kind == ChartMarkerKind.ExitLong;
                Brush color = up ? Brushes.DarkGreen : Brushes.DarkRed;
                double r = marker.Radius, direction = up ? -1 : 1;
                var shape = new StreamGeometry();
                using (var context = shape.Open())
                {
                    context.BeginFigure(new Point(marker.X, marker.Y + direction * r), true, true);
                    context.LineTo(new Point(marker.X - r, marker.Y - direction * r), true, false);
                    context.LineTo(new Point(marker.X + r, marker.Y - direction * r), true, false);
                }
                shape.Freeze();
                dc.DrawGeometry(signal ? Brushes.WhiteSmoke : color, new Pen(color, System.Math.Min(1.2, r / 2)), shape);
            }
            decimal latest = Bars[Bars.Count - 1].Close;
            double lastY = layout.PriceToY(latest);
            dc.DrawLine(new Pen(Brushes.RoyalBlue, 1) { DashStyle = DashStyles.Dash },
                new Point(layout.PlotLeft, lastY), new Point(layout.PlotRight, lastY));
            dc.Pop();
            foreach (var c in layout.Candles)
                if (c.VolumeHeight > 0)
                    dc.DrawRectangle(c.Direction == CandleDirection.Bullish ? Brushes.SeaGreen : c.Direction == CandleDirection.Bearish ? Brushes.Firebrick : Brushes.SlateGray,
                        null, new Rect(c.X - c.Width / 2, layout.VolumeBottom - c.VolumeHeight, c.Width, c.VolumeHeight));
            Text(dc, "V (source units)", layout.PlotRight + 4, layout.PriceBottom + 14);
            DrawRsiPanel(dc);
            if (lastY >= layout.PriceTop && lastY <= layout.PriceBottom && Math.Abs(lastY - CrosshairY()) >= 20)
                Badge(dc, latest.ToString("G10", CultureInfo.InvariantCulture), layout.PlotRight + 2, Math.Max(layout.PriceTop, lastY - 7), 103, Brushes.AliceBlue);
            Text(dc, string.Format(CultureInfo.InvariantCulture, "{0}  |  Bars {1}–{2} / {3}  |  {3} loaded / {6} visible  |  {4}  |  Price {5}",
                Bars[0].Symbol, layout.FirstIndex + 1, layout.FirstIndex + layout.Candles.Count, Bars.Count,
                viewport.FollowLatest ? "Follow latest" : "Manual time", viewport.IsAutoFit ? "auto" : "manual", layout.Candles.Count), 12, 6);
            DrawCrosshair(dc);
        }
        private void DrawAxes(DrawingContext dc)
        {
            var grid = new Pen(Brushes.Gainsboro, 0.6);
            double latestY = layout.PriceToY(Bars[Bars.Count - 1].Close);
            int intervals = Math.Max(1, (int)((layout.PriceBottom - layout.PriceTop) / 45));
            for (int i = 0; i <= intervals; i++)
            {
                double y = layout.PriceTop + (layout.PriceBottom - layout.PriceTop) * i / intervals;
                dc.DrawLine(grid, new Point(layout.PlotLeft, y), new Point(layout.PlotRight, y));
            }
            foreach (double y in layout.PriceTickPositions(latestY, CrosshairY()))
                Text(dc, layout.YToPrice(y).ToString("G10", CultureInfo.InvariantCulture), layout.PlotRight + 4, Math.Max(layout.PriceTop, y - 7));
            foreach (int index in layout.TimeTickIndices())
            {
                double x = layout.Candles[index].X;
                dc.DrawLine(grid, new Point(x, layout.PriceTop), new Point(x, layout.PlotBottom));
                Text(dc, layout.TimeTickLabel(index),
                    Math.Max(layout.PlotLeft, Math.Min(layout.PlotRight - 115, x - 45)), layout.PlotBottom + 3);
            }
            dc.DrawLine(grid, new Point(layout.PlotRight, layout.PriceTop), new Point(layout.PlotRight, layout.PlotBottom));
            dc.DrawLine(grid, new Point(layout.PlotLeft, layout.PriceBottom + 12), new Point(layout.PlotRight, layout.PriceBottom + 12));
        }
        private void DrawCrosshair(DrawingContext dc)
        {
            CrosshairReadout = null;
            if (!pointer.HasValue) return;
            Point p = pointer.Value; int index = layout.HitTest(p.X);
            if (index < 0 || p.Y < layout.PriceTop || p.Y > layout.PlotBottom) return;
            var bar = layout.VisibleBars[index - layout.FirstIndex];
            CrosshairReadout = string.Format(CultureInfo.InvariantCulture,
                "UTC [{0:O}, {1:O})\nO {2}   H {3}   L {4}   C {5}\nVolume {6} (source units)",
                bar.StartTimeUtc, bar.EndTimeUtc, bar.Open, bar.High, bar.Low, bar.Close, bar.Volume);
            if (IndicatorSeries == null)
                CrosshairReadout += "\n" + SmaReadout("Fast", FastSma, ShowFastSma, index) + "   " + SmaReadout("Slow", SlowSma, ShowSlowSma, index);
            else
                foreach (var series in IndicatorSeries)
                    CrosshairReadout += "\n" + series.Kind + " " + series.Period.ToString(CultureInfo.InvariantCulture) + ": " +
                        (CandleLayoutCalculator.Matches(Bars, series) && series.Values[index].HasValue
                            ? series.Values[index].Value.ToString(CultureInfo.InvariantCulture) : "N/A");
            var pen = new Pen(Brushes.DimGray, 1) { DashStyle = DashStyles.Dash };
            double x = layout.Candles[index - layout.FirstIndex].X;
            dc.DrawLine(pen, new Point(x, layout.PriceTop), new Point(x, layout.PlotBottom));
            if (p.Y <= layout.PriceBottom)
            {
                dc.DrawLine(pen, new Point(layout.PlotLeft, p.Y), new Point(layout.PlotRight, p.Y));
                Badge(dc, layout.YToPrice(p.Y).ToString("G10", CultureInfo.InvariantCulture), layout.PlotRight + 2, p.Y - 7, 103, Brushes.LightGray);
            }
            else if (layout.RsiPanel != null && p.Y >= layout.RsiPanel.Top)
            {
                dc.DrawLine(pen, new Point(layout.PlotLeft, p.Y), new Point(layout.PlotRight, p.Y));
                Badge(dc, "RSI " + layout.RsiPanel.YToValue(p.Y).ToString("0.##", CultureInfo.InvariantCulture), layout.PlotRight + 2, p.Y - 7, 103, Brushes.LightGray);
            }
            var text = MakeText(CrosshairReadout); text.MaxTextWidth = Math.Max(20, layout.PlotWidth - 16);
            dc.DrawRectangle(Brushes.FloralWhite, new Pen(Brushes.Silver, 1), new Rect(16, 32, Math.Min(layout.PlotWidth - 8, text.Width + 10), text.Height + 8));
            dc.DrawText(text, new Point(20, 36));
        }
        private void DrawRsiPanel(DrawingContext dc)
        {
            var panel = layout.RsiPanel;
            if (panel == null) return;
            var frame = new Pen(Brushes.SlateGray, 0.6);
            dc.DrawRectangle(null, frame, new Rect(layout.PlotLeft, panel.Top, layout.PlotWidth, panel.Bottom - panel.Top));
            var guide = new Pen(Brushes.Gray, 0.8) { DashStyle = DashStyles.Dash };
            foreach (decimal value in panel.ReferenceLevels)
            {
                double y = panel.ValueToY(value);
                dc.DrawLine(guide, new Point(layout.PlotLeft, y), new Point(layout.PlotRight, y));
                if (panel.Bottom - panel.Top >= 70) Text(dc, value.ToString(CultureInfo.InvariantCulture), layout.PlotRight + 4, y - 7);
            }
            Text(dc, "RSI · 30/70 guides", layout.PlotRight + 4, panel.Top - 17);
            Text(dc, "100", layout.PlotRight + 4, panel.Top);
            if (panel.Bottom - panel.Top >= 20) Text(dc, "0", layout.PlotRight + 4, panel.Bottom - 12);
            dc.PushClip(new RectangleGeometry(new Rect(layout.PlotLeft, panel.Top, layout.PlotWidth, panel.Bottom - panel.Top)));
            foreach (var plot in panel.Plots) DrawSma(dc, plot.Segments, SmaPalette.Color(plot.Period, plot.Kind));
            dc.Pop();
        }
        private static void DrawSma(DrawingContext dc, IReadOnlyList<SmaLineSegment> segments, Brush color, bool dashed = false)
        {
            var pen = new Pen(color, 1.6) { DashStyle = dashed ? DashStyles.Dash : DashStyles.Solid };
            foreach (var line in segments) dc.DrawLine(pen, new Point(line.X1, line.Y1), new Point(line.X2, line.Y2));
        }
        private string SmaReadout(string label, SmaSeries series, bool visible, int index)
        {
            string period = series == null ? "" : " (" + series.Period.ToString(CultureInfo.InvariantCulture) + ")";
            return label + " SMA" + period + ": " + (!visible ? "hidden" :
                CandleLayoutCalculator.Matches(Bars, series) && series.Values[index].HasValue
                ? series.Values[index].Value.ToString(CultureInfo.InvariantCulture) : "N/A");
        }
        private double CrosshairY()
        {
            if (!pointer.HasValue || layout.HitTest(pointer.Value.X) < 0 || pointer.Value.Y < layout.PriceTop || pointer.Value.Y > layout.PriceBottom)
                return double.NegativeInfinity;
            return pointer.Value.Y;
        }
        private void Badge(DrawingContext dc, string value, double x, double y, double width, Brush brush)
        {
            dc.DrawRectangle(brush, null, new Rect(x, y, width, 16)); Text(dc, value, x + 2, y);
        }
        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo); InvalidateVisual();
        }
        private FormattedText MakeText(string text)
        {
            return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, Brushes.DimGray, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
        private void Text(DrawingContext dc, string text, double x, double y)
        {
            var formatted = MakeText(text); formatted.MaxTextWidth = Math.Max(1, ActualWidth - x - 3);
            formatted.MaxLineCount = text.Contains("\n") ? 2 : 1;
            formatted.Trimming = TextTrimming.CharacterEllipsis; dc.DrawText(formatted, new Point(x, y));
        }
    }
}
