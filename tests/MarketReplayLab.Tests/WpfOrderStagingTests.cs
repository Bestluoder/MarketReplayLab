using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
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
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using MarketReplayLab.Core.MarketData;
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
    public class WpfOrderStagingTests
    {
        private static readonly DateTimeOffset T =
            new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero);

        [TestMethod]
        public void GivenNewViewModel_WhenOrderSurfaceIsObserved_ThenDefaultsBindingsAndImmutableShapeAreCorrect()
        {
            var scheduler = new FakePulseScheduler();
            using (var vm = Create(scheduler, new FakeElapsedSource(), Tick(T)))
            {
                CollectionAssert.AreEqual(new[] { OrderSide.Buy, OrderSide.Sell },
                    vm.OrderSides.ToArray());
                Assert.AreEqual(OrderSide.Buy, vm.SelectedOrderSide);
                Assert.AreEqual(string.Empty, vm.OrderIdText);
                Assert.AreEqual(string.Empty, vm.OrderSymbolText);
                Assert.AreEqual(string.Empty, vm.LimitPriceText);
                Assert.AreEqual(string.Empty, vm.QuantityText);
                Assert.IsNotNull(vm.AddOrderCommand);
                Assert.IsNotNull(vm.RemoveOrderCommand);
                Assert.IsFalse(vm.RemoveOrderCommand.CanExecute(null));

                var changed = new List<string>();
                int removeChanges = 0;
                vm.PropertyChanged += (sender, args) => changed.Add(args.PropertyName);
                vm.RemoveOrderCommand.CanExecuteChanged += (sender, args) => removeChanges++;
                vm.OrderIdText = "O-1";
                vm.OrderSymbolText = "aapl";
                vm.SelectedOrderSide = OrderSide.Sell;
                vm.LimitPriceText = "10.25";
                vm.QuantityText = "7";
                Add(vm);
                vm.SelectedStagedOrder = vm.StagedOrders[0];

                CollectionAssert.IsSubsetOf(new[] { "OrderIdText", "OrderSymbolText",
                    "SelectedOrderSide", "LimitPriceText", "QuantityText",
                    "SelectedStagedOrder" }, changed);
                Assert.IsTrue(removeChanges > 0);
                Assert.IsTrue(vm.RemoveOrderCommand.CanExecute(null));

                IList<StagedLimitOrder> exposed = vm.StagedOrders;
                Capture<NotSupportedException>(() => exposed.Add(vm.StagedOrders[0]));
                Capture<NotSupportedException>(() => exposed.Remove(vm.StagedOrders[0]));
                Capture<NotSupportedException>(() => exposed.Clear());
            }

            Type stagedType = typeof(StagedLimitOrder);
            Assert.IsTrue(stagedType.IsPublic);
            Assert.IsTrue(stagedType.IsSealed);
            Assert.AreEqual(0, stagedType.GetConstructors(BindingFlags.Public |
                BindingFlags.Instance).Length);
            PropertyInfo[] properties = stagedType.GetProperties(BindingFlags.Public |
                BindingFlags.Instance);
            CollectionAssert.AreEquivalent(new[] { "OrderId", "Symbol", "Side",
                "LimitPrice", "Quantity" }, properties.Select(p => p.Name).ToArray());
            Assert.IsTrue(properties.All(p => p.CanRead && !p.CanWrite));
            Assert.IsFalse(properties.Any(p => p.Name == "Status" ||
                p.Name == "FilledQuantity" || p.Name == "RemainingQuantity"));
        }

        [TestMethod]
        public void GivenValidOrders_WhenAdded_ThenCoreNormalizationExactValuesOrderAndFieldResetArePreserved()
        {
            using (var vm = Create(new FakePulseScheduler(), new FakeElapsedSource(), Tick(T)))
            {
                Add(vm, " buy-1 ", " a@b ", OrderSide.Buy,
                    "79228162514264337593543950335", long.MaxValue.ToString(CultureInfo.InvariantCulture));
                Add(vm, "SELL-1", "2330", OrderSide.Sell, "10.125", "2");
                Add(vm, "DOT", "BRK.B", OrderSide.Buy, "1.5", "3");
                Add(vm, "HYPHEN", "BTC-USD", OrderSide.Sell, "2.5", "4");
                Add(vm, "LONG", new string('x', 1000), OrderSide.Sell, "3.5", "5");

                Assert.AreEqual(5, vm.StagedOrders.Count);
                Assert.AreEqual("buy-1", vm.StagedOrders[0].OrderId);
                Assert.AreEqual("A@B", vm.StagedOrders[0].Symbol);
                Assert.AreEqual(OrderSide.Buy, vm.StagedOrders[0].Side);
                Assert.AreEqual(decimal.MaxValue, vm.StagedOrders[0].LimitPrice);
                Assert.AreEqual(long.MaxValue, vm.StagedOrders[0].Quantity);
                CollectionAssert.AreEqual(new[] { "buy-1", "SELL-1", "DOT", "HYPHEN", "LONG" },
                    vm.StagedOrders.Select(order => order.OrderId).ToArray());
                Assert.AreEqual(new string('X', 1000), vm.StagedOrders[4].Symbol);
                Assert.AreEqual(OrderSide.Sell, vm.SelectedOrderSide,
                    "Successful Add must preserve the selected side.");
                Assert.AreEqual(string.Empty, vm.OrderIdText);
                Assert.AreEqual(string.Empty, vm.OrderSymbolText);
                Assert.AreEqual(string.Empty, vm.LimitPriceText);
                Assert.AreEqual(string.Empty, vm.QuantityText);
                Assert.AreEqual(string.Empty, vm.ErrorMessage);
            }
        }

        [TestMethod]
        public void GivenInvalidOrderInputs_WhenAdded_ThenFailureIsAtomicDiagnosticAndCultureInvariant()
        {
            using (var vm = Create(new FakePulseScheduler(), new FakeElapsedSource(), Tick(T)))
            {
                Add(vm, "GOOD", "AAPL", OrderSide.Buy, "10", "1");
                StagedLimitOrder existing = vm.StagedOrders[0];
                AssertInvalid(vm, string.Empty, "AAPL", OrderSide.Buy, "10", "1", "order");
                AssertInvalid(vm, "   ", "AAPL", OrderSide.Buy, "10", "1", "order");
                AssertInvalid(vm, "O", string.Empty, OrderSide.Buy, "10", "1", "symbol");
                AssertInvalid(vm, "O", "   ", OrderSide.Buy, "10", "1", "symbol");
                AssertInvalid(vm, "O", "AAPL", (OrderSide)999, "10", "1", "side");
                AssertInvalid(vm, "O", "AAPL", OrderSide.Buy, "bad", "1", "price");
                AssertInvalid(vm, "O", "AAPL", OrderSide.Buy, "0", "1", "price");
                AssertInvalid(vm, "O", "AAPL", OrderSide.Buy, "-1", "1", "price");
                AssertInvalid(vm, "O", "AAPL", OrderSide.Buy, "10", "1.5", "quantity");
                AssertInvalid(vm, "O", "AAPL", OrderSide.Buy, "10", "0", "quantity");
                AssertInvalid(vm, "O", "AAPL", OrderSide.Buy, "10", "-1", "quantity");
                Assert.AreSame(existing, vm.StagedOrders[0]);

                CultureInfo original = Thread.CurrentThread.CurrentCulture;
                try
                {
                    Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
                    Add(vm, "CULTURE", "aapl", OrderSide.Buy, "1234.50", "1000");
                    Assert.AreEqual(1234.50m, vm.StagedOrders[1].LimitPrice);
                    Assert.AreEqual(1000L, vm.StagedOrders[1].Quantity);
                }
                finally
                {
                    Thread.CurrentThread.CurrentCulture = original;
                }
            }
        }

        [TestMethod]
        public void GivenOrdinalDuplicateOrderIds_WhenAdded_ThenExactDuplicateFailsButCaseDifferenceSucceeds()
        {
            using (var vm = Create(new FakePulseScheduler(), new FakeElapsedSource(), Tick(T)))
            {
                Add(vm, "Alpha", "AAPL", OrderSide.Buy, "10", "1");
                vm.SelectedStagedOrder = vm.StagedOrders[0];
                SetInputs(vm, " Alpha ", "MSFT", OrderSide.Sell, "20", "2");
                vm.AddOrderCommand.Execute(null);
                Assert.AreEqual(1, vm.StagedOrders.Count);
                Assert.AreEqual(" Alpha ", vm.OrderIdText);
                Assert.AreSame(vm.StagedOrders[0], vm.SelectedStagedOrder);
                StringAssert.Contains(vm.ErrorMessage.ToLowerInvariant(), "duplicate");

                Add(vm, "alpha", "MSFT", OrderSide.Sell, "20", "2");
                CollectionAssert.AreEqual(new[] { "Alpha", "alpha" },
                    vm.StagedOrders.Select(order => order.OrderId).ToArray());
            }
        }

        [TestMethod]
        public void GivenPlayingSession_WhenOrdersAreAddedOrRemoved_ThenCurrentReplayTimingAndRowsAreUntouched()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            using (var vm = LoadedPlaying(scheduler, elapsed, Tick(T), Tick(T.AddSeconds(2))))
            {
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                int starts = scheduler.StartCount;
                int stops = scheduler.StopCount;
                DateTimeOffset? time = vm.VirtualTimeUtc;
                MarketTick current = vm.Current;

                SetInputs(vm, "BAD", "AAPL", OrderSide.Buy, "not-a-price", "1");
                vm.AddOrderCommand.Execute(null);
                Assert.AreEqual(0, vm.StagedOrders.Count);
                Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));
                Assert.AreEqual(ReplayState.Playing, vm.State);
                Assert.IsTrue(scheduler.IsRunning);
                Assert.AreEqual(starts, scheduler.StartCount);
                Assert.AreEqual(stops, scheduler.StopCount);
                Assert.AreEqual(1, vm.EmittedTicks.Count);

                Add(vm, "A", "AAPL", OrderSide.Buy, "10", "1");
                Assert.AreEqual(ReplayState.Playing, vm.State);
                Assert.IsTrue(scheduler.IsRunning);
                Assert.AreEqual(starts, scheduler.StartCount);
                Assert.AreEqual(stops, scheduler.StopCount);
                Assert.AreEqual(1, vm.EmittedTicks.Count);
                Assert.AreSame(current, vm.Current);
                Assert.AreEqual(time, vm.VirtualTimeUtc);

                vm.OrderIdText = "keep-id";
                vm.OrderSymbolText = "keep-symbol";
                vm.LimitPriceText = "keep-price";
                vm.QuantityText = "keep-quantity";
                vm.SelectedStagedOrder = vm.StagedOrders[0];
                vm.RemoveOrderCommand.Execute(null);
                Assert.AreEqual(0, vm.StagedOrders.Count);
                Assert.IsNull(vm.SelectedStagedOrder);
                Assert.AreEqual("keep-id", vm.OrderIdText);
                Assert.AreEqual("keep-symbol", vm.OrderSymbolText);
                Assert.AreEqual("keep-price", vm.LimitPriceText);
                Assert.AreEqual("keep-quantity", vm.QuantityText);
                Assert.AreEqual(ReplayState.Playing, vm.State);
                Assert.IsTrue(scheduler.IsRunning);
                Assert.AreEqual(starts, scheduler.StartCount);
                Assert.AreEqual(stops, scheduler.StopCount);
                Assert.AreEqual(1, vm.EmittedTicks.Count);
            }
        }

        [TestMethod]
        public void GivenSeveralStagedOrders_WhenSelectedOrderIsRemoved_ThenExactReferenceAndRemainingOrderArePreserved()
        {
            using (var vm = Create(new FakePulseScheduler(), new FakeElapsedSource(), Tick(T)))
            {
                Add(vm, "A", "AAPL", OrderSide.Buy, "10", "1");
                Add(vm, "B", "MSFT", OrderSide.Sell, "20", "2");
                Add(vm, "C", "2330", OrderSide.Buy, "30", "3");
                StagedLimitOrder selected = vm.StagedOrders[1];
                vm.SelectedStagedOrder = selected;
                Assert.IsTrue(vm.RemoveOrderCommand.CanExecute(null));
                vm.RemoveOrderCommand.Execute(null);
                CollectionAssert.AreEqual(new[] { "A", "C" },
                    vm.StagedOrders.Select(order => order.OrderId).ToArray());
                Assert.IsFalse(vm.StagedOrders.Any(order => ReferenceEquals(order, selected)));
                Assert.IsNull(vm.SelectedStagedOrder);
                Assert.IsFalse(vm.RemoveOrderCommand.CanExecute(null));
                vm.RemoveOrderCommand.Execute(null);
                Assert.AreEqual(2, vm.StagedOrders.Count);
            }
        }

        [TestMethod]
        public void GivenStagedTemplates_WhenLoadedRepeatedly_ThenFreshNormalizedRuntimeOrdersAreCreatedInOrder()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            var runtimeSnapshots = new List<IReadOnlyList<LimitOrder>>();
            using (var vm = CreateWithComposition(scheduler, elapsed,
                new[] { Tick(T, "AAPL", 9m, 2) }, runtimeSnapshots))
            {
                Add(vm, "A", "aapl", OrderSide.Buy, "10.25", "2");
                Add(vm, "B", "msft", OrderSide.Sell, "20.50", "3");
                StagedLimitOrder firstTemplate = vm.StagedOrders[0];
                vm.LoadCommand.Execute(null);

                Assert.AreEqual(1, runtimeSnapshots.Count);
                AssertRuntime(runtimeSnapshots[0][0], "A", "AAPL", OrderSide.Buy, 10.25m, 2);
                AssertRuntime(runtimeSnapshots[0][1], "B", "MSFT", OrderSide.Sell, 20.50m, 3);
                Assert.IsFalse(ReferenceEquals(firstTemplate, runtimeSnapshots[0][0]));
                Assert.AreEqual(2, vm.StagedOrders.Count);
                Assert.AreEqual(ReplayState.Ready, vm.State);
                Assert.IsFalse(scheduler.IsRunning);

                vm.LoadCommand.Execute(null);
                Assert.AreEqual(2, runtimeSnapshots.Count);
                Assert.AreNotSame(runtimeSnapshots[0][0], runtimeSnapshots[1][0]);
                Assert.AreNotSame(runtimeSnapshots[0][1], runtimeSnapshots[1][1]);
                AssertRuntime(runtimeSnapshots[1][0], "A", "AAPL", OrderSide.Buy, 10.25m, 2);
                Assert.AreEqual(2, vm.StagedOrders.Count);
            }
        }

        [TestMethod]
        public void GivenRuntimeOrderFilledAndStagingChanges_WhenReloaded_ThenTemplatesAndNewRuntimeAreIsolated()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            var runtimeSnapshots = new List<IReadOnlyList<LimitOrder>>();
            using (var vm = CreateWithComposition(scheduler, elapsed,
                new[] { Tick(T, "AAPL", 9m, 2) }, runtimeSnapshots))
            {
                Add(vm, "A", "AAPL", OrderSide.Buy, "10", "2");
                StagedLimitOrder template = vm.StagedOrders[0];
                vm.LoadCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                Assert.AreEqual(OrderStatus.Filled, runtimeSnapshots[0][0].Status);
                Assert.AreEqual(2L, runtimeSnapshots[0][0].FilledQuantity);
                Assert.AreEqual("A", template.OrderId);
                Assert.AreEqual(2L, template.Quantity);

                Add(vm, "B", "MSFT", OrderSide.Sell, "20", "1");
                Assert.AreEqual(1, runtimeSnapshots[0].Count,
                    "Staging changes after Load must not mutate the active runtime snapshot.");
                vm.SelectedStagedOrder = template;
                vm.RemoveOrderCommand.Execute(null);
                Assert.AreEqual("A", runtimeSnapshots[0][0].OrderId);

                vm.LoadCommand.Execute(null);
                Assert.AreEqual(2, runtimeSnapshots.Count);
                Assert.AreEqual(1, runtimeSnapshots[1].Count);
                Assert.AreEqual("B", runtimeSnapshots[1][0].OrderId);
                Assert.AreEqual(OrderStatus.Submitted, runtimeSnapshots[1][0].Status);

                vm.SelectedStagedOrder = vm.StagedOrders[0];
                vm.RemoveOrderCommand.Execute(null);
                Add(vm, "A", "AAPL", OrderSide.Buy, "10", "2");
                vm.LoadCommand.Execute(null);
                LimitOrder replayed = runtimeSnapshots[2][0];
                Assert.AreNotSame(runtimeSnapshots[0][0], replayed);
                Assert.AreEqual(OrderStatus.Submitted, replayed.Status);
                Assert.AreEqual(0L, replayed.FilledQuantity);
                Assert.AreEqual(replayed.Quantity, replayed.RemainingQuantity);
                vm.PlayCommand.Execute(null);
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                Assert.AreEqual(OrderStatus.Filled, replayed.Status,
                    "A fresh runtime order must be able to match again after reload.");
            }
        }

        [TestMethod]
        public void GivenLoadedSession_WhenLoadFails_ThenSessionRowsStagingSelectionFieldsAndPlaybackArePreserved()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            int sourceAttempt = 0;
            var runtimeSnapshots = new List<IReadOnlyList<LimitOrder>>();
            using (var vm = new MainViewModel(path =>
            {
                if (++sourceAttempt == 1)
                    return new FakeSource(() => new[] { Tick(T), Tick(T.AddSeconds(2)) });
                throw new IOException("candidate failed");
            }, scheduler, elapsed, CaptureAndCreate(runtimeSnapshots)))
            {
                vm.CsvPath = "fake.csv";
                Add(vm, "A", "AAPL", OrderSide.Buy, "10", "1");
                vm.LoadCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                MarketTick current = vm.Current;
                DateTimeOffset? time = vm.VirtualTimeUtc;
                int starts = scheduler.StartCount;
                vm.SelectedStagedOrder = vm.StagedOrders[0];
                SetInputs(vm, "pending", "pending-symbol", OrderSide.Sell, "pending-price",
                    "pending-quantity");
                elapsed.SetElapsed(TimeSpan.FromHours(1));

                vm.LoadCommand.Execute(null);
                Assert.AreEqual(ReplayState.Playing, vm.State);
                Assert.AreSame(current, vm.Current);
                Assert.AreEqual(time, vm.VirtualTimeUtc);
                Assert.AreEqual(1, vm.EmittedTicks.Count);
                Assert.AreEqual(1, vm.StagedOrders.Count);
                Assert.AreSame(vm.StagedOrders[0], vm.SelectedStagedOrder);
                Assert.AreEqual("pending", vm.OrderIdText);
                Assert.AreEqual("pending-symbol", vm.OrderSymbolText);
                Assert.AreEqual(OrderSide.Sell, vm.SelectedOrderSide);
                Assert.AreEqual("pending-price", vm.LimitPriceText);
                Assert.AreEqual("pending-quantity", vm.QuantityText);
                Assert.IsTrue(scheduler.IsRunning);
                Assert.AreEqual(starts + 1, scheduler.StartCount);
                Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));

                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                Assert.AreEqual(time, vm.VirtualTimeUtc,
                    "Candidate load duration and discarded pre-load pending time must not be replayed.");
                Assert.AreEqual(1, runtimeSnapshots.Count,
                    "A source failure must not partially compose another runtime session.");
            }
        }

        [TestMethod]
        public void GivenPlayingSession_WhenCandidateFactoryFails_ThenNoPartialSessionReplacementOccurs()
        {
            var scheduler = new FakePulseScheduler();
            var elapsed = new FakeElapsedSource();
            var attemptedRuntimeOrders = new List<IReadOnlyList<LimitOrder>>();
            int factoryCalls = 0;
            Func<IMarketDataSource, IReadOnlyList<LimitOrder>, ReplayMatchingSession> factory =
                (source, orders) =>
                {
                    attemptedRuntimeOrders.Add(orders);
                    if (++factoryCalls == 2)
                        throw new InvalidOperationException("factory failed");
                    return new ReplayMatchingSessionFactory(source).Create(orders);
                };
            using (var vm = new MainViewModel(path => new FakeSource(() =>
                new[] { Tick(T), Tick(T.AddSeconds(2)) }), scheduler, elapsed, factory))
            {
                vm.CsvPath = "fake.csv";
                Add(vm, "A", "AAPL", OrderSide.Buy, "10", "1");
                vm.LoadCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                elapsed.SetElapsed(TimeSpan.Zero);
                scheduler.RaisePulse();
                MarketTick current = vm.Current;
                DateTimeOffset? time = vm.VirtualTimeUtc;
                int starts = scheduler.StartCount;

                vm.LoadCommand.Execute(null);
                Assert.AreEqual(2, attemptedRuntimeOrders.Count);
                Assert.AreNotSame(attemptedRuntimeOrders[0][0], attemptedRuntimeOrders[1][0]);
                Assert.AreEqual(OrderStatus.Submitted, attemptedRuntimeOrders[1][0].Status);
                Assert.AreEqual(ReplayState.Playing, vm.State);
                Assert.AreSame(current, vm.Current);
                Assert.AreEqual(time, vm.VirtualTimeUtc);
                Assert.AreEqual(1, vm.EmittedTicks.Count);
                Assert.AreEqual(1, vm.StagedOrders.Count);
                Assert.IsTrue(scheduler.IsRunning);
                Assert.AreEqual(starts + 1, scheduler.StartCount);
                StringAssert.Contains(vm.ErrorMessage, "factory failed");
            }
        }

        [TestMethod]
        public void GivenProductionConstructorRealCsvAndStagedOrder_WhenPlayedAndReloaded_ThenRealCompositionRemainsUsable()
        {
            WithCsv("TimestampUtc,Symbol,Price,Volume\n"
                + "2026-09-14T01:30:00.0000000+00:00,AAPL,9,2\n", path =>
            {
                using (var vm = new MainViewModel())
                {
                    vm.CsvPath = path;
                    Add(vm, "REAL", " aapl ", OrderSide.Buy, "10", "2");
                    StagedLimitOrder template = vm.StagedOrders[0];
                    vm.LoadCommand.Execute(null);
                    Assert.AreEqual(ReplayState.Ready, vm.State);
                    vm.PlayCommand.Execute(null);
                    vm.AdvanceCommand.Execute(null);
                    Assert.AreEqual(ReplayState.Completed, vm.State);
                    Assert.AreEqual(1, vm.EmittedTicks.Count);
                    Assert.AreEqual("REAL", template.OrderId);
                    Assert.AreEqual("AAPL", template.Symbol);

                    vm.LoadCommand.Execute(null);
                    Assert.AreEqual(ReplayState.Ready, vm.State);
                    Assert.AreEqual(0, vm.EmittedTicks.Count);
                    Assert.AreEqual(1, vm.StagedOrders.Count);
                    vm.PlayCommand.Execute(null);
                    vm.AdvanceCommand.Execute(null);
                    Assert.AreEqual(ReplayState.Completed, vm.State);
                    Assert.AreEqual(1, vm.EmittedTicks.Count);
                }

                var scheduler = new FakePulseScheduler();
                var elapsed = new FakeElapsedSource();
                var runtimeSnapshots = new List<IReadOnlyList<LimitOrder>>();
                using (var vm = new MainViewModel(value => new CsvMarketDataSource(value),
                    scheduler, elapsed, CaptureAndCreate(runtimeSnapshots)))
                {
                    vm.CsvPath = path;
                    Add(vm, "CAPTURED", "AAPL", OrderSide.Buy, "10", "2");
                    vm.LoadCommand.Execute(null);
                    vm.PlayCommand.Execute(null);
                    elapsed.SetElapsed(TimeSpan.Zero);
                    scheduler.RaisePulse();
                    Assert.AreEqual(1, runtimeSnapshots.Count);
                    Assert.AreEqual(OrderStatus.Filled, runtimeSnapshots[0][0].Status,
                        "The real CSV tick must be matched by the real factory/session path.");
                    Assert.AreEqual(2L, runtimeSnapshots[0][0].FilledQuantity);
                    Assert.AreEqual("CAPTURED", vm.StagedOrders[0].OrderId);
                    Assert.AreEqual(2L, vm.StagedOrders[0].Quantity);
                }
            });
        }

        [TestMethod]
        public void GivenDisposedViewModel_WhenNewOrderCommandsAreInvoked_ThenStagingCannotChange()
        {
            var vm = Create(new FakePulseScheduler(), new FakeElapsedSource(), Tick(T));
            Add(vm, "A", "AAPL", OrderSide.Buy, "10", "1");
            vm.SelectedStagedOrder = vm.StagedOrders[0];
            vm.Dispose();
            Assert.IsFalse(vm.AddOrderCommand.CanExecute(null));
            Assert.IsFalse(vm.RemoveOrderCommand.CanExecute(null));
            SetInputs(vm, "B", "MSFT", OrderSide.Sell, "20", "2");
            vm.AddOrderCommand.Execute(null);
            vm.RemoveOrderCommand.Execute(null);
            Assert.AreEqual(1, vm.StagedOrders.Count);
            Assert.AreEqual("A", vm.StagedOrders[0].OrderId);
        }


        private static string GetOrderBindingPath(FrameworkElement element)
        {
            TextBox textBox = element as TextBox;
            if (textBox != null)
            {
                Binding binding = BindingOperations.GetBinding(textBox, TextBox.TextProperty);
                return binding == null || binding.Path == null ? null : binding.Path.Path;
            }

            ComboBox combo = element as ComboBox;
            if (combo != null)
            {
                Binding binding = BindingOperations.GetBinding(combo,
                    ComboBox.SelectedItemProperty);
                return binding == null || binding.Path == null ? null : binding.Path.Path;
            }

            return null;
        }

        private static bool HasOrderBinding(FrameworkElement element)
        {
            TextBox textBox = element as TextBox;
            if (textBox != null)
            {
                Binding binding = BindingOperations.GetBinding(textBox, TextBox.TextProperty);
                return binding != null && binding.Path != null &&
                    new[] { "OrderIdText", "OrderSymbolText", "LimitPriceText", "QuantityText" }
                    .Contains(binding.Path.Path);
            }
            ComboBox combo = element as ComboBox;
            if (combo != null)
            {
                Binding binding = BindingOperations.GetBinding(combo,
                    ComboBox.SelectedItemProperty);
                return binding != null && binding.Path != null &&
                    binding.Path.Path == "SelectedOrderSide";
            }
            return false;
        }

        private static void AssertInvalid(MainViewModel vm, string id, string symbol,
            OrderSide side, string price, string quantity, string diagnostic)
        {
            int count = vm.StagedOrders.Count;
            StagedLimitOrder selection = vm.SelectedStagedOrder;
            SetInputs(vm, id, symbol, side, price, quantity);
            vm.AddOrderCommand.Execute(null);
            Assert.AreEqual(count, vm.StagedOrders.Count);
            Assert.AreEqual(id, vm.OrderIdText);
            Assert.AreEqual(symbol, vm.OrderSymbolText);
            Assert.AreEqual(side, vm.SelectedOrderSide);
            Assert.AreEqual(price, vm.LimitPriceText);
            Assert.AreEqual(quantity, vm.QuantityText);
            Assert.AreSame(selection, vm.SelectedStagedOrder);
            Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));
            StringAssert.Contains(vm.ErrorMessage.ToLowerInvariant(), diagnostic);
        }

        private static void AssertRuntime(LimitOrder order, string id, string symbol,
            OrderSide side, decimal price, long quantity)
        {
            Assert.AreEqual(id, order.OrderId);
            Assert.AreEqual(symbol, order.Symbol);
            Assert.AreEqual(side, order.Side);
            Assert.AreEqual(price, order.LimitPrice);
            Assert.AreEqual(quantity, order.Quantity);
            Assert.AreEqual(OrderStatus.Submitted, order.Status);
            Assert.AreEqual(0L, order.FilledQuantity);
            Assert.AreEqual(quantity, order.RemainingQuantity);
        }

        private static void Add(MainViewModel vm, string id = "O-1", string symbol = "AAPL",
            OrderSide side = OrderSide.Buy, string price = "10", string quantity = "1")
        {
            SetInputs(vm, id, symbol, side, price, quantity);
            vm.AddOrderCommand.Execute(null);
            Assert.AreEqual(string.Empty, vm.ErrorMessage);
        }

        private static void SetInputs(MainViewModel vm, string id, string symbol,
            OrderSide side, string price, string quantity)
        {
            vm.OrderIdText = id;
            vm.OrderSymbolText = symbol;
            vm.SelectedOrderSide = side;
            vm.LimitPriceText = price;
            vm.QuantityText = quantity;
        }

        private static MainViewModel Create(FakePulseScheduler scheduler,
            FakeElapsedSource elapsed, params MarketTick[] ticks)
        {
            return new MainViewModel(path => new FakeSource(() => ticks), scheduler, elapsed)
            {
                CsvPath = "fake.csv"
            };
        }

        private static MainViewModel CreateWithComposition(FakePulseScheduler scheduler,
            FakeElapsedSource elapsed, IReadOnlyList<MarketTick> ticks,
            List<IReadOnlyList<LimitOrder>> runtimeSnapshots)
        {
            return new MainViewModel(path => new FakeSource(() => ticks), scheduler, elapsed,
                CaptureAndCreate(runtimeSnapshots)) { CsvPath = "fake.csv" };
        }

        private static Func<IMarketDataSource, IReadOnlyList<LimitOrder>, ReplayMatchingSession>
            CaptureAndCreate(List<IReadOnlyList<LimitOrder>> runtimeSnapshots)
        {
            return (source, orders) =>
            {
                runtimeSnapshots.Add(orders);
                return new ReplayMatchingSessionFactory(source).Create(orders);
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

        private static MarketTick Tick(DateTimeOffset timestamp, string symbol = "AAPL",
            decimal price = 10m, long volume = 1)
        {
            return new MarketTick(symbol, timestamp, price, volume);
        }

        private static void WithCsv(string content, Action<string> check)
        {
            string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "OrderStagingCsv-" + Guid.NewGuid().ToString("N"));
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

        private static IEnumerable<T> Descendants<T>(DependencyObject root)
            where T : DependencyObject
        {
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, index);
                T match = child as T;
                if (match != null) yield return match;
                foreach (T descendant in Descendants<T>(child)) yield return descendant;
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
                Assert.Fail("The WPF staging layout test did not finish within 15 seconds.");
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
            internal int StopCount { get; private set; }
            public void Start() { if (!IsRunning) { IsRunning = true; StartCount++; } }
            public void Stop() { if (IsRunning) { IsRunning = false; StopCount++; } }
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
