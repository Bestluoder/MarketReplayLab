using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Threading;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Infrastructure.MarketData;
using MarketReplayLab.Wpf.Timing;
using MarketReplayLab.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class WpfAutomaticReplayTests
    {
        private static readonly DateTimeOffset T =
            new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero);

        [TestMethod]
        public void GivenConstructorLoadPlayAndEmptyReplay_WhenObserved_ThenSchedulerStartsOnlyForPlayingSession()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            using (MainViewModel vm = Create(scheduler, elapsed, Tick(T), Tick(T.AddSeconds(1))))
            {
                Assert.AreEqual(0, scheduler.StartCount);
                Assert.AreEqual(0, elapsed.StartCount);
                Assert.IsFalse(scheduler.IsRunning);

                vm.LoadCommand.Execute(null);
                Assert.AreEqual(ReplayState.Ready, vm.State);
                Assert.AreEqual(0, scheduler.StartCount);

                vm.PlayCommand.Execute(null);
                Assert.AreEqual(ReplayState.Playing, vm.State);
                Assert.IsTrue(scheduler.IsRunning);
                Assert.IsTrue(elapsed.IsRunning);
                Assert.AreEqual(1, scheduler.StartCount);
                Assert.AreEqual(1, elapsed.StartCount);

                vm.PlayCommand.Execute(null);
                Assert.AreEqual(1, scheduler.StartCount);
                Assert.AreEqual(1, elapsed.StartCount);
                Assert.AreEqual(1, scheduler.SubscriptionAdds);
            }

            var idleScheduler = new FakePulseScheduler();
            using (var idle = new MainViewModel(path => new FakeSource(() => new MarketTick[0]),
                idleScheduler, new FakeElapsedSource()))
            {
                idle.PlayCommand.Execute(null);
                Assert.AreEqual(0, idleScheduler.StartCount);
            }

            var emptyScheduler = new FakePulseScheduler();
            using (MainViewModel empty = Create(emptyScheduler, new FakeElapsedSource()))
            {
                empty.LoadCommand.Execute(null);
                empty.PlayCommand.Execute(null);
                Assert.AreEqual(ReplayState.Completed, empty.State);
                Assert.AreEqual(0, emptyScheduler.StartCount);
            }
        }

        [TestMethod]
        public void GivenVariableAutomaticPulses_WhenElapsedIsConsumed_ThenActualValuesDriveOrderedProgress()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            MarketTick first = Tick(T, "FIRST");
            MarketTick second = Tick(T.AddMilliseconds(200), "SECOND");
            MarketTick third = Tick(T.AddMilliseconds(450), "THIRD");
            using (MainViewModel vm = LoadedPlaying(scheduler, elapsed, first, second, third))
            {
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                Assert.AreEqual(1, vm.EmittedTicks.Count);
                Assert.AreSame(first, vm.EmittedTicks[0]);
                Assert.AreEqual(T, vm.VirtualTimeUtc);

                elapsed.SetElapsed(TimeSpan.FromMilliseconds(250));
                scheduler.RaisePulse();
                Assert.AreEqual(2, vm.EmittedTicks.Count);
                Assert.AreSame(second, vm.EmittedTicks[1]);
                Assert.AreEqual(T.AddMilliseconds(250), vm.VirtualTimeUtc);

                elapsed.SetElapsed(TimeSpan.FromMilliseconds(200));
                scheduler.RaisePulse();
                Assert.AreEqual(3, vm.EmittedTicks.Count);
                Assert.AreSame(third, vm.EmittedTicks[2]);
                Assert.AreEqual(ReplayState.Completed, vm.State);
                Assert.AreEqual(T.AddMilliseconds(450), vm.VirtualTimeUtc);
                Assert.IsFalse(scheduler.IsRunning);
                Assert.IsFalse(elapsed.IsRunning);
            }
        }

        [TestMethod]
        public void GivenOnePulseWithSeveralDueTicks_WhenAdvanced_ThenBatchOrderDuplicatesAndCountsArePreserved()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            MarketTick duplicate = Tick(T, "DUP");
            MarketTick later = Tick(T.AddMilliseconds(100), "LATER");
            using (MainViewModel vm = LoadedPlaying(scheduler, elapsed, duplicate, duplicate, later))
            {
                elapsed.SetElapsed(TimeSpan.FromMilliseconds(100));
                scheduler.RaisePulse();
                Assert.AreEqual(3, vm.EmittedTicks.Count);
                Assert.AreSame(duplicate, vm.EmittedTicks[0]);
                Assert.AreSame(duplicate, vm.EmittedTicks[1]);
                Assert.AreSame(later, vm.EmittedTicks[2]);
                Assert.AreEqual(3, vm.EmittedCount);
                Assert.AreEqual(0, vm.RemainingCount);
                Assert.AreEqual(ReplayState.Completed, vm.State);
            }
        }

        [TestMethod]
        public void GivenAutomaticPlaybackAtSeveralSpeeds_WhenPulsed_ThenCoreOwnsScaling()
        {
            AssertAutomaticSpeed(1m, TimeSpan.FromSeconds(2));
            AssertAutomaticSpeed(2m, TimeSpan.FromSeconds(1));
            AssertAutomaticSpeed(0.5m, TimeSpan.FromSeconds(4));
        }

        [TestMethod]
        public void GivenPendingElapsed_WhenPausedAndResumed_ThenPendingIsAppliedOnceAndPausedDurationIsExcluded()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            using (MainViewModel vm = LoadedPlaying(scheduler, elapsed,
                Tick(T, "FIRST"), Tick(T.AddSeconds(1), "SECOND")))
            {
                elapsed.SetElapsed(TimeSpan.FromMilliseconds(500));
                vm.PauseCommand.Execute(null);
                Assert.AreEqual(ReplayState.Paused, vm.State);
                Assert.AreEqual(T.AddMilliseconds(500), vm.VirtualTimeUtc);
                Assert.AreEqual(1, vm.EmittedCount);
                Assert.IsFalse(scheduler.IsRunning);
                Assert.IsFalse(elapsed.IsRunning);

                elapsed.SetElapsed(TimeSpan.FromHours(1));
                scheduler.RaisePulse();
                Assert.AreEqual(T.AddMilliseconds(500), vm.VirtualTimeUtc);
                Assert.AreEqual(1, vm.EmittedCount);

                vm.PlayCommand.Execute(null);
                Assert.AreEqual(2, scheduler.StartCount);
                Assert.AreEqual(2, elapsed.StartCount);
                elapsed.SetElapsed(TimeSpan.FromMilliseconds(500));
                scheduler.RaisePulse();
                Assert.AreEqual(ReplayState.Completed, vm.State);
                Assert.AreEqual(2, vm.EmittedCount);
                Assert.AreEqual(T.AddSeconds(1), vm.VirtualTimeUtc);
            }

            var completingScheduler = new FakePulseScheduler();
            var completingElapsed = new FakeElapsedSource();
            using (MainViewModel vm = LoadedPlaying(completingScheduler, completingElapsed,
                Tick(T)))
            {
                completingElapsed.SetElapsed(TimeSpan.Zero);
                vm.PauseCommand.Execute(null);
                Assert.AreEqual(ReplayState.Completed, vm.State);
                Assert.IsFalse(completingScheduler.IsRunning);
                Assert.IsFalse(vm.PauseCommand.CanExecute(null));
            }
        }

        [TestMethod]
        public void GivenPlayingSession_WhenSpeedChanges_ThenOldAndNewSegmentsUseTheirOwnSpeeds()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            using (MainViewModel vm = LoadedPlaying(scheduler, elapsed,
                Tick(T), Tick(T.AddMilliseconds(1500))))
            {
                elapsed.SetElapsed(TimeSpan.FromSeconds(1));
                vm.SpeedMultiplierText = "2";
                vm.ApplySpeedCommand.Execute(null);
                Assert.AreEqual(T.AddSeconds(1), vm.VirtualTimeUtc);
                Assert.AreEqual(1, vm.EmittedCount);
                Assert.AreEqual(string.Empty, vm.ErrorMessage);
                Assert.IsTrue(scheduler.IsRunning);

                elapsed.SetElapsed(TimeSpan.FromMilliseconds(250));
                scheduler.RaisePulse();
                Assert.AreEqual(ReplayState.Completed, vm.State);
                Assert.AreEqual(T.AddMilliseconds(1500), vm.VirtualTimeUtc);
                Assert.AreEqual(2, vm.EmittedCount);
            }

            var invalidScheduler = new FakePulseScheduler();
            var invalidElapsed = new FakeElapsedSource();
            using (MainViewModel vm = LoadedPlaying(invalidScheduler, invalidElapsed,
                Tick(T), Tick(T.AddSeconds(1))))
            {
                invalidElapsed.SetElapsed(TimeSpan.FromMilliseconds(500));
                vm.SpeedMultiplierText = "invalid";
                vm.ApplySpeedCommand.Execute(null);
                Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));
                Assert.IsTrue(invalidScheduler.IsRunning);
                Assert.IsTrue(invalidElapsed.IsRunning);
                Assert.AreEqual(T, vm.VirtualTimeUtc);

                invalidScheduler.RaisePulse();
                Assert.AreEqual(T.AddMilliseconds(500), vm.VirtualTimeUtc);
                Assert.AreEqual(1, vm.EmittedCount);
            }

            var completingScheduler = new FakePulseScheduler();
            var completingElapsed = new FakeElapsedSource();
            using (MainViewModel vm = LoadedPlaying(completingScheduler, completingElapsed,
                Tick(T), Tick(T.AddSeconds(1))))
            {
                int starts = completingScheduler.StartCount;
                completingElapsed.SetElapsed(TimeSpan.FromSeconds(1));
                vm.SpeedMultiplierText = "3";
                vm.ApplySpeedCommand.Execute(null);
                Assert.AreEqual(ReplayState.Completed, vm.State);
                Assert.AreEqual("1", vm.SpeedMultiplierText,
                    "A speed entered after the terminal boundary must not appear applied.");
                Assert.AreEqual(starts, completingScheduler.StartCount);
                Assert.IsFalse(completingScheduler.IsRunning);
            }
        }

        [TestMethod]
        public void GivenCompletedAutomaticReplay_WhenLaterPulsesOrPlayOccur_ThenTerminalStateIsStable()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            MarketTick only = Tick(T);
            using (MainViewModel vm = LoadedPlaying(scheduler, elapsed, only))
            {
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                Assert.AreEqual(ReplayState.Completed, vm.State);
                Assert.IsFalse(scheduler.IsRunning);
                int starts = scheduler.StartCount;
                DateTimeOffset? time = vm.VirtualTimeUtc;

                elapsed.SetElapsed(TimeSpan.FromHours(1));
                scheduler.RaisePulse();
                vm.PlayCommand.Execute(null);
                Assert.AreEqual(starts, scheduler.StartCount);
                Assert.AreEqual(1, vm.EmittedCount);
                Assert.AreEqual(time, vm.VirtualTimeUtc);
                Assert.AreSame(only, vm.Current);
            }
        }

        [TestMethod]
        public void GivenManualStepAndAdvanceDuringAutomaticPlayback_WhenInterleaved_ThenSegmentsRestartWithoutDuplicates()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            MarketTick first = Tick(T, "FIRST");
            MarketTick second = Tick(T.AddSeconds(1), "SECOND");
            MarketTick third = Tick(T.AddSeconds(2), "THIRD");
            using (MainViewModel vm = LoadedPlaying(scheduler, elapsed, first, second, third))
            {
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                elapsed.SetElapsed(TimeSpan.FromHours(1));
                vm.StepCommand.Execute(null);
                Assert.AreEqual(2, vm.EmittedCount);
                Assert.AreSame(second, vm.EmittedTicks[1]);
                Assert.IsTrue(scheduler.IsRunning);

                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                Assert.AreEqual(2, vm.EmittedCount);

                elapsed.SetElapsed(TimeSpan.FromHours(1));
                vm.ElapsedText = "00:00:01";
                vm.AdvanceCommand.Execute(null);
                Assert.AreEqual(ReplayState.Completed, vm.State);
                Assert.AreEqual(3, vm.EmittedCount);
                Assert.AreSame(third, vm.EmittedTicks[2]);
                Assert.IsFalse(scheduler.IsRunning);
            }

            var invalidScheduler = new FakePulseScheduler();
            var invalidElapsed = new FakeElapsedSource();
            using (MainViewModel vm = LoadedPlaying(invalidScheduler, invalidElapsed,
                Tick(T), Tick(T.AddSeconds(1))))
            {
                vm.ElapsedText = "invalid";
                vm.AdvanceCommand.Execute(null);
                Assert.IsTrue(invalidScheduler.IsRunning);
                Assert.IsTrue(invalidElapsed.IsRunning);
                invalidElapsed.SetElapsed(TimeSpan.Zero);
                invalidScheduler.RaisePulse();
                Assert.AreEqual(1, vm.EmittedCount);
            }
        }

        [TestMethod]
        public void GivenPlayingSession_WhenLoadSucceedsOrFails_ThenTimerAndAtomicSessionLifecycleAreCorrect()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            int load = 0;
            var first = new[] { Tick(T, "OLD"), Tick(T.AddSeconds(1), "OLD2") };
            var replacement = new[] { Tick(T.AddMinutes(1), "NEW") };
            using (var vm = new MainViewModel(path => new FakeSource(() =>
                ++load == 1 ? first : replacement), scheduler, elapsed))
            {
                vm.LoadCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                elapsed.SetElapsed(TimeSpan.FromHours(1));
                vm.LoadCommand.Execute(null);
                Assert.AreEqual(ReplayState.Ready, vm.State);
                Assert.AreEqual(1, vm.TotalCount);
                Assert.AreEqual(0, vm.EmittedCount);
                Assert.AreEqual(0, vm.EmittedTicks.Count);
                Assert.IsFalse(scheduler.IsRunning);
                Assert.IsFalse(elapsed.IsRunning);
            }

            var failureScheduler = new FakePulseScheduler();
            var failureElapsed = new FakeElapsedSource();
            int attempt = 0;
            using (var vm = new MainViewModel(path =>
            {
                if (++attempt == 1) return new FakeSource(() => first);
                throw new IOException("candidate failed");
            }, failureScheduler, failureElapsed))
            {
                vm.LoadCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                failureElapsed.SetElapsed(TimeSpan.Zero);
                failureScheduler.RaisePulse();
                MarketTick current = vm.Current;
                DateTimeOffset? time = vm.VirtualTimeUtc;
                int emitted = vm.EmittedCount;
                int starts = failureScheduler.StartCount;

                failureElapsed.SetElapsed(TimeSpan.FromHours(1));
                vm.LoadCommand.Execute(null);
                Assert.AreEqual(ReplayState.Playing, vm.State);
                Assert.AreSame(current, vm.Current);
                Assert.AreEqual(time, vm.VirtualTimeUtc);
                Assert.AreEqual(emitted, vm.EmittedCount);
                Assert.AreEqual(1, vm.EmittedTicks.Count);
                Assert.IsTrue(failureScheduler.IsRunning);
                Assert.AreEqual(starts + 1, failureScheduler.StartCount);
                Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));

                failureElapsed.SetElapsed(TimeSpan.Zero);
                failureScheduler.RaisePulse();
                Assert.AreEqual(emitted, vm.EmittedCount);
                Assert.AreEqual(time, vm.VirtualTimeUtc);
            }
        }

        [TestMethod]
        public void GivenPausedOrCompletedSession_WhenLoadFailsOrReloads_ThenOnlyEligibleSessionRestartsAutomatically()
        {
            AssertLoadFailureDoesNotStartTimer(ReplayState.Paused);
            AssertLoadFailureDoesNotStartTimer(ReplayState.Completed);

            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            int load = 0;
            using (var vm = new MainViewModel(path => new FakeSource(() =>
                ++load == 1 ? new[] { Tick(T) } : new[] { Tick(T.AddMinutes(1)) }),
                scheduler, elapsed))
            {
                vm.LoadCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                Assert.AreEqual(ReplayState.Completed, vm.State);

                vm.LoadCommand.Execute(null);
                Assert.AreEqual(ReplayState.Ready, vm.State);
                Assert.IsFalse(scheduler.IsRunning);
                vm.PlayCommand.Execute(null);
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                Assert.AreEqual(ReplayState.Completed, vm.State);
                Assert.AreEqual("AAPL", vm.Current.Symbol);
            }
        }

        [TestMethod]
        public void GivenPulseBoundaryFailure_WhenCallbackRuns_ThenExceptionIsContainedAndFalsePlayingIsRemoved()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            using (MainViewModel vm = LoadedPlaying(scheduler, elapsed,
                Tick(T), Tick(T.AddSeconds(1))))
            {
                elapsed.TakeFailure = new InvalidOperationException("clock failed");
                scheduler.RaisePulse();
                Assert.AreEqual(ReplayState.Paused, vm.State);
                Assert.IsFalse(scheduler.IsRunning);
                Assert.IsFalse(elapsed.IsRunning);
                StringAssert.Contains(vm.ErrorMessage, "clock failed");

                int emitted = vm.EmittedCount;
                scheduler.RaisePulse();
                Assert.AreEqual(emitted, vm.EmittedCount);
            }
        }

        [TestMethod]
        public void GivenReturnedBatchWhenCollectionObserverFails_ThenAllTicksRemainVisibleAndErrorIsReported()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            using (MainViewModel vm = LoadedPlaying(scheduler, elapsed,
                Tick(T, "FIRST"), Tick(T, "SECOND")))
            {
                ((INotifyCollectionChanged)vm.EmittedTicks).CollectionChanged +=
                    (sender, args) => { throw new InvalidOperationException("observer failed"); };
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();

                Assert.AreEqual(ReplayState.Completed, vm.State);
                Assert.AreEqual(2, vm.EmittedCount);
                Assert.AreEqual(2, vm.EmittedTicks.Count);
                Assert.AreEqual("FIRST", vm.EmittedTicks[0].Symbol);
                Assert.AreEqual("SECOND", vm.EmittedTicks[1].Symbol);
                Assert.IsFalse(scheduler.IsRunning);
                StringAssert.Contains(vm.ErrorMessage, "observer failed");
            }
        }

        [TestMethod]
        public void GivenPlayingViewModel_WhenDisposedTwice_ThenTimerClockAndSubscriptionAreReleasedOnce()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            MainViewModel vm = LoadedPlaying(scheduler, elapsed,
                Tick(T), Tick(T.AddSeconds(1)));
            int emitted = vm.EmittedCount;
            vm.Dispose();
            vm.Dispose();
            Assert.IsFalse(scheduler.IsRunning);
            Assert.IsFalse(elapsed.IsRunning);
            Assert.AreEqual(1, scheduler.DisposeCount);
            Assert.AreEqual(1, scheduler.SubscriptionRemoves);
            Assert.AreEqual(0, scheduler.SubscriberCount);

            elapsed.SetElapsed(TimeSpan.FromHours(1));
            scheduler.RaisePulse();
            Assert.AreEqual(emitted, vm.EmittedCount);
        }

        [TestMethod]
        public void GivenAutomaticStateChanges_WhenPulsed_ThenPropertiesAndCommandsNotify()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            using (MainViewModel vm = Create(scheduler, elapsed, Tick(T)))
            {
                var changed = new List<string>();
                int pauseChanges = 0;
                int playChanges = 0;
                vm.PropertyChanged += (sender, args) => changed.Add(args.PropertyName);
                vm.PauseCommand.CanExecuteChanged += (sender, args) => pauseChanges++;
                vm.PlayCommand.CanExecuteChanged += (sender, args) => playChanges++;
                vm.LoadCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();

                CollectionAssert.IsSubsetOf(new[] { "HasSession", "State", "VirtualTimeUtc",
                    "TotalCount", "EmittedCount", "RemainingCount", "Current" }, changed);
                Assert.IsTrue(pauseChanges >= 3);
                Assert.IsTrue(playChanges >= 3);
                Assert.IsFalse(vm.PlayCommand.CanExecute(null));
                Assert.IsFalse(vm.PauseCommand.CanExecute(null));
                Assert.IsFalse(vm.StepCommand.CanExecute(null));
                Assert.IsFalse(vm.AdvanceCommand.CanExecute(null));
            }
        }

        [TestMethod]
        public void GivenRealCsvAndFakePulses_WhenPlayed_ThenProductionSourceAutomaticallyEmitsWithoutSleep()
        {
            WithCsv("TimestampUtc,Symbol,Price,Volume\n"
                + "2026-09-14T01:30:00.0000000+00:00,FIRST,10,1\n"
                + "2026-09-14T01:30:01.0000000+00:00,SECOND,20,2\n", path =>
            {
                var scheduler = new FakePulseScheduler();
                var elapsed = new FakeElapsedSource();
                using (var vm = new MainViewModel(value => new CsvMarketDataSource(value),
                    scheduler, elapsed))
                {
                    vm.CsvPath = path;
                    vm.LoadCommand.Execute(null);
                    vm.PlayCommand.Execute(null);
                    elapsed.SetElapsed(TimeSpan.Zero);
                    scheduler.RaisePulse();
                    elapsed.SetElapsed(TimeSpan.FromSeconds(1));
                    scheduler.RaisePulse();
                    Assert.AreEqual(2, vm.EmittedTicks.Count);
                    Assert.AreEqual("FIRST", vm.EmittedTicks[0].Symbol);
                    Assert.AreEqual("SECOND", vm.EmittedTicks[1].Symbol);
                    Assert.AreEqual(ReplayState.Completed, vm.State);
                }
            });
        }

        [TestMethod]
        public void GivenProductionViewModel_WhenInspected_ThenDispatcherTimerAndStopwatchAdaptersAreComposed()
        {
            using (var vm = new MainViewModel())
            {
                object scheduler = Field("pulseScheduler").GetValue(vm);
                object elapsed = Field("elapsedSource").GetValue(vm);
                Assert.IsInstanceOfType(scheduler, typeof(DispatcherTimerPulseScheduler));
                Assert.IsInstanceOfType(elapsed, typeof(StopwatchElapsedSource));

                var productionScheduler = (DispatcherTimerPulseScheduler)scheduler;
                Assert.AreEqual(TimeSpan.FromMilliseconds(100), productionScheduler.Interval);
                Assert.IsFalse(productionScheduler.IsRunning);
                FieldInfo timerField = typeof(DispatcherTimerPulseScheduler).GetField("timer",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.IsNotNull(timerField);
                Assert.IsInstanceOfType(timerField.GetValue(productionScheduler),
                    typeof(DispatcherTimer));

                FieldInfo stopwatchField = typeof(StopwatchElapsedSource).GetField("stopwatch",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.IsNotNull(stopwatchField);
                Assert.IsInstanceOfType(stopwatchField.GetValue(elapsed), typeof(Stopwatch));
            }
        }

        private static void AssertAutomaticSpeed(decimal speed, TimeSpan elapsedValue)
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            using (MainViewModel vm = Create(scheduler, elapsed,
                Tick(T), Tick(T.AddSeconds(2))))
            {
                vm.LoadCommand.Execute(null);
                vm.SpeedMultiplierText = speed.ToString(CultureInfo.InvariantCulture);
                vm.ApplySpeedCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                elapsed.SetElapsed(elapsedValue);
                scheduler.RaisePulse();
                Assert.AreEqual(ReplayState.Completed, vm.State,
                    "Automatic elapsed should be scaled only by the Core at speed " + speed + ".");
                Assert.AreEqual(2, vm.EmittedCount);
                Assert.AreEqual(T.AddSeconds(2), vm.VirtualTimeUtc);
            }
        }

        private static void AssertLoadFailureDoesNotStartTimer(ReplayState state)
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            int attempt = 0;
            using (var vm = new MainViewModel(path =>
            {
                if (++attempt == 1) return new FakeSource(() => state == ReplayState.Paused
                    ? (IReadOnlyList<MarketTick>)new[] { Tick(T), Tick(T.AddSeconds(1)) }
                    : new[] { Tick(T) });
                throw new IOException("reload failed");
            }, scheduler, elapsed))
            {
                vm.LoadCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                if (state == ReplayState.Paused)
                {
                    elapsed.SetElapsed(TimeSpan.Zero);
                    vm.PauseCommand.Execute(null);
                }
                else
                {
                    elapsed.SetElapsed(TimeSpan.Zero);
                    scheduler.RaisePulse();
                }
                Assert.AreEqual(state, vm.State);
                int starts = scheduler.StartCount;
                vm.LoadCommand.Execute(null);
                Assert.AreEqual(state, vm.State);
                Assert.AreEqual(starts, scheduler.StartCount);
                Assert.IsFalse(scheduler.IsRunning);
            }
        }

        private static FieldInfo Field(string name)
        {
            FieldInfo field = typeof(MainViewModel).GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, "Expected MainViewModel field " + name + ".");
            return field;
        }

        private static MainViewModel Create(FakePulseScheduler scheduler,
            FakeElapsedSource elapsed, params MarketTick[] ticks)
        {
            return new MainViewModel(path => new FakeSource(() => ticks), scheduler, elapsed)
            {
                CsvPath = "fake.csv"
            };
        }

        private static MainViewModel LoadedPlaying(FakePulseScheduler scheduler,
            FakeElapsedSource elapsed, params MarketTick[] ticks)
        {
            MainViewModel vm = Create(scheduler, elapsed, ticks);
            vm.LoadCommand.Execute(null);
            vm.PlayCommand.Execute(null);
            return vm;
        }

        private static MarketTick Tick(DateTimeOffset timestamp, string symbol = "AAPL")
        {
            return new MarketTick(symbol, timestamp, 10m, 1);
        }

        private static void WithCsv(string content, Action<string> check)
        {
            string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "AutomaticReplayCsv-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(directory, "ticks.csv");
            Directory.CreateDirectory(directory);
            try
            {
                File.WriteAllText(path, content, new UTF8Encoding(false, true));
                check(path);
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        private sealed class FakeSource : IMarketDataSource
        {
            private readonly Func<IReadOnlyList<MarketTick>> load;
            internal FakeSource(Func<IReadOnlyList<MarketTick>> load) { this.load = load; }
            public IReadOnlyList<MarketTick> Load() { return load(); }
        }

        private sealed class FakePulseScheduler : IReplayPulseScheduler
        {
            private EventHandler pulse;
            private bool disposed;

            public event EventHandler Pulse
            {
                add { pulse += value; SubscriptionAdds++; }
                remove { pulse -= value; SubscriptionRemoves++; }
            }

            public bool IsRunning { get; private set; }
            internal int StartCount { get; private set; }
            internal int StopCount { get; private set; }
            internal int DisposeCount { get; private set; }
            internal int SubscriptionAdds { get; private set; }
            internal int SubscriptionRemoves { get; private set; }
            internal int SubscriberCount
            {
                get { return pulse == null ? 0 : pulse.GetInvocationList().Length; }
            }

            public void Start()
            {
                if (disposed || IsRunning) return;
                IsRunning = true;
                StartCount++;
            }

            public void Stop()
            {
                if (!IsRunning) return;
                IsRunning = false;
                StopCount++;
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                Stop();
                DisposeCount++;
                pulse = null;
            }

            internal void RaisePulse()
            {
                EventHandler handler = pulse;
                if (handler != null) handler(this, EventArgs.Empty);
            }
        }

        private sealed class FakeElapsedSource : IMonotonicElapsedSource
        {
            private TimeSpan elapsed;
            internal Exception TakeFailure { get; set; }
            public bool IsRunning { get; private set; }
            internal int StartCount { get; private set; }
            internal int TakeCount { get; private set; }
            internal int StopCount { get; private set; }
            internal int CancelCount { get; private set; }

            public void StartSegment()
            {
                IsRunning = true;
                elapsed = TimeSpan.Zero;
                StartCount++;
            }

            public TimeSpan TakeElapsedAndRestart()
            {
                if (TakeFailure != null)
                {
                    Exception failure = TakeFailure;
                    TakeFailure = null;
                    throw failure;
                }
                TakeCount++;
                TimeSpan value = elapsed;
                elapsed = TimeSpan.Zero;
                return value;
            }

            public TimeSpan StopSegment()
            {
                StopCount++;
                IsRunning = false;
                TimeSpan value = elapsed;
                elapsed = TimeSpan.Zero;
                return value;
            }

            public void CancelSegment()
            {
                CancelCount++;
                IsRunning = false;
                elapsed = TimeSpan.Zero;
            }

            internal void SetElapsed(TimeSpan value) { elapsed = value; }
        }
    }
}
