using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Indicators;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Core.Strategies;
using MarketReplayLab.Wpf.ViewModels;
using MarketReplayLab.Wpf.Timing;
using MarketReplayLab.Wpf.Charts;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class CalendarPlaybackTests
    {
        private static readonly DateTimeOffset T = new DateTimeOffset(2024,1,1,0,0,0,TimeSpan.Zero);
        private static IEnumerable<BarInterval> Kinds => new[] { BarInterval.UtcWeek, BarInterval.UtcMonth };
        [TestMethod]
        public void WeekAndMonthReplayRevealOnlyPrefixAndExecuteNextOpenWithIndependentIndicators()
        {
            foreach (var kind in Kinds)
            {
                Timer timer = null;
                using (var vm = Create(kind, span => timer = new Timer(span)))
                {
                    Add(vm, IndicatorKind.EMA, "2"); Add(vm, IndicatorKind.RSI, "2");
                    Assert.AreEqual(7, vm.ChartBars.Count); Assert.IsTrue(vm.IndicatorSeries.All(s => s.Values.Count == 7));
                    vm.SelectedStrategy = vm.StrategyOptions.Single(o => o.Id == "sma-crossover");
                    vm.SelectedReplaySpeed = 0.5m; vm.StartReplayCommand.Execute(null);
                    Assert.AreEqual(ReplayState.Playing, vm.ReplayState); Assert.AreEqual(0, vm.ChartBars.Count);
                    Assert.IsTrue(vm.IndicatorSeries.All(s => s.Values.Count == 0)); Assert.AreEqual(TimeSpan.FromSeconds(2), timer.Interval);
                    Assert.IsFalse(vm.CanSwitchTimeframe); Assert.IsFalse(vm.CanSelectDataRange); Assert.IsFalse(vm.CanEditIndicators); Assert.IsFalse(vm.CanEditStrategySettings);
                    var rows=vm.Indicators; vm.IndicatorPeriodInput="99"; vm.InitialCash="123";
                    Assert.AreEqual("2",vm.IndicatorPeriodInput); Assert.AreEqual("10000",vm.InitialCash); Assert.AreSame(rows,vm.Indicators);
                    timer.Fire(); Assert.AreEqual(1, vm.ChartBars.Count); Assert.IsTrue(vm.IndicatorSeries.All(s => s.Values[0] == null));
                    var stopped = timer; vm.PauseReplayCommand.Execute(null); stopped.Fire(); Assert.AreEqual(1, vm.ChartBars.Count);
                    vm.StepReplayCommand.Execute(null); Assert.AreEqual(ReplayState.Paused, vm.ReplayState); Assert.AreEqual(2, vm.ChartBars.Count);
                    Assert.AreEqual(99.5m, vm.FastSma.Values[1]); Assert.AreEqual(99.5m, vm.IndicatorSeries.Single(s=>s.Kind==IndicatorKind.EMA).Values[1]);
                    Assert.IsNull(vm.IndicatorSeries.Single(s=>s.Kind==IndicatorKind.RSI).Values[1]);
                    vm.StartReplayCommand.Execute(null); timer.Fire();
                    Assert.AreEqual(0m, vm.IndicatorSeries.Single(s=>s.Kind==IndicatorKind.RSI).Values[2]);
                    timer.Fire(); Assert.AreEqual(4, vm.ChartBars.Count); Assert.AreEqual(StrategyDecisionKind.EnterLong, vm.Decisions[3].Decision.Kind);
                    Assert.AreEqual(0, vm.Executions.Count); Assert.AreEqual(1, vm.StrategyOrders.Count); Assert.AreEqual(1, vm.ChartMarkers.Count);
                    vm.SelectedReplaySpeed = 10m; Assert.AreEqual(TimeSpan.FromMilliseconds(100), timer.Interval);
                    timer.Fire(); Assert.AreEqual(1, vm.Executions.Count); Assert.AreEqual(101m, vm.Executions[0].Execution.ExecutionPrice);
                    Assert.AreEqual(101.1m, vm.Executions[0].Transaction.EffectivePrice);
                    Assert.AreEqual(vm.Bars[4].StartTimeUtc, vm.Executions[0].Transaction.ExecutionTimeUtc);
                    Assert.AreEqual(4L, vm.StrategyOrders[0].Order.CreatedEventSequence); Assert.AreEqual(5L, vm.Executions[0].EventSequence);
                    timer.Fire(); Assert.AreEqual(StrategyDecisionKind.ExitLong, vm.Decisions[5].Decision.Kind); Assert.AreEqual(1, vm.Executions.Count);
                    timer.Fire(); Assert.IsFalse(timer.IsRunning); Assert.AreEqual(ReplayState.Completed, vm.ReplayState);
                    Assert.AreEqual(7, vm.ChartBars.Count); Assert.AreEqual(vm.Bars[6].EndTimeUtc, vm.ReplayVirtualTimeUtc);
                    Assert.AreEqual(2, vm.Executions.Count); Assert.AreEqual(103m, vm.Executions[1].Execution.ExecutionPrice);
                    Assert.AreEqual(102.9m, vm.Executions[1].Transaction.EffectivePrice); Assert.AreEqual(7L, vm.Executions[1].EventSequence);
                    Assert.AreEqual(18m, vm.Portfolio.RealizedPnlGross); Assert.AreEqual(2m, vm.Portfolio.TotalFees);
                    Assert.AreEqual(16m, vm.Portfolio.NetPnl); Assert.AreEqual(10016m, vm.Portfolio.Cash); Assert.AreEqual(10016m, vm.Portfolio.Equity);
                    Assert.AreEqual(0L, vm.Portfolio.PositionQuantity); Assert.AreEqual(4, vm.ChartMarkers.Count);
                    Assert.AreEqual(16m,vm.Performance.NetPnl); Assert.AreEqual(10016m,vm.Performance.CurrentEquity);
                    Assert.IsFalse(vm.StepReplayCommand.CanExecute(null)); Assert.IsFalse(vm.SaveRunCommand.CanExecute(null));
                    Assert.AreEqual("Calendar export not yet supported", vm.SaveRunUnavailableReason); Assert.IsNull(vm.SaveRunError);
                    var account = vm.Portfolio; timer.Fire(); vm.StepReplayCommand.Execute(null); Assert.AreSame(account, vm.Portfolio);
                    vm.SelectedDecision = vm.Decisions[3]; Assert.AreSame(vm.Bars[3], vm.InspectedBar);
                    vm.ResetReplayCommand.Execute(null); Assert.AreEqual(ReplayState.Ready, vm.ReplayState); Assert.AreEqual(7, vm.ChartBars.Count);
                    Assert.IsNull(vm.Portfolio); Assert.IsNull(vm.Performance); Assert.IsNull(vm.InspectedBar); Assert.AreEqual(0, vm.ChartMarkers.Count);
                    Assert.IsTrue(vm.CanEditIndicators && vm.CanEditStrategySettings && vm.CanSwitchTimeframe && vm.CanSelectDataRange);
                    vm.StepReplayCommand.Execute(null); Assert.AreEqual(1L, vm.Decisions[0].EventSequence); Assert.AreEqual(10000m, vm.Portfolio.Cash);
                }
            }
        }

        [TestMethod]
        public void AllCalendarSpeedsAndDisplayPeriodsHaveIdenticalSmaResultsAndComparison()
        {
            foreach (var kind in Kinds)
            foreach (decimal speed in new[] { 0.5m, 1m, 2m, 5m, 10m })
            {
                Timer timer = null;
                using (var vm = Create(kind, span => timer = new Timer(span)))
                {
                    Add(vm, IndicatorKind.SMA, "20"); Add(vm, IndicatorKind.EMA, "5"); Add(vm, IndicatorKind.RSI, "14");
                    vm.SelectedStrategy = vm.StrategyOptions.Single(o => o.Id == "sma-crossover"); vm.SelectedReplaySpeed = speed;
                    vm.StartReplayCommand.Execute(null); Assert.AreEqual(TimeSpan.FromSeconds((double)(1m/speed)), timer.Interval);
                    for (int i=0; i<7; i++) timer.Fire();
                    Assert.AreEqual(16m, vm.Portfolio.NetPnl); Assert.AreEqual(2, vm.Executions.Count);
                    Assert.IsTrue(vm.IndicatorSeries.Single(s=>s.Kind==IndicatorKind.SMA && s.Period==20).Values.All(v=>!v.HasValue));
                    vm.CompareStrategiesAsync().GetAwaiter().GetResult(); Assert.AreEqual(2, vm.ComparisonResults.Count);
                    var sma = vm.ComparisonResults.Single(r=>r.Result.StrategyId=="sma-crossover").Result;
                    Assert.IsNull(sma.Request.DataSet); Assert.IsNotNull(sma.Request.CalendarDataSet);
                    Assert.AreSame(vm.Bars,sma.Request.Bars); Assert.AreSame(vm.LoadedProvenance,sma.Request.CalendarDataSet.Provenance);
                    Assert.AreEqual(kind,sma.Request.CalendarDataSet.TargetInterval);
                    Assert.AreEqual(10016m, sma.Portfolio.Equity); Assert.AreEqual(16m, sma.Portfolio.NetPnl); Assert.AreEqual(2, sma.TransactionCount);
                    var hold = vm.ComparisonResults.Single(r=>r.Result.StrategyId=="buy-and-hold").Result;
                    Assert.AreEqual(9938m, hold.Portfolio.Equity); Assert.AreEqual(-62m, hold.Portfolio.NetPnl); Assert.AreEqual(10L, hold.Portfolio.PositionQuantity);
                    Assert.AreEqual(7, sma.Steps.Count(s=>s.Bar!=null));
                    Assert.AreEqual(16m, vm.Portfolio.NetPnl);
                }
            }
        }

        [TestMethod]
        public void CalendarNoneBuyHoldLastSignalAndFaultKeepExistingAccountingRules()
        {
            foreach (var kind in Kinds)
            {
                using (var vm = Create(kind, s=>new Timer(s)))
                {
                    for (int i=0;i<7;i++) vm.StepReplayCommand.Execute(null);
                    Assert.IsNull(vm.Portfolio); Assert.AreEqual(0, vm.Decisions.Count); Assert.AreEqual(0, vm.Executions.Count);
                    vm.ResetReplayCommand.Execute(null); vm.SelectedStrategy = vm.StrategyOptions.Single(o=>o.Id=="buy-and-hold");
                    for(int i=0;i<7;i++) vm.StepReplayCommand.Execute(null);
                    Assert.AreEqual(1, vm.Executions.Count); Assert.AreEqual(2L, vm.Executions[0].EventSequence);
                    Assert.AreEqual(9938m, vm.Portfolio.Equity); Assert.AreEqual(10L, vm.Portfolio.PositionQuantity);
                }
                using (var vm = Create(kind, s=>new Timer(s), 4))
                {
                    vm.SelectedStrategy = vm.StrategyOptions.Single(o=>o.Id=="sma-crossover");
                    for(int i=0;i<4;i++) vm.StepReplayCommand.Execute(null);
                    Assert.AreEqual(1, vm.StrategyOrders.Count); Assert.AreEqual(0, vm.Executions.Count);
                    Assert.AreEqual(10000m, vm.Portfolio.Equity); Assert.IsTrue(vm.IsStrategyCompleted);
                    Assert.AreEqual(HistoricalBarOrderOutcome.UnexecutedNoNextBar, vm.StrategyOrders[0].Result.Outcome);
                }
                Timer timer = null;
                using (var vm = Create(kind, s=>timer=new Timer(s)))
                {
                    vm.InitialCash = "1"; vm.SelectedStrategy = vm.StrategyOptions.Single(o=>o.Id=="sma-crossover");
                    vm.StartReplayCommand.Execute(null); for(int i=0;i<5;i++) timer.Fire();
                    Assert.IsTrue(vm.IsStrategyFaulted); Assert.IsFalse(timer.IsRunning); Assert.IsNotNull(vm.ErrorMessage);
                    Assert.AreEqual(1m, vm.Portfolio.Cash); Assert.AreEqual(0L, vm.Portfolio.PositionQuantity);
                    Assert.IsNull(vm.Executions[0].Transaction); Assert.AreEqual(5, vm.ChartBars.Count);
                    timer.Fire(); Assert.AreEqual(5, vm.ChartBars.Count); Assert.IsFalse(vm.SaveRunCommand.CanExecute(null));
                }
            }
        }

        [TestMethod]
        public void CalendarNativeChartUsesPrefixIndicatorsMarkersAndExactCrosshairBoundaries()
        {
            Exception failure=null;
            var thread=new Thread(()=>
            {
                try
                {
                    foreach(var kind in Kinds)
                    using(var vm=Create(kind,s=>new Timer(s)))
                    {
                        Add(vm,IndicatorKind.EMA,"2"); Add(vm,IndicatorKind.RSI,"2");
                        vm.SelectedStrategy=vm.StrategyOptions.Single(o=>o.Id=="sma-crossover");
                        var chart=new CandlestickChart { DataContext=vm };
                        foreach(var pair in new[] { Tuple.Create(CandlestickChart.BarsProperty,"ChartBars"),
                            Tuple.Create(CandlestickChart.IndicatorSeriesProperty,"IndicatorSeries"),
                            Tuple.Create(CandlestickChart.MarkersProperty,"ChartMarkers"),
                            Tuple.Create(CandlestickChart.InspectedBarProperty,"InspectedBar") })
                            BindingOperations.SetBinding(chart,pair.Item1,new Binding(pair.Item2));
                        Render(chart); Assert.AreEqual(7,chart.CurrentLayout.Candles.Count);
                        vm.StepReplayCommand.Execute(null); Render(chart);
                        Assert.AreEqual(1,chart.CurrentLayout.Candles.Count); Assert.AreEqual(0,chart.CurrentLayout.Markers.Count);
                        chart.SetCrosshair(new Point(chart.CurrentLayout.Candles[0].X,50)); Render(chart);
                        StringAssert.Contains(chart.CrosshairReadout,"SMA 2: N/A"); StringAssert.Contains(chart.CrosshairReadout,"EMA 2: N/A");
                        StringAssert.Contains(chart.CrosshairReadout,"RSI 2: N/A");
                        for(int i=0;i<6;i++) vm.StepReplayCommand.Execute(null); Render(chart);
                        Assert.AreEqual(4,chart.CurrentLayout.Markers.Count); Assert.IsNotNull(chart.CurrentLayout.RsiPanel);
                        Assert.AreEqual(vm.Bars[6].EndTimeUtc,chart.CurrentLayout.EndTimeUtc);
                        chart.SetCrosshair(new Point(chart.CurrentLayout.Candles[1].X,50)); Render(chart);
                        StringAssert.Contains(chart.CrosshairReadout,kind.Kind==BarIntervalKind.UtcMonth?"2024-03-01T00:00:00":"2024-01-15T00:00:00");
                        StringAssert.Contains(chart.CrosshairReadout,"SMA 2: 99.5"); StringAssert.Contains(chart.CrosshairReadout,"EMA 2: 99.5");
                        vm.SelectedExecution=vm.Executions[0]; Assert.AreSame(vm.Bars[4],vm.InspectedBar); Render(chart);
                        Assert.IsTrue(chart.CurrentLayout.Candles[4].IsInspected);
                        var viewport=new CandleViewport(); viewport.Update(vm.Bars); viewport.ZoomX(0.5,0.5); viewport.PanX(-100);
                        var layout=CandleLayoutCalculator.Calculate(vm.Bars,900,400,markers:vm.ChartMarkers,viewport:viewport,indicatorSeries:vm.IndicatorSeries);
                        Assert.AreEqual(0,layout.FirstIndex); Assert.AreEqual(7,layout.Candles.Count); // Existing minimum: min(10,total).
                        Assert.AreEqual(layout.Candles[2].X,layout.RsiPanel.Plots[0].Segments[0].X1);
                        Assert.AreEqual(4,layout.Markers.Count);
                        var many=new List<Bar>(); var t=T;
                        for(int i=0;i<24;i++){var end=kind.GetBucketEnd(t);many.Add(new Bar("BTCUSDT",t,end,100m,101m,99m,100m,0.125m));t=end;}
                        var series=new IIndicatorSeries[]{SimpleMovingAverage.CalculateSeries(many,2),ExponentialMovingAverage.CalculateSeries(many,2),RelativeStrengthIndex.CalculateSeries(many,2)};
                        viewport.Update(many); viewport.ZoomX(0.5,0.5); viewport.PanX(-100);
                        layout=CandleLayoutCalculator.Calculate(many,900,400,viewport:viewport,indicatorSeries:series);
                        Assert.AreEqual(12,layout.Candles.Count); Assert.AreEqual(0,layout.FirstIndex);
                        Assert.AreEqual(many[11].EndTimeUtc,layout.EndTimeUtc);
                        Assert.AreEqual(layout.Candles[2].X,layout.RsiPanel.Plots[0].Segments[0].X1);
                    }
                }
                catch(Exception e){failure=e;}
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.IsTrue(thread.Join(20000));
            if(failure!=null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
        private static void Render(CandlestickChart chart)
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.DataBind,new Action(()=>{}));
            chart.Measure(new Size(900,400)); chart.Arrange(new Rect(0,0,900,400)); chart.UpdateLayout();
            new RenderTargetBitmap(900,400,96,96,PixelFormats.Pbgra32).Render(chart);
        }

        [TestMethod]
        public void CalendarRunReloadFailureKeepsEvidenceAndSuccessfulReloadClearsIt()
        {
            foreach(var kind in Kinds)
            {
                bool fail=false;
                using(var vm=new HistoricalChartViewModel(p=>fail?throw new InvalidOperationException("offline failure"):new Source(),a=>a(),s=>new Timer(s)))
                {
                    Load(vm,kind,7); vm.SelectedStrategy=vm.StrategyOptions.Single(o=>o.Id=="sma-crossover");
                    for(int i=0;i<7;i++)vm.StepReplayCommand.Execute(null);
                    vm.CompareStrategiesAsync().GetAwaiter().GetResult(); vm.SelectedDecision=vm.Decisions[3];
                    var account=vm.Portfolio; var performance=vm.Performance; var comparisons=vm.ComparisonResults; var inspected=vm.InspectedBar;
                    fail=true; vm.LoadAsync().GetAwaiter().GetResult();
                    Assert.AreSame(account,vm.Portfolio); Assert.AreSame(performance,vm.Performance); Assert.AreSame(comparisons,vm.ComparisonResults);
                    Assert.AreSame(inspected,vm.InspectedBar); Assert.AreEqual("7 / 7",vm.ReplayProgress); Assert.AreEqual("Error",vm.LoadStatus);
                    fail=false; vm.LoadAsync().GetAwaiter().GetResult(); Assert.IsNull(vm.Portfolio); Assert.IsNull(vm.Performance);
                    Assert.IsNull(vm.InspectedBar); Assert.AreEqual(0,vm.ComparisonResults.Count); Assert.AreEqual(ReplayState.Ready,vm.ReplayState);
                }
            }
        }

        internal static HistoricalChartViewModel Create(BarInterval kind, Func<TimeSpan,IReplayPulseScheduler> timer, int count=7)
        {
            var vm = new HistoricalChartViewModel(p=>new Source(), a=>a(), timer);
            Load(vm,kind,count); return vm;
        }
        private static void Load(HistoricalChartViewModel vm,BarInterval kind,int count)
        {
            vm.StartTimeUtc = "2024-01-01T00:00:00Z";
            vm.EndTimeUtc = (kind.Kind==BarIntervalKind.UtcMonth?T.AddMonths(count):T.AddDays(7*count)).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
            vm.SelectedTimeframe = vm.TimeframeOptions.Single(o=>o.CandleInterval.Equals(kind)); vm.LoadAsync().GetAwaiter().GetResult();
        }
        internal static void Add(HistoricalChartViewModel vm, IndicatorKind kind, string period)
        { vm.SelectedIndicatorKind=kind; vm.IndicatorPeriodInput=period; vm.AddIndicatorCommand.Execute(null); }
        private sealed class Source : IHistoricalBarSource, ICalendarHistoricalBarSource
        {
            public HistoricalBarDataSet Load(HistoricalBarRequest r) => throw new InvalidOperationException("Calendar route expected");
            public CalendarHistoricalBarDataSet LoadCalendar(CalendarHistoricalBarRequest r, CancellationToken token)
            {
                decimal[] closes={100m,99m,98m,101m,97m,96m,95m}, opens={100m,101m,99m,98m,101m,97m,103m};
                var bars=new List<Bar>(); int i=0;
                for(var t=r.StartTimeUtc;t<r.EndTimeUtc;t=r.TargetInterval.GetBucketEnd(t),i++)
                    bars.Add(new Bar(r.Symbol,t,r.TargetInterval.GetBucketEnd(t),opens[i],Math.Max(opens[i],closes[i])+1m,Math.Min(opens[i],closes[i])-1m,closes[i],0.3m));
                return new CalendarBarResampler().AcceptNative("calendar-playback",r,bars,T.AddYears(2)).WithRawSource("SIMULATED.csv",new string('a',64),"source-defined");
            }
        }
        internal sealed class Timer : IReplayPulseScheduler
        {
            internal Timer(TimeSpan interval) { Interval=interval; }
            internal TimeSpan Interval { get; }
            public event EventHandler Pulse;
            public bool IsRunning { get; private set; }
            public void Start(){IsRunning=true;} public void Stop(){IsRunning=false;} public void Dispose(){Stop();}
            internal void Fire(){Pulse?.Invoke(this,EventArgs.Empty);}
        }
    }
}
