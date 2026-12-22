using System;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Wpf.Charts;
using MarketReplayLab.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class CandleViewportTests
    {
        [TestMethod]
        public void TimeLabelsUseActualDisplayedBarDurationAndUtcWithoutChangingBars()
        {
            var start = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
            var intervals = new[] { TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1),
                TimeSpan.FromMinutes(3), TimeSpan.FromHours(4), TimeSpan.FromDays(1), TimeSpan.FromDays(31) };
            var expected = new[] { "2026-10-01\n00:00:00 UTC", "2026-10-01\n00:00 UTC",
                "2026-10-01\n00:00 UTC", "2026-10-01\n00:00 UTC", "2026-10-01\nUTC", "2026-10-01\nUTC" };
            for (int i = 0; i < intervals.Length; i++)
            {
                var bar = new Bar("BTCUSDT", start, start.Add(intervals[i]), 100m, 101m, 99m, 100m, 0.125m);
                var layout = CandleLayoutCalculator.Calculate(new[] { bar }, 600, 400);
                Assert.AreEqual(expected[i], layout.TimeTickLabel(0));
                Assert.AreSame(bar, layout.VisibleBars[0]);
            }
        }

        [TestMethod]
        public void DisplayReplacementPreservesTimeAnchorZoomAndManualPanAcrossPrefixes()
        {
            var bars = Bars(900);
            var viewport = new CandleViewport();
            viewport.FocusRange(bars, new ChartDataRange(T.AddMinutes(300), T.AddMinutes(360)));
            viewport.SetAutoRange(95m, 105m); viewport.ZoomY(0.5m, 0.5m);
            var coarse = new BarResampler().Resample("fixture", new HistoricalBarRequest("BTCUSDT", T,
                T.AddMinutes(900), TimeSpan.FromMinutes(3)), TimeSpan.FromMinutes(1), bars, T).Bars;
            viewport.Update(coarse, true);
            Assert.AreEqual(80, viewport.FirstIndex);
            Assert.AreEqual(60, viewport.HorizontalCapacity);
            Assert.IsFalse(viewport.FollowLatest); Assert.IsFalse(viewport.IsAutoFit);
            Assert.AreEqual(97.5m, viewport.MinimumPrice); Assert.AreEqual(102.5m, viewport.MaximumPrice);
            var rebuilt = new BarResampler().Resample("fixture", new HistoricalBarRequest("BTCUSDT", T,
                T.AddMinutes(903), TimeSpan.FromMinutes(3)), TimeSpan.FromMinutes(1), Bars(903), T).Bars;
            viewport.Update(rebuilt, true);
            Assert.AreEqual(80, viewport.FirstIndex); Assert.IsFalse(viewport.FollowLatest);
            viewport.Update(new Bar[0], true);
            viewport.Update(rebuilt, true);
            Assert.AreEqual(80, viewport.FirstIndex); Assert.AreEqual(60, viewport.HorizontalCapacity);
            viewport.Update(bars, true);
            Assert.AreEqual(300, viewport.FirstIndex);
            viewport.ReturnToLatest(); viewport.Update(rebuilt, true);
            Assert.IsTrue(viewport.FollowLatest); Assert.AreEqual(241, viewport.FirstIndex);
            viewport.Reset(); Assert.IsTrue(viewport.IsAutoFit);
            Assert.AreEqual(1, viewport.FirstIndex); // explicit reset still uses the default300
        }

        [TestMethod]
        public void MarkerLookupPreservesInputOrderAndReferenceIdentity()
        {
            var bars = Bars(40);
            var equalButForeign = new Bar("BTCUSDT", T.AddMinutes(2), T.AddMinutes(3), 100m, 105m, 95m, 101m, 0.125m);
            var markers = new[]
            {
                new ChartMarker(bars[2], ChartMarkerKind.Buy, 101m, 3),
                new ChartMarker(equalButForeign, ChartMarkerKind.Sell, 999m, 4),
                null,
                new ChartMarker(bars[2], ChartMarkerKind.EnterLong, 101m, 1)
            };
            var layout = CandleLayoutCalculator.Calculate(bars, 1320, 400, null, markers);
            Assert.AreEqual(2, layout.Markers.Count);
            Assert.AreEqual(ChartMarkerKind.Buy, layout.Markers[0].Kind);
            Assert.AreEqual(ChartMarkerKind.EnterLong, layout.Markers[1].Kind);
            Assert.AreEqual(99.6d, layout.Markers[0].X, 0.0001);
            Assert.AreEqual(74.4d, layout.Markers[1].X, 0.0001);
            Assert.AreEqual(105m, layout.MaximumPrice);
            Assert.AreSame(bars[2], markers[0].Bar);
        }

        [TestMethod]
        public void DenseHistoryRenderingRetainsBoundedGeometryAndRecordsCost()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    foreach (int count in new[] { 1000, 10000 })
                    {
                        var bars = Bars(count);
                        var markers = bars.Select((bar, index) => new ChartMarker(bar, ChartMarkerKind.Buy, 101m, index + 1)).ToArray();
                        var chart = new CandlestickChart { Bars = bars, Markers = markers };
                        Render(chart, 1320, 600, 96); // warm-up excluded
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        for (int i = 0; i < 10; i++)
                        {
                            chart.SetCrosshair(new Point(100 + i, 100));
                            Render(chart, 1320, 600, 96);
                        }
                        watch.Stop();
                        Console.WriteLine("Chart render baseline: loaded={0}, markers={0}, visible=300, frames=10, elapsedMs={1}", count, watch.Elapsed.TotalMilliseconds);
                        Assert.AreEqual(300, chart.CurrentLayout.Candles.Count);
                        Assert.AreEqual(300, chart.CurrentLayout.Markers.Count);
                        Assert.AreSame(bars[count - 1], chart.CurrentLayout.VisibleBars[299]);
                        Assert.AreEqual(4d, chart.CurrentLayout.BarSpacing);
                        Assert.AreSame(bars, chart.Bars);
                        Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(chart));
                    }
                }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(30)));
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        [TestMethod]
        public void ExpandedCapacityRenderingMeasuresBothDensitiesAndResetsToDefault()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var bars = Bars(10000);
                    var markers = bars.Select((bar, index) => new ChartMarker(bar, ChartMarkerKind.Buy, 101m, index + 1)).ToArray();
                    var chart = new CandlestickChart { Bars = bars, Markers = markers };
                    foreach (int count in new[] { 300, 600 })
                    {
                        if (count == 600) chart.FitDataCommand.Execute(null);
                        Render(chart, 1320, 600, 96);
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        for (int i = 0; i < 10; i++)
                        {
                            chart.SetCrosshair(new Point(100 + i, 100));
                            Render(chart, 1320, 600, 96);
                        }
                        watch.Stop();
                        Console.WriteLine("Capacity experiment: loaded=10000, visible={0}, frames=10, elapsedMs={1}", count, watch.Elapsed.TotalMilliseconds);
                        Assert.AreEqual(count, chart.CurrentLayout.Candles.Count);
                        Assert.AreEqual(count, chart.CurrentLayout.Markers.Count);
                        Assert.AreSame(bars[9999], chart.CurrentLayout.VisibleBars[count - 1]);
                        Assert.AreEqual(count == 300 ? 4d : 2d, chart.CurrentLayout.BarSpacing);
                        Assert.AreSame(bars, chart.Bars);
                        Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(chart));
                    }
                    chart.ResetViewport(); Render(chart, 1320, 600, 96);
                    Assert.AreEqual(300, chart.CurrentLayout.Candles.Count);
                    chart.ApplyWheel(new Point(600, 100), -120, System.Windows.Input.ModifierKeys.Control);
                    Render(chart, 1320, 600, 96);
                    Assert.IsTrue(chart.CurrentLayout.Candles.Count > 300);
                    Assert.IsTrue(chart.CurrentLayout.Candles.Count <= 600);
                }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(30)));
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        [TestMethod]
        public void AutoPriceAddsPaddingAndRestoresOnlyPriceAxis()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var bars = Bars(100); var chart = new CandlestickChart();
                    Assert.IsFalse(chart.AutoPriceCommand.CanExecute(null));
                    chart.Bars = bars; Render(chart, 1120, 400, 96);
                    Assert.AreEqual(94.5m, chart.CurrentLayout.MinimumPrice);
                    Assert.AreEqual(105.5m, chart.CurrentLayout.MaximumPrice);
                    chart.ApplyWheel(new Point(512, 100), 120, System.Windows.Input.ModifierKeys.Control);
                    Render(chart, 1120, 400, 96);
                    chart.ApplyWheel(new Point(512, 100), 120, System.Windows.Input.ModifierKeys.Shift);
                    Render(chart, 1120, 400, 96);
                    Assert.IsTrue(chart.CurrentLayout.MaximumPrice - chart.CurrentLayout.MinimumPrice < 11m);
                    chart.AutoPriceCommand.Execute(null); Render(chart, 1120, 400, 96);
                    Assert.AreEqual(94.5m, chart.CurrentLayout.MinimumPrice);
                    Assert.AreEqual(105.5m, chart.CurrentLayout.MaximumPrice);
                    Assert.AreEqual(10, chart.CurrentLayout.FirstIndex);
                    Assert.AreEqual(80, chart.CurrentLayout.Candles.Count);
                    Assert.AreSame(bars, chart.Bars);
                    chart.Bars = new[] { new Bar("BTCUSDT", T, T.AddMinutes(1), decimal.MaxValue, decimal.MaxValue, 1m, 1m, 0m) };
                    Render(chart, 1120, 400, 96);
                    Assert.AreEqual(0m, chart.CurrentLayout.MinimumPrice);
                    Assert.AreEqual(decimal.MaxValue, chart.CurrentLayout.MaximumPrice);
                }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(20)));
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        [TestMethod]
        public void FitDataAndZoomLimitsReportTruthfullyWithoutChangingPublishedData()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var chart = new CandlestickChart();
                    Assert.IsFalse(chart.FitDataCommand.CanExecute(null));
                    var bars = Bars(12); chart.Bars = bars; Render(chart, 720, 400, 96);
                    chart.FitDataCommand.Execute(null); Render(chart, 720, 400, 96);
                    Assert.AreEqual(50d, chart.CurrentLayout.BarSpacing);
                    StringAssert.Contains(chart.NavigationMessage, "All 12");
                    Assert.AreSame(bars, chart.Bars);
                    for (int i = 0; i < 20; i++)
                    { chart.ApplyWheel(new Point(312, 100), 120, System.Windows.Input.ModifierKeys.Control); Render(chart, 720, 400, 96); }
                    StringAssert.Contains(chart.NavigationMessage, "Maximum zoom-in");
                    chart.ApplyWheel(new Point(312, 100), -120, System.Windows.Input.ModifierKeys.Control);
                    Assert.IsNull(chart.NavigationMessage);
                    chart.Bars = Bars(700); Render(chart, 720, 400, 96);
                    chart.FitDataCommand.Execute(null); Render(chart, 720, 400, 96);
                    Assert.AreEqual(600, chart.CurrentLayout.Candles.Count);
                    Assert.AreEqual(100, chart.CurrentLayout.FirstIndex);
                    StringAssert.Contains(chart.NavigationMessage, "Latest 600 of 700");
                    chart.ApplyWheel(new Point(312, 100), -120, System.Windows.Input.ModifierKeys.Control);
                    StringAssert.Contains(chart.NavigationMessage, "Maximum zoom-out");
                    chart.ResetViewport(); Assert.IsNull(chart.NavigationMessage);
                    chart.Bars = new Bar[0]; Assert.IsFalse(chart.FitDataCommand.CanExecute(null));
                }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(20)));
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        [TestMethod]
        public void ReturnToPlaybackKeepsZoomAndOnlyUsesPublishedBars()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var bars = Bars(450); var published = bars.Take(400).ToArray();
                    var chart = new CandlestickChart();
                    Assert.IsFalse(chart.ReturnToLatestCommand.CanExecute(null));
                    chart.Bars = published; Render(chart, 900, 400, 96);
                    chart.ApplyWheel(new Point(402, 100), 120, System.Windows.Input.ModifierKeys.Control);
                    Render(chart, 900, 400, 96);
                    Assert.AreEqual(240, chart.CurrentLayout.Candles.Count);
                    chart.InspectedBar = bars[3]; Render(chart, 900, 400, 96);
                    Assert.AreEqual(0, chart.CurrentLayout.FirstIndex);
                    chart.ReturnToLatestCommand.Execute(null); Render(chart, 900, 400, 96);
                    Assert.AreEqual(160, chart.CurrentLayout.FirstIndex);
                    Assert.AreEqual(240, chart.CurrentLayout.Candles.Count);
                    Assert.AreEqual(3.25d, chart.CurrentLayout.BarSpacing);
                    Assert.AreEqual(T.AddMinutes(400), chart.CurrentLayout.EndTimeUtc);
                    Assert.AreSame(published, chart.Bars);
                    Assert.AreSame(bars[3], chart.InspectedBar);
                    chart.Bars = bars.Take(401).ToArray(); Render(chart, 900, 400, 96);
                    Assert.AreEqual(161, chart.CurrentLayout.FirstIndex);
                    Assert.AreEqual(240, chart.CurrentLayout.Candles.Count);
                }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(20)));
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        [TestMethod]
        public void SparseReplayRetainsSpacingAndBlankAreaHasNoBar()
        {
            var bars = Bars(80); var viewport = new CandleViewport();
            var first = CandleLayoutCalculator.Calculate(bars.Take(1).ToArray(), 720, 400, null, null, viewport);
            Assert.AreEqual(10d, first.BarSpacing);
            Assert.AreEqual(17d, first.Candles[0].X);
            Assert.AreEqual(6.5d, first.Candles[0].Width);
            Assert.AreEqual(-1, first.HitTest(22));
            var next = CandleLayoutCalculator.Calculate(bars.Take(12).ToArray(), 720, 400, null, null, viewport);
            Assert.AreEqual(10d, next.BarSpacing);
            Assert.AreEqual(17d, next.Candles[0].X);
            Assert.AreEqual(127d, next.Candles[11].X);
            Assert.AreEqual(-1, next.HitTest(132));
            viewport.ZoomX(0.5, 0);
            next = CandleLayoutCalculator.Calculate(bars.Take(12).ToArray(), 720, 400, null, null, viewport);
            Assert.AreEqual(20d, next.BarSpacing);
            Assert.AreEqual(13d, next.Candles[0].Width);
            viewport.ZoomX(2, 0);
            next = CandleLayoutCalculator.Calculate(bars.Take(12).ToArray(), 720, 400, null, null, viewport);
            Assert.AreEqual(10d, next.BarSpacing);
            viewport.ZoomX(0.5, 0);
            next = CandleLayoutCalculator.Calculate(bars.Take(40).ToArray(), 720, 400, null, null, viewport);
            Assert.AreEqual(30, next.Candles.Count);
            Assert.AreEqual(10, next.FirstIndex);
            viewport.PanX(-10);
            next = CandleLayoutCalculator.Calculate(bars.Take(41).ToArray(), 720, 400, null, null, viewport);
            Assert.AreEqual(0, next.FirstIndex);
            Assert.AreEqual(20d, next.BarSpacing);
            Assert.AreSame(bars[0], next.VisibleBars[0]);
        }

        [TestMethod]
        public void SharedBarCoordinatesAgreeWithBodiesHitTestingAndResize()
        {
            var bars = Bars(20); var viewport = new CandleViewport(); viewport.Update(bars);
            var layout = CandleLayoutCalculator.Calculate(bars, 1120, 400, null, null, viewport);
            Assert.AreEqual(50d, layout.BarSpacing);
            Assert.AreEqual(0.5d, layout.BarCoordinate(37));
            Assert.AreEqual(3.5d, layout.BarCoordinate(187));
            Assert.AreEqual(3, layout.HitTest(187));
            Assert.AreEqual(187d, layout.Candles[3].X);
            Assert.AreEqual(32.5d, layout.Candles[3].Width);
            Assert.AreEqual(-1, layout.HitTest(1012));
            layout = CandleLayoutCalculator.Calculate(bars, 620, 400, null, null, viewport);
            Assert.AreEqual(25d, layout.BarSpacing);
            Assert.AreEqual(3.5d, layout.BarCoordinate(99.5));
            Assert.AreEqual(3, layout.HitTest(99.5));
            var empty = CandleLayoutCalculator.Calculate(new Bar[0], 620, 400);
            Assert.AreEqual(0d, empty.BarSpacing);
            Assert.AreEqual(0d, empty.BarCoordinate(100));
            Assert.AreEqual(-1, empty.HitTest(100));
        }

        [TestMethod]
        public void ControlWheelZoomsAtPointerWhileOrdinaryWheelPassesThrough()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var bars = Bars(100);
                    var chart = new CandlestickChart { Bars = bars };
                    Render(chart, 1120, 400, 96);
                    var point = new Point(512, 100);
                    Assert.IsFalse(chart.ApplyWheel(point, 120, System.Windows.Input.ModifierKeys.None));
                    Render(chart, 1120, 400, 96);
                    Assert.AreEqual(100, chart.CurrentLayout.Candles.Count);
                    Assert.IsTrue(chart.ApplyWheel(point, 120, System.Windows.Input.ModifierKeys.Control));
                    Render(chart, 1120, 400, 96);
                    Assert.AreEqual(80, chart.CurrentLayout.Candles.Count);
                    Assert.AreEqual(10, chart.CurrentLayout.FirstIndex);
                    Assert.AreEqual(50, chart.CurrentLayout.HitTest(512));
                    Assert.AreEqual(8.125, chart.CurrentLayout.Candles[0].Width, 0.0001);
                    Assert.IsFalse(chart.ApplyWheel(point, 0, System.Windows.Input.ModifierKeys.Control));
                    Assert.IsFalse(chart.ApplyWheel(new Point(0, 100), 120, System.Windows.Input.ModifierKeys.Control));
                    Assert.IsTrue(chart.ApplyWheel(point, -120, System.Windows.Input.ModifierKeys.Control));
                    Render(chart, 1120, 400, 96);
                    Assert.AreEqual(100, chart.CurrentLayout.Candles.Count);
                    Assert.AreSame(bars, chart.Bars);
                    StringAssert.Contains((string)chart.ToolTip, "Ctrl+wheel");
                }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(20)));
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        [TestMethod]
        public void HorizontalZoomWidensBodiesWithSpacingWithoutChangingBars()
        {
            var bars = Bars(40); var viewport = new CandleViewport(); viewport.Update(bars);
            var before = CandleLayoutCalculator.Calculate(bars, 1320, 400, null, null, viewport);
            viewport.ZoomX(0.5, 0.5);
            var after = CandleLayoutCalculator.Calculate(bars, 1320, 400, null, null, viewport);
            Assert.AreEqual(40, before.Candles.Count);
            Assert.AreEqual(20, after.Candles.Count);
            Assert.AreEqual(19.5, before.Candles[0].Width, 0.0001);
            Assert.AreEqual(39.0, after.Candles[0].Width, 0.0001);
            Assert.AreEqual(60.0, after.Candles[1].X - after.Candles[0].X, 0.0001);
            Assert.AreSame(bars[10], after.VisibleBars[0]);
            Assert.AreEqual(40, bars.Length);
        }

        [TestMethod]
        public void XZoomKeepsCursorAnchorAndClampsPanToOwnedData()
        {
            var v = new CandleViewport(); v.Update(Bars(200));
            v.ZoomX(0.5, 0.25);
            Assert.AreEqual(100, v.VisibleCount); Assert.AreEqual(25, v.FirstIndex);
            Assert.AreEqual(50d, v.FirstIndex + v.VisibleCount * 0.25);
            v.PanX(-1000); Assert.AreEqual(0, v.FirstIndex);
            v.PanX(1000); Assert.AreEqual(100, v.FirstIndex);
            v.ZoomX(0.001, 0.5); Assert.AreEqual(10, v.VisibleCount);
            v.ZoomX(1000, 0.5); Assert.AreEqual(200, v.VisibleCount); Assert.AreEqual(0, v.FirstIndex);
        }

        [TestMethod]
        public void PanIntoOldHistoryAndInspectionKeepThreeHundredGlyphLimit()
        {
            var bars = Bars(500); var v = new CandleViewport(); v.Update(bars);
            Assert.AreEqual(200, v.FirstIndex); Assert.AreEqual(300, v.VisibleCount);
            v.PanX(-200);
            var l = CandleLayoutCalculator.Calculate(bars, 900, 400, bars[3], null, v);
            Assert.AreEqual(300, l.Candles.Count); Assert.AreEqual(T, l.StartTimeUtc);
            Assert.IsTrue(l.Candles[3].IsInspected);
            v.Reveal(450); Assert.IsTrue(v.FirstIndex <= 450 && v.FirstIndex + v.VisibleCount > 450);
        }

        [TestMethod]
        public void YZoomKeepsPriceAtAnchorAndPanDoesNotChangeRange()
        {
            var v = new CandleViewport(); v.Update(Bars(20)); v.SetAutoRange(100m, 200m);
            v.ZoomY(0.5m, 0.25m);
            Assert.AreEqual(112.5m, v.MinimumPrice); Assert.AreEqual(162.5m, v.MaximumPrice);
            Assert.IsFalse(v.IsAutoFit); // fraction measured from minimum (bottom)
            v.PanY(0.2m);
            Assert.AreEqual(122.5m, v.MinimumPrice); Assert.AreEqual(172.5m, v.MaximumPrice);
            v.SetAutoRange(1m, 2m); Assert.AreEqual(122.5m, v.MinimumPrice);
            v.Reset(); v.SetAutoRange(1m, 2m);
            Assert.IsTrue(v.IsAutoFit); Assert.IsTrue(v.FollowLatest);
            Assert.AreEqual(1m, v.MinimumPrice); Assert.AreEqual(2m, v.MaximumPrice);
        }

        [TestMethod]
        public void PriceExtremesAndFlatRangeStayFiniteWithoutPartialOverflow()
        {
            var v = new CandleViewport(); v.Update(Bars(1)); v.SetAutoRange(100m, 100m);
            Assert.IsTrue(v.MaximumPrice > v.MinimumPrice);
            v.SetAutoRange(1m, decimal.MaxValue);
            v.ZoomY(2m, 0.5m); // impossible expanded decimal range is ignored atomically
            Assert.AreEqual(1m, v.MinimumPrice); Assert.AreEqual(decimal.MaxValue, v.MaximumPrice);
            Assert.IsTrue(v.IsAutoFit);
            v.SetAutoRange(decimal.MaxValue, decimal.MaxValue);
            Assert.IsTrue(v.MaximumPrice > v.MinimumPrice);
        }

        [TestMethod]
        public void ReplayPrefixNeverRevealsFutureAndManualPanDoesNotFollow()
        {
            var bars = Bars(500); var replay = new HistoricalBarReplay(bars); var v = new CandleViewport();
            v.Update(bars); v.Update(replay.PublishedBars); Assert.AreEqual(0, v.VisibleCount);
            Bar b; for (int i = 0; i < 350; i++) replay.TryStep(out b);
            v.Update(replay.PublishedBars); Assert.AreEqual(50, v.FirstIndex);
            v.PanX(-20); replay.TryStep(out b); v.Update(replay.PublishedBars);
            Assert.AreEqual(30, v.FirstIndex); Assert.IsFalse(v.FollowLatest);
            var l = CandleLayoutCalculator.Calculate(replay.PublishedBars, 900, 400, null, null, v);
            Assert.AreEqual(T.AddMinutes(330), l.EndTimeUtc);
            Assert.IsTrue(l.EndTimeUtc <= replay.VirtualTimeUtc);
            v.Reset(); Assert.AreEqual(51, v.FirstIndex); Assert.IsTrue(v.FollowLatest);
        }

        [TestMethod]
        public void FollowLatestRetainsZoomAndReplacementResetsViewport()
        {
            var bars = Bars(100); var v = new CandleViewport(); v.Update(bars.Take(60).ToArray());
            v.ZoomX(0.5, 1); Assert.IsTrue(v.FollowLatest);
            v.Update(bars.Take(61).ToArray()); Assert.AreEqual(31, v.FirstIndex); Assert.AreEqual(30, v.VisibleCount);
            v.Update(Bars(20)); Assert.AreEqual(0, v.FirstIndex); Assert.AreEqual(20, v.VisibleCount); Assert.IsTrue(v.IsAutoFit);
        }

        [TestMethod]
        public void CrosshairMapsOnlyVisibleBarAndExactOhlcvAcrossResize()
        {
            var bars = Bars(100); var v = new CandleViewport(); v.Update(bars); v.ZoomX(0.5, 0.5);
            var a = CandleLayoutCalculator.Calculate(bars, 920, 400, null, null, v);
            Assert.AreEqual(50, a.HitTest(412)); Assert.AreEqual(-1, a.HitTest(5));
            Assert.AreSame(bars[50], a.VisibleBars[a.HitTest(412) - a.FirstIndex]);
            Assert.AreEqual(0.125m, a.VisibleBars[25].Volume);
            var large = CandleLayoutCalculator.Calculate(bars, 1720, 700, null, null, v);
            Assert.AreEqual(50, large.HitTest(812));
            Assert.AreEqual(a.FirstIndex, large.FirstIndex);
            Assert.AreEqual(a.MinimumPrice, large.MinimumPrice);
            Assert.AreEqual(a.MaximumPrice, large.MaximumPrice);
        }

        [TestMethod]
        public void ViewportMarkersUseOwnedIdentityAndManualPriceCoordinates()
        {
            var bars = Bars(400); var v = new CandleViewport(); v.Update(bars); v.PanX(-100);
            var markers = new[] { new ChartMarker(bars[3], ChartMarkerKind.EnterLong, 101m, 4),
                new ChartMarker(bars[4], ChartMarkerKind.Buy, 102m, 5),
                new ChartMarker(bars[5], ChartMarkerKind.ExitLong, 103m, 6),
                new ChartMarker(bars[6], ChartMarkerKind.Sell, 104m, 7),
                new ChartMarker(bars[399], ChartMarkerKind.Buy, 100m, 400) };
            var l = CandleLayoutCalculator.Calculate(bars, 900, 400, bars[3], markers, v);
            Assert.AreEqual(4, l.Markers.Count); Assert.IsTrue(l.Candles[3].IsInspected);
            Assert.AreEqual(l.PriceToY(101m), l.Markers[0].Y, 0.00001);
            v.ZoomY(0.5m, 0.5m);
            var manual = CandleLayoutCalculator.Calculate(bars, 900, 400, null, markers, v);
            Assert.AreEqual(manual.PriceToY(104m), manual.Markers[3].Y, 0.00001);
        }

        private static readonly DateTimeOffset T = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        [TestMethod]
        public void TimeTicksAreDistinctAndNonoverlappingForSingleAndDenseViews()
        {
            foreach (int count in new[] { 1, 7, 120, 500 })
            foreach (double width in new[] { 180d, 600d, 1400d })
            {
                var layout = CandleLayoutCalculator.Calculate(Bars(count), width, 300);
                var ticks = layout.TimeTickIndices();
                Assert.AreEqual(ticks.Count, ticks.Distinct().Count());
                Assert.IsTrue(ticks.Count >= 1);
                double previous = -1000;
                foreach (int tick in ticks)
                {
                    double x = Math.Max(12, Math.Min(layout.PlotRight - 115, layout.Candles[tick].X - 45));
                    Assert.IsTrue(x - previous >= 140); previous = x;
                }
            }
        }

        [TestMethod]
        public void PriceLabelsAvoidLatestAndCrosshairBadges()
        {
            var l = CandleLayoutCalculator.Calculate(Bars(20), 900, 400);
            foreach (double y in l.PriceTickPositions(75, 120))
            {
                Assert.IsTrue(Math.Abs(y - 75) >= 20);
                Assert.IsTrue(Math.Abs(y - 120) >= 20);
            }
            Assert.IsTrue(l.PriceTickPositions(75, 120).Count > 0);
        }

        [TestMethod]
        public void ActualChartRendersAcrossDpiAndReplayModeClearsFutureCrosshair()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var bars = Bars(400);
                    var chart = new CandlestickChart { Bars = bars, ReplayViewMode = "Full preview" };
                    foreach (double dpi in new[] { 96d, 144d, 192d })
                    {
                        Render(chart, 900, 400, dpi);
                        Assert.AreEqual(300, chart.CurrentLayout.Candles.Count);
                        chart.SetCrosshair(new Point(chart.CurrentLayout.Candles[0].X, 90));
                        Render(chart, 900, 400, dpi);
                        StringAssert.Contains(chart.CrosshairReadout, "2026-10-01T01:40:00.0000000+00:00");
                        StringAssert.Contains(chart.CrosshairReadout, "Volume 0.125");
                    }
                    chart.InspectedBar = bars[3]; Render(chart, 900, 400, 96);
                    Assert.IsTrue(chart.CurrentLayout.Candles[3].IsInspected);
                    chart.ViewportResetToken = new object(); Render(chart, 900, 400, 96);
                    Assert.AreEqual(100, chart.CurrentLayout.FirstIndex);
                    chart.ReplayViewMode = "Replay"; chart.Bars = bars.Take(1).ToArray();
                    Render(chart, 900, 400, 96);
                    Assert.AreEqual(1, chart.CurrentLayout.Candles.Count); Assert.IsNull(chart.CrosshairReadout);
                    Assert.AreEqual(T.AddMinutes(1), chart.CurrentLayout.EndTimeUtc);
                    chart.Bars = bars; chart.ReplayViewMode = "Full preview";
                    Render(chart, 300, 120, 96); Assert.AreEqual(300, chart.CurrentLayout.Candles.Count);
                    Assert.AreEqual(100, chart.CurrentLayout.FirstIndex);
                }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(20)));
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }
        private static void Render(CandlestickChart chart, int width, int height, double dpi)
        {
            chart.Measure(new Size(width, height)); chart.Arrange(new Rect(0, 0, width, height)); chart.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)(width * dpi / 96), (int)(height * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
            bitmap.Render(chart);
        }
        [TestMethod]
        public void ReadyResetAndSuccessfulReloadPublishFreshViewportIdentity()
        {
            using (var vm = new HistoricalChartViewModel(p => new Source(), action => action()))
            {
                vm.EndTimeUtc = "2026-10-01T00:20:00Z";
                vm.LoadAsync().GetAwaiter().GetResult();
                var first = vm.ChartViewportResetToken;
                var bars = vm.ChartBars;
                vm.ResetReplayCommand.Execute(null);
                Assert.AreNotSame(first, vm.ChartViewportResetToken);
                Assert.AreSame(bars, vm.ChartBars); Assert.AreEqual("Full preview", vm.ReplayViewMode);
                first = vm.ChartViewportResetToken; vm.LoadAsync().GetAwaiter().GetResult();
                Assert.AreNotSame(first, vm.ChartViewportResetToken);
                Assert.AreEqual("0 / 20", vm.ReplayProgress);
            }
        }
        private sealed class Source : IHistoricalBarSource
        {
            public HistoricalBarDataSet Load(HistoricalBarRequest request) =>
                new BarResampler().Resample("fixture", request, TimeSpan.FromMinutes(1), Bars(20), T.AddDays(1));
        }
        private static Bar[] Bars(int count) => Enumerable.Range(0, count).Select(i =>
            new Bar("BTCUSDT", T.AddMinutes(i), T.AddMinutes(i + 1), 100m, 105m, 95m, 101m, 0.125m)).ToArray();
    }
}
