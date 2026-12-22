using System;
using System.Collections.Generic;
using System.Linq;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Infrastructure.MarketData;
using MarketReplayLab.Wpf.Timing;
using MarketReplayLab.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class HistoricalBarReplayTests
    {
        private static readonly DateTimeOffset T = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);

        [TestMethod]
        public void CoreTransitionsPublishOnceAndResetBeforeFirstBar()
        {
            var input = new List<Bar> { B(0), B(1), B(2) };
            var replay = new HistoricalBarReplay(input);
            input.Clear();
            Assert.AreEqual(3, replay.Bars.Count);
            Reject<NotSupportedException>(() => ((IList<Bar>)replay.Bars).Clear());
            Assert.AreEqual(ReplayState.Ready, replay.State);
            Assert.IsNull(replay.VirtualTimeUtc);
            Bar bar;
            Assert.IsFalse(replay.TryAdvance(out bar));
            Assert.IsTrue(replay.TryStep(out bar));
            Assert.AreEqual(T, bar.StartTimeUtc);
            Assert.AreEqual(T.AddMinutes(1), replay.VirtualTimeUtc);
            Assert.AreEqual(ReplayState.Paused, replay.State);
            var firstSnapshot = replay.PublishedBars;
            Assert.IsTrue(replay.Play());
            Assert.IsFalse(replay.TryStep(out bar));
            Assert.IsTrue(replay.TryAdvance(out bar));
            Assert.AreEqual(T.AddMinutes(1), bar.StartTimeUtc);
            Assert.IsTrue(replay.Pause());
            Assert.IsFalse(replay.TryAdvance(out bar));
            Assert.IsTrue(replay.Play());
            Assert.IsTrue(replay.TryAdvance(out bar));
            Assert.AreEqual(T.AddMinutes(2), bar.StartTimeUtc);
            Assert.AreEqual(ReplayState.Completed, replay.State);
            Assert.AreEqual(T.AddMinutes(3), replay.VirtualTimeUtc);
            Assert.IsFalse(replay.TryAdvance(out bar));
            Assert.IsFalse(replay.TryStep(out bar));
            Assert.IsFalse(replay.Play());
            Assert.AreEqual(1, firstSnapshot.Count);
            Assert.IsFalse(replay.PublishedBars is IList<Bar>);
            replay.Reset();
            Assert.AreEqual(ReplayState.Ready, replay.State);
            Assert.AreEqual(0, replay.PublishedBars.Count);
            Assert.IsNull(replay.VirtualTimeUtc);
            Assert.IsTrue(replay.TryStep(out bar));
            Assert.AreEqual(T, bar.StartTimeUtc);
        }

        [TestMethod]
        public void CoreRejectsInvalidInputAndEmptyCannotPlay()
        {
            var empty = new HistoricalBarReplay(new Bar[0]);
            Assert.IsFalse(empty.Play());
            Bar bar;
            Assert.IsFalse(empty.TryStep(out bar));
            Reject<ArgumentNullException>(() => new HistoricalBarReplay(null));
            Reject<ArgumentException>(() => new HistoricalBarReplay(new[] { B(1), B(0) }));
            Reject<ArgumentException>(() => new HistoricalBarReplay(new[] { B(0), B(0) }));
            Reject<ArgumentException>(() => new HistoricalBarReplay(new Bar[] { null }));
        }

        [TestMethod]
        public void PreviewStartPauseStepResumeCompleteAndResetStayConsistent()
        {
            var timers = new Timers();
            using (var vm = Create(timers))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                var original = vm.Bars;
                Assert.AreSame(original, vm.ChartBars);
                Assert.AreEqual("0 / 3", vm.ReplayProgress);
                vm.StartReplayCommand.Execute(null);
                Assert.AreEqual(0, vm.ChartBars.Count);
                Assert.AreEqual(ReplayState.Playing, vm.ReplayState);
                Assert.IsFalse(vm.LoadCommand.CanExecute(null));
                Assert.IsFalse(vm.StepReplayCommand.CanExecute(null));
                timers.Last.Fire();
                Assert.AreEqual(1, vm.ChartBars.Count);
                Assert.AreEqual(T.AddMinutes(1), vm.ReplayVirtualTimeUtc);
                vm.PauseReplayCommand.Execute(null);
                timers.Last.Fire();
                Assert.AreEqual(1, vm.ChartBars.Count);
                Assert.IsFalse(timers.Last.IsRunning);
                vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(2, vm.ChartBars.Count);
                Assert.AreEqual(ReplayState.Paused, vm.ReplayState);
                vm.StartReplayCommand.Execute(null);
                timers.Last.Fire();
                Assert.AreEqual(ReplayState.Completed, vm.ReplayState);
                Assert.AreEqual("3 / 3", vm.ReplayProgress);
                Assert.IsFalse(timers.Last.IsRunning);
                timers.Last.Fire();
                Assert.AreEqual(3, vm.ChartBars.Count);
                vm.ResetReplayCommand.Execute(null);
                Assert.AreSame(original, vm.Bars);
                Assert.AreSame(original, vm.ChartBars);
                Assert.AreEqual(ReplayState.Ready, vm.ReplayState);
                Assert.IsNull(vm.ReplayVirtualTimeUtc);
                Assert.AreEqual("0 / 3", vm.ReplayProgress);
            }
        }

        [TestMethod]
        public void SpeedPresetsRecreateExistingSchedulerAtExactIntervalsAndClampButtons()
        {
            var timers = new Timers();
            using (var vm = Create(timers))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                CollectionAssert.AreEqual(new[] { 0.5m, 1m, 2m, 5m, 10m }, vm.ReplaySpeeds.ToArray());
                vm.StartReplayCommand.Execute(null);
                int[] milliseconds = { 2000, 1000, 500, 200, 100 };
                for (int i = 0; i < 5; i++)
                {
                    vm.SelectedReplaySpeed = vm.ReplaySpeeds[i];
                    Assert.AreEqual(TimeSpan.FromMilliseconds(milliseconds[i]), timers.Last.Interval);
                }
                Assert.IsFalse(vm.FasterReplayCommand.CanExecute(null));
                vm.FasterReplayCommand.Execute(null);
                Assert.AreEqual(10m, vm.SelectedReplaySpeed);
                for (int i = 0; i < 5; i++) vm.SlowerReplayCommand.Execute(null);
                Assert.AreEqual(0.5m, vm.SelectedReplaySpeed);
                Assert.IsFalse(vm.SlowerReplayCommand.CanExecute(null));
                Assert.IsTrue(timers.All.Take(timers.All.Count - 1).All(x => x.Disposed && !x.IsRunning && x.Subscribers == 0));
            }
            Assert.IsTrue(timers.Last.Disposed);
            Assert.AreEqual(0, timers.Last.Subscribers);
        }

        [TestMethod]
        public void ReentrantStepLoadAndPulseCannotPublishTwice()
        {
            var timers = new Timers();
            using (var vm = Create(timers))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                vm.StartReplayCommand.Execute(null);
                int changes = 0;
                vm.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName != "ChartBars") return;
                    changes++;
                    vm.StepReplayCommand.Execute(null);
                    vm.ResetReplayCommand.Execute(null);
                    vm.LoadAsync().GetAwaiter().GetResult();
                    timers.Last.Fire();
                };
                timers.Last.Fire();
                Assert.AreEqual(1, vm.ChartBars.Count);
                Assert.AreEqual(1, changes);
            }
        }

        [TestMethod]
        public void OldPulseAfterPauseResumeSpeedChangeReloadAndDisposeIsIgnored()
        {
            var timers = new Timers();
            var vm = Create(timers);
            vm.LoadAsync().GetAwaiter().GetResult();
            vm.StartReplayCommand.Execute(null);
            Action oldPulse = timers.Last.Capture();
            vm.PauseReplayCommand.Execute(null);
            vm.StartReplayCommand.Execute(null);
            oldPulse();
            Assert.AreEqual(0, vm.ChartBars.Count);
            oldPulse = timers.Last.Capture();
            vm.SelectedReplaySpeed = 5m;
            oldPulse();
            Assert.AreEqual(0, vm.ChartBars.Count);
            vm.PauseReplayCommand.Execute(null);
            vm.LoadAsync().GetAwaiter().GetResult();
            oldPulse();
            Assert.AreEqual(3, vm.ChartBars.Count);
            Assert.AreEqual(ReplayState.Ready, vm.ReplayState);
            vm.StartReplayCommand.Execute(null);
            oldPulse = timers.Last.Capture();
            vm.Dispose();
            oldPulse();
            Assert.AreEqual(0, vm.ChartBars.Count);
            Assert.IsFalse(timers.Last.IsRunning);
        }

        [TestMethod]
        public void RealSampleOneAndThreeMinuteReplayCompleteWithCorrectVirtualEnd()
        {
            var timers = new Timers();
            using (var vm = new HistoricalChartViewModel(p => new CsvHistoricalBarSource(p, "sample"), a => a(), timers.Create))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                vm.StartReplayCommand.Execute(null);
                for (int i = 0; i < 12; i++) timers.Last.Fire();
                Assert.AreEqual("12 / 12", vm.ReplayProgress);
                Assert.AreEqual(T.AddMinutes(12), vm.ReplayVirtualTimeUtc);
                vm.SelectedTimeframe = vm.TimeframeOptions[1];
                Assert.AreEqual("12 / 12", vm.ReplayProgress);
                StringAssert.Contains(vm.LoadedDataDescription, "0:01:00");
                vm.LoadAsync().GetAwaiter().GetResult();
                Assert.AreEqual(4, vm.ChartBars.Count);
                vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(1, vm.ChartBars.Count);
                Assert.AreEqual(T.AddMinutes(3), vm.ReplayVirtualTimeUtc);
                vm.StartReplayCommand.Execute(null);
                for (int i = 0; i < 3; i++) timers.Last.Fire();
                Assert.AreEqual("4 / 4", vm.ReplayProgress);
                Assert.AreEqual(ReplayState.Completed, vm.ReplayState);
                Assert.AreEqual(T.AddMinutes(12), vm.ReplayVirtualTimeUtc);
            }
        }

        [TestMethod]
        public void PulsePublicationWaitsForDispatcherAndManualStepCannotReenter()
        {
            var timers = new Timers();
            var queue = new Queue<Action>();
            bool defer = false, insideDispatcher = false;
            Action<Action> dispatch = action =>
            {
                Action wrapped = () => { insideDispatcher = true; try { action(); } finally { insideDispatcher = false; } };
                if (defer) queue.Enqueue(wrapped); else wrapped();
            };
            using (var vm = new HistoricalChartViewModel(p => new Source(), dispatch, timers.Create))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                vm.StartReplayCommand.Execute(null);
                int changes = 0;
                vm.PropertyChanged += (s, e) =>
                {
                    Assert.IsTrue(insideDispatcher);
                    if (e.PropertyName == "ChartBars") changes++;
                };
                defer = true;
                timers.Last.Fire();
                Assert.AreEqual(0, vm.ChartBars.Count);
                while (queue.Count > 0) queue.Dequeue()();
                Assert.AreEqual(1, vm.ChartBars.Count);
                Assert.AreEqual(1, changes);
                defer = false;
                vm.PauseReplayCommand.Execute(null);
                vm.PropertyChanged += (s, e) => { if (e.PropertyName == "ChartBars") vm.StepReplayCommand.Execute(null); };
                vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(2, vm.ChartBars.Count);
            }
        }

        [TestMethod]
        public void FailedPausedReloadPreservesReplayAndLoadingBlocksPlayback()
        {
            var timers = new Timers();
            var source = new Source();
            using (var vm = new HistoricalChartViewModel(p => source, a => a(), timers.Create))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                vm.StepReplayCommand.Execute(null);
                var chart = vm.ChartBars;
                source.Fail = true;
                vm.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == "IsLoading" && vm.IsLoading)
                    {
                        Assert.IsFalse(vm.StartReplayCommand.CanExecute(null));
                        Assert.IsFalse(vm.StepReplayCommand.CanExecute(null));
                        Assert.IsFalse(vm.ResetReplayCommand.CanExecute(null));
                    }
                };
                vm.LoadAsync().GetAwaiter().GetResult();
                Assert.AreSame(chart, vm.ChartBars);
                Assert.AreEqual(ReplayState.Paused, vm.ReplayState);
                Assert.AreEqual("1 / 3", vm.ReplayProgress);
                Assert.AreEqual("Expected CSV failure", vm.ErrorMessage);
                Assert.IsTrue(vm.StartReplayCommand.CanExecute(null));
            }
        }

        [TestMethod]
        public void EmptyLoadCannotStartAndSingleBarStepCompletesOnce()
        {
            var replay = new HistoricalBarReplay(new[] { B(0) });
            Bar bar;
            Assert.IsTrue(replay.TryStep(out bar));
            Assert.AreEqual(ReplayState.Completed, replay.State);
            Assert.IsFalse(replay.TryStep(out bar));
            var timers = new Timers();
            using (var vm = new HistoricalChartViewModel(p => new CsvHistoricalBarSource(p, "sample"), a => a(), timers.Create))
            {
                vm.SelectedTimeframe = vm.TimeframeOptions[5];
                vm.LoadAsync().GetAwaiter().GetResult();
                Assert.AreEqual(0, vm.ChartBars.Count);
                Assert.IsFalse(vm.StartReplayCommand.CanExecute(null));
                Assert.IsFalse(vm.StepReplayCommand.CanExecute(null));
                Assert.AreEqual(0, timers.All.Count);
            }
        }

        private static HistoricalChartViewModel Create(Timers timers)
        {
            return new HistoricalChartViewModel(p => new Source(), a => a(), timers.Create);
        }
        private static Bar B(int i) => new Bar("BTCUSDT", T.AddMinutes(i), T.AddMinutes(i + 1), 100, 100, 100, 100, 1m);
        private static void Reject<T>(Action action) where T : Exception
        {
            try { action(); } catch (T) { return; }
            Assert.Fail("Expected " + typeof(T).Name);
        }
        private sealed class Source : IHistoricalBarSource
        {
            internal bool Fail;
            public HistoricalBarDataSet Load(HistoricalBarRequest r)
            {
                if (Fail) throw new InvalidOperationException("Expected CSV failure");
                return new HistoricalBarDataSet("fake", r, TimeSpan.FromMinutes(1), T,
                    new[] { B(0), B(1), B(2) }, false, false);
            }
        }
        private sealed class Timers
        {
            internal readonly List<Timer> All = new List<Timer>();
            internal Timer Last => All[All.Count - 1];
            internal IReplayPulseScheduler Create(TimeSpan interval)
            {
                var timer = new Timer(interval); All.Add(timer); return timer;
            }
        }
        private sealed class Timer : IReplayPulseScheduler
        {
            public event EventHandler Pulse;
            internal TimeSpan Interval { get; }
            internal bool Disposed { get; private set; }
            internal int Subscribers => Pulse == null ? 0 : Pulse.GetInvocationList().Length;
            public bool IsRunning { get; private set; }
            internal Timer(TimeSpan interval) { Interval = interval; }
            public void Start() { IsRunning = true; }
            public void Stop() { IsRunning = false; }
            public void Dispose() { Disposed = true; Stop(); }
            internal void Fire() { Pulse?.Invoke(this, EventArgs.Empty); }
            internal Action Capture() { var handler = Pulse; return () => handler?.Invoke(this, EventArgs.Empty); }
        }
    }
}
