using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Orders;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Wpf;
using MarketReplayLab.Wpf.Timing;
using MarketReplayLab.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class WpfActiveOrderCancellationTests
    {
        private static readonly DateTimeOffset T =
            new DateTimeOffset(2026, 10, 1, 2, 0, 0, TimeSpan.Zero);

        [TestMethod]
        public void GivenInvalidOrOrdinalOrderId_WhenCancelledThroughSession_ThenLookupIsExactAndFailureIsAtomic()
        {
            var exact = new LimitOrder("Case", "AAPL", OrderSide.Buy, 10m, 3);
            var differentCase = new LimitOrder("case", "AAPL", OrderSide.Buy, 10m, 4);
            var session = new ReplayMatchingSession(new[] { Tick(T) },
                new[] { exact, differentCase });

            AssertArgument<ArgumentNullException>(() => session.CancelOrder(null), "orderId");
            AssertArgument<ArgumentException>(() => session.CancelOrder(string.Empty), "orderId");
            AssertArgument<ArgumentException>(() => session.CancelOrder("   "), "orderId");
            AssertArgument<ArgumentException>(() => session.CancelOrder("CASE"), "orderId");
            AssertArgument<ArgumentException>(() => session.CancelOrder(" Case "), "orderId");
            Assert.AreEqual(OrderStatus.Submitted, exact.Status);
            Assert.AreEqual(OrderStatus.Submitted, differentCase.Status);
            Assert.AreEqual(ReplayState.Ready, session.State);
            Assert.AreEqual(0, session.EmittedCount);

            session.CancelOrder("Case");

            AssertOrder(exact, OrderStatus.Cancelled, 0, 3);
            AssertOrder(differentCase, OrderStatus.Submitted, 0, 4);
        }

        [TestMethod]
        public void GivenSubmittedOrPartiallyFilledOrder_WhenCancelledThroughSession_ThenCoreStateChangesOnlyOnce()
        {
            var submitted = new LimitOrder("SUB", "MSFT", OrderSide.Sell, 20m, 5);
            var submittedSession = new ReplayMatchingSession(new[] { Tick(T, "AAPL") },
                new[] { submitted });
            submittedSession.CancelOrder("SUB");
            AssertOrder(submitted, OrderStatus.Cancelled, 0, 5);

            submittedSession.CancelOrder("SUB");
            AssertOrder(submitted, OrderStatus.Cancelled, 0, 5);
            Assert.AreEqual(ReplayState.Ready, submittedSession.State);
            Assert.AreEqual(T, submittedSession.VirtualTimeUtc);
            Assert.AreEqual(0, submittedSession.EmittedCount);

            var partial = new LimitOrder("PART", "AAPL", OrderSide.Buy, 10m, 5);
            var session = new ReplayMatchingSession(new[] {
                Tick(T, volume: 2), Tick(T.AddSeconds(1), volume: 10) },
                new[] { partial });
            session.Play();
            ReplayMatchBatch first = session.Advance(TimeSpan.Zero);
            Assert.AreEqual(1, first.Executions.Count);
            AssertOrder(partial, OrderStatus.PartiallyFilled, 2, 3);
            ReplayState state = session.State;
            DateTimeOffset? time = session.VirtualTimeUtc;
            MarketTick current = session.Current;
            int emitted = session.EmittedCount;
            int remaining = session.RemainingCount;

            session.CancelOrder("PART");
            session.CancelOrder("PART");

            AssertOrder(partial, OrderStatus.Cancelled, 2, 3);
            Assert.AreEqual(state, session.State);
            Assert.AreEqual(time, session.VirtualTimeUtc);
            Assert.AreSame(current, session.Current);
            Assert.AreEqual(emitted, session.EmittedCount);
            Assert.AreEqual(remaining, session.RemainingCount);
            ReplayMatchBatch second = session.Advance(TimeSpan.FromSeconds(1));
            Assert.AreEqual(0, second.Executions.Count,
                "A cancelled runtime order must not match a later crossing tick.");
        }

        [TestMethod]
        public void GivenFilledOrCancelledOrder_WhenSessionCancelIsCalled_ThenAggregateContractAndAtomicityArePreserved()
        {
            var filled = new LimitOrder("FILLED", "AAPL", OrderSide.Buy, 10m, 1);
            var other = new LimitOrder("OTHER", "AAPL", OrderSide.Buy, 10m, 2);
            var session = new ReplayMatchingSession(new[] { Tick(T, volume: 1) },
                new[] { filled, other });
            session.Play();
            ReplayMatchBatch batch = session.Advance(TimeSpan.Zero);
            Assert.AreEqual(1, batch.Executions.Count);
            AssertOrder(filled, OrderStatus.Filled, 1, 0);
            AssertOrder(other, OrderStatus.Submitted, 0, 2);
            ReplayState state = session.State;
            DateTimeOffset? time = session.VirtualTimeUtc;
            MarketTick current = session.Current;

            InvalidOperationException failure = Capture<InvalidOperationException>(
                () => session.CancelOrder("FILLED"));

            StringAssert.Contains(failure.Message, "Filled orders cannot be cancelled");
            AssertOrder(filled, OrderStatus.Filled, 1, 0);
            AssertOrder(other, OrderStatus.Submitted, 0, 2);
            Assert.AreEqual(state, session.State);
            Assert.AreEqual(time, session.VirtualTimeUtc);
            Assert.AreSame(current, session.Current);
            Assert.AreEqual(1, session.EmittedCount);
            Assert.AreEqual(0, session.RemainingCount);

            other.Cancel();
            session.CancelOrder("OTHER");
            AssertOrder(other, OrderStatus.Cancelled, 0, 2);
        }

        [TestMethod]
        public void GivenSeveralEligibleOrders_WhenOneIsCancelled_ThenOnlyOtherOrdersConsumeLaterLiquidity()
        {
            var cancelled = new LimitOrder("CANCEL", "AAPL", OrderSide.Buy, 10m, 3);
            var eligible = new LimitOrder("KEEP", "AAPL", OrderSide.Buy, 10m, 3);
            var session = new ReplayMatchingSession(new[] { Tick(T, volume: 3) },
                new[] { cancelled, eligible });
            session.CancelOrder("CANCEL");
            session.Play();

            ReplayMatchBatch batch = session.Advance(TimeSpan.Zero);

            Assert.AreEqual(1, batch.Executions.Count);
            Assert.AreEqual("KEEP", batch.Executions[0].OrderId);
            Assert.AreEqual(3, batch.Executions[0].ExecutedQuantity);
            AssertOrder(cancelled, OrderStatus.Cancelled, 0, 3);
            AssertOrder(eligible, OrderStatus.Filled, 3, 0);
        }

        [TestMethod]
        public void GivenPausedOrCompletedSession_WhenEligibleOrderIsCancelled_ThenOnlyOrderStateChanges()
        {
            var pausedOrder = new LimitOrder("PAUSED", "AAPL", OrderSide.Buy, 10m, 2);
            var pausedSession = new ReplayMatchingSession(new[] { Tick(T) },
                new[] { pausedOrder });
            pausedSession.Play();
            pausedSession.Pause();
            DateTimeOffset? pausedTime = pausedSession.VirtualTimeUtc;

            pausedSession.CancelOrder("PAUSED");

            AssertOrder(pausedOrder, OrderStatus.Cancelled, 0, 2);
            Assert.AreEqual(ReplayState.Paused, pausedSession.State);
            Assert.AreEqual(pausedTime, pausedSession.VirtualTimeUtc);
            Assert.AreEqual(0, pausedSession.EmittedCount);

            var completedOrder = new LimitOrder("COMPLETED", "AAPL", OrderSide.Buy, 10m, 2);
            var completedSession = new ReplayMatchingSession(new[] { Tick(T, "MSFT") },
                new[] { completedOrder });
            completedSession.Play();
            ReplayMatchBatch completedBatch = completedSession.Advance(TimeSpan.Zero);
            Assert.AreEqual(0, completedBatch.Executions.Count);
            Assert.AreEqual(ReplayState.Completed, completedSession.State);
            DateTimeOffset? completedTime = completedSession.VirtualTimeUtc;
            MarketTick completedCurrent = completedSession.Current;

            completedSession.CancelOrder("COMPLETED");

            AssertOrder(completedOrder, OrderStatus.Cancelled, 0, 2);
            Assert.AreEqual(ReplayState.Completed, completedSession.State);
            Assert.AreEqual(completedTime, completedSession.VirtualTimeUtc);
            Assert.AreSame(completedCurrent, completedSession.Current);
            Assert.AreEqual(1, completedSession.EmittedCount);
            Assert.AreEqual(0, completedSession.RemainingCount);
        }

        [TestMethod]
        public void GivenActiveOrderSelections_WhenObserved_ThenCancelCommandAvailabilityFollowsPresentationState()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            using (var vm = Create(scheduler, elapsed, Tick(T, volume: 2)))
            {
                vm.SelectedActiveOrder = new ActiveOrderRow(
                    new LimitOrder("STALE", "AAPL", OrderSide.Buy, 10m, 1));
                Assert.IsFalse(vm.CancelOrderCommand.CanExecute(null));
                vm.SelectedActiveOrder = null;
                Add(vm, "A", 3);
                vm.LoadCommand.Execute(null);
                Assert.IsFalse(vm.CancelOrderCommand.CanExecute(null));

                vm.SelectedActiveOrder = vm.ActiveOrders.Single();
                Assert.IsTrue(vm.CancelOrderCommand.CanExecute(null));
                vm.PlayCommand.Execute(null);
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                vm.SelectedActiveOrder = vm.ActiveOrders.Single();
                Assert.AreEqual(OrderStatus.PartiallyFilled, vm.SelectedActiveOrder.Status);
                Assert.IsTrue(vm.CancelOrderCommand.CanExecute(null));

                vm.CancelOrderCommand.Execute(null);
                Assert.AreEqual(OrderStatus.Cancelled, vm.ActiveOrders.Single().Status);
                Assert.IsNull(vm.SelectedActiveOrder);
                vm.SelectedActiveOrder = vm.ActiveOrders.Single();
                Assert.IsFalse(vm.CancelOrderCommand.CanExecute(null));
            }

            using (var filledVm = Create(new FakePulseScheduler(), new FakeElapsedSource(),
                Tick(T, volume: 1)))
            {
                Add(filledVm, "F", 1);
                filledVm.LoadCommand.Execute(null);
                filledVm.PlayCommand.Execute(null);
                filledVm.StepCommand.Execute(null);
                filledVm.SelectedActiveOrder = filledVm.ActiveOrders.Single();
                Assert.AreEqual(OrderStatus.Filled, filledVm.SelectedActiveOrder.Status);
                Assert.IsFalse(filledVm.CancelOrderCommand.CanExecute(null));
            }
        }

        [TestMethod]
        public void GivenPlayingPartialOrder_WhenCancelledFromViewModel_ThenTimerElapsedAndReplayPresentationAreUntouched()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            using (var vm = Create(scheduler, elapsed,
                Tick(T, volume: 1), Tick(T.AddSeconds(1), volume: 5)))
            {
                Add(vm, "CANCEL", 3);
                Add(vm, "KEEP", 3);
                vm.LoadCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                Assert.AreEqual(1, vm.Executions.Count);
                Assert.AreEqual(OrderStatus.PartiallyFilled, vm.ActiveOrders[0].Status);
                vm.SelectedActiveOrder = vm.ActiveOrders[0];
                int starts = scheduler.StartCount;
                int stops = scheduler.StopCount;
                int segmentStarts = elapsed.StartCount;
                int segmentStops = elapsed.StopCount;
                int segmentCancels = elapsed.CancelCount;
                ReplayState? state = vm.State;
                DateTimeOffset? time = vm.VirtualTimeUtc;
                MarketTick current = vm.Current;
                int emitted = vm.EmittedTicks.Count;
                int executions = vm.Executions.Count;
                int staged = vm.StagedOrders.Count;
                StagedLimitOrder[] stagedSnapshot = vm.StagedOrders.ToArray();

                vm.CancelOrderCommand.Execute(null);

                Assert.AreEqual(OrderStatus.Cancelled, vm.ActiveOrders[0].Status);
                Assert.AreEqual(1, vm.ActiveOrders[0].FilledQuantity);
                Assert.AreEqual(2, vm.ActiveOrders[0].RemainingQuantity);
                Assert.AreEqual(state, vm.State);
                Assert.AreEqual(time, vm.VirtualTimeUtc);
                Assert.AreSame(current, vm.Current);
                Assert.AreEqual(emitted, vm.EmittedTicks.Count);
                Assert.AreEqual(executions, vm.Executions.Count);
                Assert.AreEqual(staged, vm.StagedOrders.Count);
                CollectionAssert.AreEqual(stagedSnapshot, vm.StagedOrders.ToArray());
                Assert.IsTrue(scheduler.IsRunning);
                Assert.AreEqual(starts, scheduler.StartCount);
                Assert.AreEqual(stops, scheduler.StopCount);
                Assert.AreEqual(segmentStarts, elapsed.StartCount);
                Assert.AreEqual(segmentStops, elapsed.StopCount);
                Assert.AreEqual(segmentCancels, elapsed.CancelCount);

                elapsed.SetElapsed(TimeSpan.FromSeconds(1));
                scheduler.RaisePulse();
                Assert.AreEqual(2, vm.Executions.Count);
                Assert.AreEqual("KEEP", vm.Executions[1].OrderId);
                Assert.AreEqual(OrderStatus.Cancelled, vm.ActiveOrders[0].Status);
                Assert.AreEqual(OrderStatus.Filled, vm.ActiveOrders[1].Status);
            }
        }

        [TestMethod]
        public void GivenActiveSelection_WhenLoadSucceedsOrFails_ThenSelectionLifecycleIsSafeAndAtomic()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            int attempt = 0;
            using (var vm = new MainViewModel(path =>
            {
                attempt++;
                if (attempt == 2) throw new IOException("candidate failed");
                return new FakeSource(() => new[] { Tick(T), Tick(T.AddSeconds(1)) });
            }, scheduler, elapsed))
            {
                vm.CsvPath = "fake.csv";
                Add(vm, "A", 2);
                vm.LoadCommand.Execute(null);
                ActiveOrderRow original = vm.ActiveOrders.Single();
                vm.SelectedActiveOrder = original;

                vm.LoadCommand.Execute(null);

                Assert.AreSame(original, vm.ActiveOrders.Single());
                Assert.AreSame(original, vm.SelectedActiveOrder,
                    "A failed candidate Load must preserve a still-valid selection.");
                Assert.IsTrue(vm.CancelOrderCommand.CanExecute(null));

                vm.LoadCommand.Execute(null);

                Assert.AreNotSame(original, vm.ActiveOrders.Single());
                Assert.IsNull(vm.SelectedActiveOrder,
                    "A successful Load must not retain a row from the old runtime session.");
                Assert.IsFalse(vm.CancelOrderCommand.CanExecute(null));
            }
        }

        [TestMethod]
        public void GivenUnexpectedSessionCancellationFailure_WhenCommandExecutes_ThenErrorIsDiagnosticAndPlaybackIsUntouched()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            using (var vm = new MainViewModel(
                path => new FakeSource(() => new[] { Tick(T), Tick(T.AddSeconds(1)) }),
                scheduler,
                elapsed,
                (source, orders) => new ReplayMatchingSession(source.Load(), new[]
                {
                    new LimitOrder("OTHER", "AAPL", OrderSide.Buy, 10m, 1)
                })))
            {
                vm.CsvPath = "fake.csv";
                Add(vm, "VISIBLE", 2);
                vm.LoadCommand.Execute(null);
                ActiveOrderRow row = vm.ActiveOrders.Single();
                vm.SelectedActiveOrder = row;
                vm.PlayCommand.Execute(null);
                int starts = scheduler.StartCount;
                int stops = scheduler.StopCount;
                int segmentStarts = elapsed.StartCount;
                int segmentStops = elapsed.StopCount;
                int segmentCancels = elapsed.CancelCount;

                vm.CancelOrderCommand.Execute(null);

                StringAssert.Contains(vm.ErrorMessage, "Order ID was not found");
                Assert.AreSame(row, vm.ActiveOrders.Single());
                Assert.AreSame(row, vm.SelectedActiveOrder);
                Assert.AreEqual(OrderStatus.Submitted, row.Status);
                Assert.AreEqual(ReplayState.Playing, vm.State);
                Assert.IsTrue(scheduler.IsRunning);
                Assert.AreEqual(starts, scheduler.StartCount);
                Assert.AreEqual(stops, scheduler.StopCount);
                Assert.AreEqual(segmentStarts, elapsed.StartCount);
                Assert.AreEqual(segmentStops, elapsed.StopCount);
                Assert.AreEqual(segmentCancels, elapsed.CancelCount);
                Assert.AreEqual(0, vm.EmittedTicks.Count);
                Assert.AreEqual(0, vm.Executions.Count);
                Assert.AreEqual(1, vm.StagedOrders.Count);
            }
        }

        [TestMethod]
        public void GivenCancelCommandObservers_WhenSelectionAndStateChange_ThenCanExecuteNotificationsAreRaised()
        {
            using (var vm = Create(new FakePulseScheduler(), new FakeElapsedSource(), Tick(T)))
            {
                int changes = 0;
                vm.CancelOrderCommand.CanExecuteChanged += (sender, args) => changes++;
                Add(vm, "A", 1);
                vm.LoadCommand.Execute(null);
                int afterLoad = changes;
                vm.SelectedActiveOrder = vm.ActiveOrders.Single();
                Assert.IsTrue(changes > afterLoad);
                int afterSelection = changes;
                vm.CancelOrderCommand.Execute(null);
                Assert.IsTrue(changes > afterSelection);
                Assert.IsFalse(vm.CancelOrderCommand.CanExecute(null));
            }
        }


        private static MainViewModel Create(FakePulseScheduler scheduler,
            FakeElapsedSource elapsed, params MarketTick[] ticks)
        {
            return new MainViewModel(path => new FakeSource(() => ticks), scheduler, elapsed)
            {
                CsvPath = "fake.csv"
            };
        }

        private static void Add(MainViewModel vm, string id, long quantity)
        {
            vm.OrderIdText = id;
            vm.OrderSymbolText = "AAPL";
            vm.SelectedOrderSide = OrderSide.Buy;
            vm.LimitPriceText = "10";
            vm.QuantityText = quantity.ToString(System.Globalization.CultureInfo.InvariantCulture);
            vm.AddOrderCommand.Execute(null);
            Assert.AreEqual(string.Empty, vm.ErrorMessage);
        }

        private static MarketTick Tick(DateTimeOffset timestamp, string symbol = "AAPL",
            decimal price = 9m, long volume = 1)
        {
            return new MarketTick(symbol, timestamp, price, volume);
        }

        private static void AssertOrder(LimitOrder order, OrderStatus status,
            long filled, long remaining)
        {
            Assert.AreEqual(status, order.Status);
            Assert.AreEqual(filled, order.FilledQuantity);
            Assert.AreEqual(remaining, order.RemainingQuantity);
            Assert.AreEqual(order.Quantity, order.FilledQuantity + order.RemainingQuantity);
        }

        private static void AssertActivePanelLayout(Grid panel, Button button,
            DataGrid grid, string widthDescription)
        {
            Assert.IsTrue(button.ActualWidth > 0 && button.ActualHeight > 0,
                "The cancel button must receive usable space at " + widthDescription + ".");
            Assert.IsTrue(grid.ActualWidth > 0 && grid.ActualHeight > 0,
                "The active-order grid must receive usable space at " + widthDescription + ".");
            Rect buttonBounds = button.TransformToAncestor(panel).TransformBounds(
                new Rect(button.RenderSize));
            Rect gridBounds = grid.TransformToAncestor(panel).TransformBounds(
                new Rect(grid.RenderSize));
            Assert.IsTrue(buttonBounds.Right <= panel.ActualWidth + 0.5,
                "The cancel button must remain inside the tab at " + widthDescription + ".");
            Assert.IsTrue(gridBounds.Right <= panel.ActualWidth + 0.5,
                "The active-order grid must remain inside the tab at " + widthDescription + ".");
            Assert.IsTrue(gridBounds.Top >= buttonBounds.Bottom - 0.5,
                "The active-order grid must not overlap the cancel button at "
                + widthDescription + ".");
            Assert.IsTrue(gridBounds.Bottom <= panel.ActualHeight + 0.5,
                "The active-order grid must remain vertically inside the tab at "
                + widthDescription + ".");
        }

        private static void AssertArgument<TException>(Action action, string parameterName)
            where TException : ArgumentException
        {
            TException failure = Capture<TException>(action);
            Assert.AreEqual(parameterName, failure.ParamName);
        }

        private static TException Capture<TException>(Action action)
            where TException : Exception
        {
            try { action(); }
            catch (TException failure) { return failure; }
            Assert.Fail("Expected " + typeof(TException).Name + ".");
            return null;
        }

        private static IEnumerable<TElement> Descendants<TElement>(DependencyObject root)
            where TElement : DependencyObject
        {
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, index);
                TElement match = child as TElement;
                if (match != null) yield return match;
                foreach (TElement descendant in Descendants<TElement>(child))
                    yield return descendant;
            }
        }

        private static void RunOnStaThread(Action action)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try { action(); }
                catch (Exception exception) { failure = exception; }
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            if (!thread.Join(TimeSpan.FromSeconds(15)))
                Assert.Fail("The WPF cancellation layout test did not finish within 15 seconds.");
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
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
            public event EventHandler Pulse { add { pulse += value; } remove { pulse -= value; } }
            public bool IsRunning { get; private set; }
            internal int StartCount { get; private set; }
            internal int StopCount { get; private set; }
            public void Start()
            {
                if (!IsRunning) { IsRunning = true; StartCount++; }
            }
            public void Stop()
            {
                if (IsRunning) StopCount++;
                IsRunning = false;
            }
            public void Dispose() { Stop(); pulse = null; }
            internal void RaisePulse()
            {
                EventHandler handler = pulse;
                if (handler != null) handler(this, EventArgs.Empty);
            }
        }

        private sealed class FakeElapsedSource : IMonotonicElapsedSource
        {
            private TimeSpan elapsed;
            public bool IsRunning { get; private set; }
            internal int StartCount { get; private set; }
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
                TimeSpan value = elapsed;
                elapsed = TimeSpan.Zero;
                return value;
            }
            public TimeSpan StopSegment()
            {
                IsRunning = false;
                TimeSpan value = elapsed;
                elapsed = TimeSpan.Zero;
                StopCount++;
                return value;
            }
            public void CancelSegment()
            {
                IsRunning = false;
                elapsed = TimeSpan.Zero;
                CancelCount++;
            }
            internal void SetElapsed(TimeSpan value) { elapsed = value; }
        }
    }
}
