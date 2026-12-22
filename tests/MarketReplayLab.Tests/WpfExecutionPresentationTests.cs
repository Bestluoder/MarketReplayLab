using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Matching;
using MarketReplayLab.Core.Orders;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Infrastructure.MarketData;
using MarketReplayLab.Wpf;
using MarketReplayLab.Wpf.Timing;
using MarketReplayLab.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class WpfExecutionPresentationTests
    {
        private static readonly DateTimeOffset T =
            new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero);

        [TestMethod]
        public void GivenPresentationSurface_WhenInspected_ThenRowsAndCollectionsAreImmutableAndInitiallyEmpty()
        {
            using (var vm = Create(new FakePulseScheduler(), new FakeElapsedSource(), Tick(T)))
            {
                Assert.AreEqual(0, vm.ActiveOrders.Count);
                Assert.AreEqual(0, vm.Executions.Count);
                Assert.IsInstanceOfType(vm.ActiveOrders,
                    typeof(ReadOnlyObservableCollection<ActiveOrderRow>));
                Assert.IsInstanceOfType(vm.Executions,
                    typeof(ReadOnlyObservableCollection<OrderExecution>));
                ActiveOrderRow unavailableRow = null;
                OrderExecution unavailableExecution = null;
                Capture<NotSupportedException>(() =>
                    ((IList<ActiveOrderRow>)vm.ActiveOrders).Add(unavailableRow));
                Capture<NotSupportedException>(() =>
                    ((IList<ActiveOrderRow>)vm.ActiveOrders).Remove(unavailableRow));
                Capture<NotSupportedException>(() =>
                    ((IList<ActiveOrderRow>)vm.ActiveOrders).Clear());
                Capture<NotSupportedException>(() =>
                    ((IList<OrderExecution>)vm.Executions).Add(unavailableExecution));
                Capture<NotSupportedException>(() =>
                    ((IList<OrderExecution>)vm.Executions).Remove(unavailableExecution));
                Capture<NotSupportedException>(() =>
                    ((IList<OrderExecution>)vm.Executions).Clear());
            }

            Type rowType = typeof(ActiveOrderRow);
            Assert.IsTrue(rowType.IsPublic);
            Assert.IsTrue(rowType.IsSealed);
            Assert.AreEqual(0, rowType.GetConstructors(BindingFlags.Public |
                BindingFlags.Instance).Length);
            PropertyInfo[] properties = rowType.GetProperties(BindingFlags.Public |
                BindingFlags.Instance);
            CollectionAssert.AreEquivalent(new[] { "OrderId", "Symbol", "Side",
                "LimitPrice", "Quantity", "FilledQuantity", "RemainingQuantity", "Status" },
                properties.Select(property => property.Name).ToArray());
            Assert.IsTrue(properties.All(property => property.CanRead && !property.CanWrite));
            Assert.IsFalse(properties.Any(property =>
                typeof(LimitOrder).IsAssignableFrom(property.PropertyType)));
            Assert.AreEqual(typeof(ReadOnlyObservableCollection<OrderExecution>),
                typeof(MainViewModel).GetProperty("Executions").PropertyType);
            Assert.IsFalse(typeof(OrderExecution).GetProperties().Any(property => property.CanWrite));
            Assert.AreEqual(0, typeof(OrderExecution).GetMethods(BindingFlags.Public |
                BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Count(method => !method.IsSpecialName));
        }

        [TestMethod]
        public void GivenStagedOrders_WhenLoadSucceeds_ThenFreshSubmittedRuntimeSnapshotsReplacePresentationAtomically()
        {
            var scheduler = new FakePulseScheduler();
            var runtimeLoads = new List<IReadOnlyList<LimitOrder>>();
            using (var vm = CreateWithCapture(scheduler, new FakeElapsedSource(),
                runtimeLoads, Tick(T)))
            {
                Add(vm, "A", " aapl ", OrderSide.Buy, "10.25", "3");
                Add(vm, "B", "msft", OrderSide.Sell, "20.5", "4");
                vm.LoadCommand.Execute(null);

                Assert.AreEqual(2, vm.ActiveOrders.Count);
                AssertActive(vm.ActiveOrders[0], "A", "AAPL", OrderSide.Buy,
                    10.25m, 3, 0, 3, OrderStatus.Submitted);
                AssertActive(vm.ActiveOrders[1], "B", "MSFT", OrderSide.Sell,
                    20.5m, 4, 0, 4, OrderStatus.Submitted);
                Assert.AreEqual(0, vm.Executions.Count);
                Assert.AreEqual(2, vm.StagedOrders.Count);
                Assert.AreEqual(1, runtimeLoads.Count);
                Assert.AreNotSame(runtimeLoads[0][0], vm.ActiveOrders[0]);
                Assert.AreEqual(ReplayState.Ready, vm.State);
                Assert.IsFalse(scheduler.IsRunning);

                vm.SelectedStagedOrder = vm.StagedOrders[0];
                vm.RemoveOrderCommand.Execute(null);
                Add(vm, "C", "2330", OrderSide.Buy, "30", "5");
                Assert.AreEqual(0, vm.Executions.Count);
                CollectionAssert.AreEqual(new[] { "A", "B" },
                    vm.ActiveOrders.Select(order => order.OrderId).ToArray(),
                    "Staging changes after Load must affect only the next Load.");

                vm.LoadCommand.Execute(null);
                CollectionAssert.AreEqual(new[] { "B", "C" },
                    vm.ActiveOrders.Select(order => order.OrderId).ToArray());
                Assert.AreNotSame(runtimeLoads[0][1], runtimeLoads[1][0]);
                Assert.AreEqual(0, vm.Executions.Count);
            }

            using (var empty = Create(new FakePulseScheduler(), new FakeElapsedSource(), Tick(T)))
            {
                empty.LoadCommand.Execute(null);
                Assert.AreEqual(0, empty.ActiveOrders.Count);
                Assert.AreEqual(0, empty.Executions.Count);
            }
        }

        [TestMethod]
        public void GivenCrossingBoundariesSymbolsAndZeroVolume_WhenAdvanced_ThenCoreMatchingStateIsPresentedWithoutExtraRules()
        {
            using (var vm = Create(new FakePulseScheduler(), new FakeElapsedSource(),
                Tick(T, "AAPL", 10.125m, 0),
                Tick(T.AddSeconds(1), "AAPL", 10.125m, 3),
                Tick(T.AddSeconds(2), "MSFT", 20m, 2),
                Tick(T.AddSeconds(3), "AAPL", 11m, 5)))
            {
                Add(vm, "BUY-EQUAL", "AAPL", OrderSide.Buy, "10.125", "2");
                Add(vm, "SELL-EQUAL", "AAPL", OrderSide.Sell, "10.125", "2");
                Add(vm, "OTHER", "MSFT", OrderSide.Buy, "20", "2");
                Add(vm, "NONCROSS", "AAPL", OrderSide.Buy, "10", "1");
                vm.LoadCommand.Execute(null);
                vm.PlayCommand.Execute(null);

                vm.StepCommand.Execute(null);
                Assert.AreEqual(0, vm.Executions.Count,
                    "A zero-volume tick must not create presentation history.");
                Assert.IsTrue(vm.ActiveOrders.All(order => order.Status == OrderStatus.Submitted));

                vm.StepCommand.Execute(null);
                CollectionAssert.AreEqual(new[] { "BUY-EQUAL", "SELL-EQUAL" },
                    vm.Executions.Select(execution => execution.OrderId).ToArray());
                CollectionAssert.AreEqual(new long[] { 2, 1 },
                    vm.Executions.Select(execution => execution.ExecutedQuantity).ToArray());
                Assert.AreEqual(10.125m, vm.Executions[0].ExecutionPrice);
                Assert.AreEqual(10.125m, vm.Executions[1].ExecutionPrice);
                Assert.AreEqual(OrderStatus.Filled, vm.ActiveOrders[0].Status);
                Assert.AreEqual(OrderStatus.PartiallyFilled, vm.ActiveOrders[1].Status);
                Assert.AreEqual(OrderStatus.Submitted, vm.ActiveOrders[2].Status);
                Assert.AreEqual(OrderStatus.Submitted, vm.ActiveOrders[3].Status);

                vm.StepCommand.Execute(null);
                Assert.AreEqual("OTHER", vm.Executions[2].OrderId);
                Assert.AreEqual(OrderStatus.Filled, vm.ActiveOrders[2].Status);
                Assert.AreEqual(OrderStatus.Submitted, vm.ActiveOrders[3].Status);

                vm.StepCommand.Execute(null);
                Assert.AreEqual("SELL-EQUAL", vm.Executions[3].OrderId);
                Assert.AreEqual(OrderStatus.Filled, vm.ActiveOrders[1].Status);
                Assert.AreEqual(OrderStatus.Submitted, vm.ActiveOrders[3].Status,
                    "A non-crossing Buy must not be changed by presentation code.");
                Assert.IsTrue(vm.ActiveOrders.All(order =>
                    order.FilledQuantity + order.RemainingQuantity == order.Quantity));
            }
        }

        [TestMethod]
        public void GivenRealMatching_WhenSteppedFromPartialToFilled_ThenSnapshotsAndExecutionsFollowBatchesExactlyOnce()
        {
            var scheduler = new FakePulseScheduler();
            using (var vm = Create(scheduler, new FakeElapsedSource(),
                Tick(T, "AAPL", 9m, 2), Tick(T.AddSeconds(1), "AAPL", 8m, 3)))
            {
                Add(vm, "A", "AAPL", OrderSide.Buy, "10", "5");
                vm.LoadCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                vm.StepCommand.Execute(null);

                AssertActive(vm.ActiveOrders.Single(), "A", "AAPL", OrderSide.Buy,
                    10m, 5, 2, 3, OrderStatus.PartiallyFilled);
                AssertExecution(vm.Executions.Single(), "A", "AAPL", OrderSide.Buy,
                    9m, 2, T);
                Assert.AreSame(vm.Executions[0], vm.Executions.Single(),
                    "The ViewModel must append the exact immutable execution object from the batch.");

                vm.StepCommand.Execute(null);
                AssertActive(vm.ActiveOrders.Single(), "A", "AAPL", OrderSide.Buy,
                    10m, 5, 5, 0, OrderStatus.Filled);
                Assert.AreEqual(2, vm.Executions.Count);
                AssertExecution(vm.Executions[1], "A", "AAPL", OrderSide.Buy,
                    8m, 3, T.AddSeconds(1));
                Assert.AreEqual(ReplayState.Completed, vm.State);
                Assert.IsFalse(scheduler.IsRunning);

                vm.StepCommand.Execute(null);
                vm.AdvanceCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                Assert.AreEqual(2, vm.Executions.Count);
                Assert.AreEqual(2, vm.EmittedTicks.Count);
            }
        }

        [TestMethod]
        public void GivenCallerPriorityAndDuplicateTicks_WhenBatchEmits_ThenExecutionHistoryKeepsCoreOrderWithoutDedupOrSorting()
        {
            var elapsed = new FakeElapsedSource();
            var scheduler = new FakePulseScheduler();
            using (var vm = Create(scheduler, elapsed,
                Tick(T, "AAPL", 10m, 3), Tick(T, "AAPL", 10m, 3)))
            {
                Add(vm, "Z", "AAPL", OrderSide.Buy, "10", "2");
                Add(vm, "A", "AAPL", OrderSide.Sell, "10", "2");
                Add(vm, "M", "AAPL", OrderSide.Buy, "10", "2");
                vm.LoadCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();

                CollectionAssert.AreEqual(new[] { "Z", "A", "A", "M" },
                    vm.Executions.Select(execution => execution.OrderId).ToArray());
                CollectionAssert.AreEqual(new long[] { 2, 1, 1, 2 },
                    vm.Executions.Select(execution => execution.ExecutedQuantity).ToArray());
                CollectionAssert.AreEqual(new[] { OrderStatus.Filled, OrderStatus.Filled,
                    OrderStatus.Filled },
                    vm.ActiveOrders.Select(order => order.Status).ToArray());
                Assert.AreEqual(2, vm.EmittedTicks.Count,
                    "Equal duplicate ticks must remain distinct in the emitted batch.");
            }
        }

        [TestMethod]
        public void GivenAutomaticManualPauseAndSpeedFlushes_WhenInterleaved_ThenEveryBatchUsesOnePresentationPipeline()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            using (var vm = Create(scheduler, elapsed,
                Tick(T, volume: 1), Tick(T.AddSeconds(1), volume: 1),
                Tick(T.AddSeconds(2), volume: 1), Tick(T.AddSeconds(3), volume: 1)))
            {
                Add(vm, "A", "AAPL", OrderSide.Buy, "10", "4");
                vm.LoadCommand.Execute(null);
                vm.PlayCommand.Execute(null);

                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                Assert.AreEqual(1, vm.Executions.Count);

                vm.ElapsedText = "00:00:00";
                vm.AdvanceCommand.Execute(null);
                Assert.AreEqual(1, vm.Executions.Count,
                    "Manual Advance(0) with no newly due tick must not change history.");
                vm.ElapsedText = "00:00:01";
                vm.AdvanceCommand.Execute(null);
                Assert.AreEqual(2, vm.Executions.Count);

                vm.StepCommand.Execute(null);
                Assert.AreEqual(3, vm.Executions.Count);

                elapsed.SetElapsed(TimeSpan.FromSeconds(1));
                vm.PauseCommand.Execute(null);
                Assert.AreEqual(4, vm.Executions.Count,
                    "Pause pending-elapsed settlement must publish its batch.");
                Assert.AreEqual(ReplayState.Completed, vm.State);
                Assert.IsFalse(scheduler.IsRunning);
                CollectionAssert.AreEqual(new[] { T, T.AddSeconds(1), T.AddSeconds(2),
                    T.AddSeconds(3) },
                    vm.Executions.Select(execution => execution.TimestampUtc).ToArray());
            }

            scheduler = new FakePulseScheduler();
            elapsed = new FakeElapsedSource();
            using (var vm = Create(scheduler, elapsed,
                Tick(T, volume: 1), Tick(T.AddSeconds(1), volume: 1),
                Tick(T.AddSeconds(2), volume: 1)))
            {
                Add(vm, "S", "AAPL", OrderSide.Buy, "10", "3");
                vm.LoadCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                elapsed.SetElapsed(TimeSpan.FromSeconds(1));
                vm.SpeedMultiplierText = "2";
                vm.ApplySpeedCommand.Execute(null);
                Assert.AreEqual(2, vm.Executions.Count,
                    "Apply Speed must publish the old-speed pending batch first.");
                elapsed.SetElapsed(TimeSpan.FromMilliseconds(500));
                scheduler.RaisePulse();
                Assert.AreEqual(3, vm.Executions.Count);
                Assert.AreEqual(OrderStatus.Filled, vm.ActiveOrders.Single().Status);
            }
        }

        [TestMethod]
        public void GivenPresentationObserverFailure_WhenAutomaticBatchReturns_ThenCompleteBatchRemainsVisibleAndBoundaryStopsSafely()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            using (var vm = Create(scheduler, elapsed,
                Tick(T, volume: 1), Tick(T, volume: 1)))
            {
                Add(vm, "A", "AAPL", OrderSide.Buy, "10", "2");
                vm.LoadCommand.Execute(null);
                ((INotifyCollectionChanged)vm.Executions).CollectionChanged +=
                    (sender, args) => { throw new InvalidOperationException("observer failed"); };
                vm.PlayCommand.Execute(null);
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();

                Assert.AreEqual(2, vm.EmittedTicks.Count);
                Assert.AreEqual(2, vm.Executions.Count,
                    "A completed Core batch must not be truncated by an observer failure.");
                Assert.AreEqual(OrderStatus.Filled, vm.ActiveOrders.Single().Status);
                Assert.AreEqual(ReplayState.Completed, vm.State);
                Assert.IsFalse(scheduler.IsRunning);
                StringAssert.Contains(vm.ErrorMessage, "observer failed");
            }
        }

        [TestMethod]
        public void GivenPlayingSession_WhenCandidateLoadFails_ThenAllRuntimePresentationAndPlaybackRemainIntact()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            int attempt = 0;
            using (var vm = new MainViewModel(path =>
            {
                if (++attempt == 1)
                    return new FakeSource(() => new[] { Tick(T, volume: 1),
                        Tick(T.AddSeconds(2), volume: 1) });
                throw new IOException("candidate failed");
            }, scheduler, elapsed))
            {
                vm.CsvPath = "fake.csv";
                Add(vm, "A", "AAPL", OrderSide.Buy, "10", "2");
                vm.LoadCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                ActiveOrderRow active = vm.ActiveOrders.Single();
                OrderExecution execution = vm.Executions.Single();
                MarketTick tick = vm.EmittedTicks.Single();
                DateTimeOffset? time = vm.VirtualTimeUtc;
                int starts = scheduler.StartCount;
                elapsed.SetElapsed(TimeSpan.FromHours(1));

                vm.LoadCommand.Execute(null);

                Assert.AreSame(active, vm.ActiveOrders.Single());
                Assert.AreSame(execution, vm.Executions.Single());
                Assert.AreSame(tick, vm.EmittedTicks.Single());
                Assert.AreEqual(time, vm.VirtualTimeUtc);
                Assert.AreEqual(ReplayState.Playing, vm.State);
                Assert.IsTrue(scheduler.IsRunning);
                Assert.AreEqual(starts + 1, scheduler.StartCount);
                Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));
            }
        }

        [TestMethod]
        public void GivenCompletedSession_WhenReloaded_ThenExecutionHistoryAndRuntimeStateResetAndCanReplayAgain()
        {
            using (var vm = Create(new FakePulseScheduler(), new FakeElapsedSource(),
                Tick(T, volume: 2)))
            {
                Add(vm, "A", "AAPL", OrderSide.Buy, "10", "2");
                vm.LoadCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                vm.StepCommand.Execute(null);
                Assert.AreEqual(OrderStatus.Filled, vm.ActiveOrders.Single().Status);
                Assert.AreEqual(1, vm.Executions.Count);

                vm.LoadCommand.Execute(null);
                AssertActive(vm.ActiveOrders.Single(), "A", "AAPL", OrderSide.Buy,
                    10m, 2, 0, 2, OrderStatus.Submitted);
                Assert.AreEqual(0, vm.Executions.Count);
                Assert.AreEqual(0, vm.EmittedTicks.Count);
                vm.PlayCommand.Execute(null);
                vm.StepCommand.Execute(null);
                Assert.AreEqual(OrderStatus.Filled, vm.ActiveOrders.Single().Status);
                Assert.AreEqual(1, vm.Executions.Count);
            }
        }

        [TestMethod]
        public void GivenPropertyObserversAndDisposal_WhenBatchesPublish_ThenCollectionsNotifyAndDisposedPulsesCannotMutate()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            var vm = Create(scheduler, elapsed, Tick(T, volume: 1));
            int activeChanges = 0;
            int executionChanges = 0;
            ((INotifyCollectionChanged)vm.ActiveOrders).CollectionChanged +=
                (sender, args) => activeChanges++;
            ((INotifyCollectionChanged)vm.Executions).CollectionChanged +=
                (sender, args) => executionChanges++;
            Add(vm, "A", "AAPL", OrderSide.Buy, "10", "1");
            vm.LoadCommand.Execute(null);
            vm.PlayCommand.Execute(null);
            elapsed.SetElapsed(TimeSpan.Zero);
            scheduler.RaisePulse();
            Assert.IsTrue(activeChanges >= 2,
                "Load and refreshed snapshots must notify collection observers.");
            Assert.AreEqual(1, executionChanges);
            ActiveOrderRow final = vm.ActiveOrders.Single();
            OrderExecution execution = vm.Executions.Single();
            vm.Dispose();
            scheduler.RaisePulse();
            Assert.AreSame(final, vm.ActiveOrders.Single());
            Assert.AreSame(execution, vm.Executions.Single());
        }

        [TestMethod]
        public void GivenProductionConstructorAndRealCsv_WhenPlayed_ThenRealFactoryPublishesActiveOrderAndExecution()
        {
            WithCsv("TimestampUtc,Symbol,Price,Volume\r\n" +
                "2026-09-14T01:30:00.0000000+00:00,AAPL,9.250000000000000000000000001,1\r\n" +
                "2026-09-14T01:30:01.0000000+00:00,AAPL,9.125,2\r\n", path =>
            {
                using (var vm = new MainViewModel())
                {
                    vm.CsvPath = path;
                    Add(vm, "REAL", "aapl", OrderSide.Buy, "10", "3");
                    vm.LoadCommand.Execute(null);
                    vm.PlayCommand.Execute(null);
                    vm.StepCommand.Execute(null);
                    AssertActive(vm.ActiveOrders.Single(), "REAL", "AAPL", OrderSide.Buy,
                        10m, 3, 1, 2, OrderStatus.PartiallyFilled);
                    AssertExecution(vm.Executions.Single(), "REAL", "AAPL", OrderSide.Buy,
                        9.250000000000000000000000001m, 1, T);
                    vm.StepCommand.Execute(null);
                    AssertActive(vm.ActiveOrders.Single(), "REAL", "AAPL", OrderSide.Buy,
                        10m, 3, 3, 0, OrderStatus.Filled);
                    AssertExecution(vm.Executions[1], "REAL", "AAPL", OrderSide.Buy,
                        9.125m, 2, T.AddSeconds(1));

                    vm.LoadCommand.Execute(null);
                    AssertActive(vm.ActiveOrders.Single(), "REAL", "AAPL", OrderSide.Buy,
                        10m, 3, 0, 3, OrderStatus.Submitted);
                    Assert.AreEqual(0, vm.Executions.Count);
                    vm.PlayCommand.Execute(null);
                    vm.StepCommand.Execute(null);
                    vm.StepCommand.Execute(null);
                    Assert.AreEqual(2, vm.Executions.Count,
                        "A repeated production Load must create fresh runtime orders.");
                }
            });
        }


        private static IEnumerable<string> ColumnBindings(XElement grid)
        {
            XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            return grid.Descendants(presentation + "DataGridTextColumn")
                .Select(column => ((string)column.Attribute("Binding") ?? string.Empty)
                    .Replace("{Binding ", string.Empty).Replace("}", string.Empty));
        }

        private static MainViewModel Create(FakePulseScheduler scheduler,
            FakeElapsedSource elapsed, params MarketTick[] ticks)
        {
            return new MainViewModel(path => new FakeSource(() => ticks), scheduler, elapsed)
            {
                CsvPath = "fake.csv"
            };
        }

        private static MainViewModel CreateWithCapture(FakePulseScheduler scheduler,
            FakeElapsedSource elapsed, List<IReadOnlyList<LimitOrder>> runtimeLoads,
            params MarketTick[] ticks)
        {
            return new MainViewModel(path => new FakeSource(() => ticks), scheduler, elapsed,
                (source, orders) =>
                {
                    runtimeLoads.Add(orders);
                    return new ReplayMatchingSessionFactory(source).Create(orders);
                }) { CsvPath = "fake.csv" };
        }

        private static void Add(MainViewModel vm, string id, string symbol, OrderSide side,
            string price, string quantity)
        {
            vm.OrderIdText = id;
            vm.OrderSymbolText = symbol;
            vm.SelectedOrderSide = side;
            vm.LimitPriceText = price;
            vm.QuantityText = quantity;
            vm.AddOrderCommand.Execute(null);
            Assert.AreEqual(string.Empty, vm.ErrorMessage);
        }

        private static MarketTick Tick(DateTimeOffset timestamp, string symbol = "AAPL",
            decimal price = 10m, long volume = 1)
        {
            return new MarketTick(symbol, timestamp, price, volume);
        }

        private static void AssertActive(ActiveOrderRow row, string id, string symbol,
            OrderSide side, decimal price, long quantity, long filled, long remaining,
            OrderStatus status)
        {
            Assert.AreEqual(id, row.OrderId);
            Assert.AreEqual(symbol, row.Symbol);
            Assert.AreEqual(side, row.Side);
            Assert.AreEqual(price, row.LimitPrice);
            Assert.AreEqual(quantity, row.Quantity);
            Assert.AreEqual(filled, row.FilledQuantity);
            Assert.AreEqual(remaining, row.RemainingQuantity);
            Assert.AreEqual(status, row.Status);
            Assert.AreEqual(row.Quantity, row.FilledQuantity + row.RemainingQuantity);
        }

        private static void AssertExecution(OrderExecution execution, string id, string symbol,
            OrderSide side, decimal price, long quantity, DateTimeOffset timestamp)
        {
            Assert.AreEqual(id, execution.OrderId);
            Assert.AreEqual(symbol, execution.Symbol);
            Assert.AreEqual(side, execution.Side);
            Assert.AreEqual(price, execution.ExecutionPrice);
            Assert.AreEqual(quantity, execution.ExecutedQuantity);
            Assert.AreEqual(timestamp, execution.TimestampUtc);
        }

        private static void WithCsv(string content, Action<string> check)
        {
            string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "ExecutionPresentationCsv-" + Guid.NewGuid().ToString("N"));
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

        private static string FindRepositoryRoot()
        {
            DirectoryInfo directory = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "MarketReplayLab.sln")))
                    return directory.FullName;
                directory = directory.Parent;
            }
            Assert.Fail("Could not locate repository root.");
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
                Assert.Fail("The WPF execution-presentation test did not finish within 15 seconds.");
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        private static TException Capture<TException>(Action action)
            where TException : Exception
        {
            try { action(); }
            catch (TException failure) { return failure; }
            Assert.Fail("Expected " + typeof(TException).Name + ".");
            return null;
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
            public void Start() { if (!IsRunning) { IsRunning = true; StartCount++; } }
            public void Stop() { IsRunning = false; }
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
            public void StartSegment() { IsRunning = true; elapsed = TimeSpan.Zero; }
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
                return value;
            }
            public void CancelSegment() { IsRunning = false; elapsed = TimeSpan.Zero; }
            internal void SetElapsed(TimeSpan value) { elapsed = value; }
        }
    }
}
