using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Orders;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Infrastructure.MarketData;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class ReplayMatchingSessionFactoryTests
    {
        private static readonly DateTimeOffset T =
            new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero);
        private const string Header = "TimestampUtc,Symbol,Price,Volume";
        private const string FirstRow = "2026-09-14T01:30:00.0000000+00:00,AAPL,10.25,2";
        private const string SecondRow = "2026-09-14T01:30:01.0000000+00:00,AAPL,10.50,3";

        [TestMethod]
        public void GivenSource_WhenFactoryConstructed_ThenNoLoadOccursAndNullIsNamed()
        {
            var source = new FakeSource(() => new[] { Tick(T) });
            var factory = new ReplayMatchingSessionFactory(source);
            Assert.IsNotNull(factory);
            Assert.AreEqual(0, source.LoadCalls);
            Assert.AreEqual("marketDataSource", Capture<ArgumentNullException>(
                () => new ReplayMatchingSessionFactory(null)).ParamName);
        }

        [TestMethod]
        public void GivenFreshSourceSnapshots_WhenCreatedTwice_ThenOneLoadPerCreateAndSessionsAreIndependent()
        {
            MarketTick first = Tick(T);
            MarketTick second = Tick(T.AddTicks(1), symbol: "2330");
            int next = 0;
            var source = new FakeSource(() => ++next == 1
                ? (IReadOnlyList<MarketTick>)new[] { first }
                : new[] { first, second });
            var factory = new ReplayMatchingSessionFactory(source);
            var firstSession = factory.Create(new LimitOrder[0]);
            Assert.AreEqual(1, source.LoadCalls);
            Assert.AreEqual(ReplayState.Ready, firstSession.State);
            Assert.AreEqual(1, firstSession.TotalCount);
            Assert.AreEqual(0, firstSession.EmittedCount);
            Assert.IsNull(firstSession.Current);
            var secondSession = factory.Create(new LimitOrder[0]);
            Assert.AreEqual(2, source.LoadCalls);
            Assert.AreNotSame(firstSession, secondSession);
            Assert.AreEqual(2, secondSession.TotalCount);
            firstSession.Play();
            secondSession.Play();
            Assert.AreSame(first, firstSession.Advance(TimeSpan.Zero).MarketTicks[0]);
            Assert.AreSame(first, secondSession.Advance(TimeSpan.Zero).MarketTicks[0]);
            Assert.AreSame(second, secondSession.Advance(TimeSpan.FromTicks(1)).MarketTicks[0]);
            Assert.AreEqual(ReplayState.Completed, firstSession.State);
            Assert.AreEqual(ReplayState.Completed, secondSession.State);
        }

        [TestMethod]
        public void GivenValidOrders_WhenCreated_ThenNoAutoPlayOrMutationAndOriginalOrderIsFilledLater()
        {
            var tick = Tick(T, volume: 2);
            var order = Order("one", quantity: 2);
            var source = new FakeSource(() => new[] { tick });
            var session = new ReplayMatchingSessionFactory(source).Create(new[] { order });
            Assert.AreEqual(ReplayState.Ready, session.State);
            Assert.AreEqual(0, session.EmittedCount);
            Assert.IsNull(session.Current);
            Assert.AreEqual(0L, order.FilledQuantity);
            Assert.AreEqual(OrderStatus.Submitted, order.Status);
            session.Play();
            ReplayMatchBatch batch = session.Advance(TimeSpan.Zero);
            Assert.AreSame(tick, batch.MarketTicks[0]);
            Assert.AreEqual(1, batch.Executions.Count);
            Assert.AreEqual("one", batch.Executions[0].OrderId);
            Assert.AreEqual("AAPL", batch.Executions[0].Symbol);
            Assert.AreEqual(10m, batch.Executions[0].ExecutionPrice);
            Assert.AreEqual(2L, batch.Executions[0].ExecutedQuantity);
            Assert.AreEqual(T, batch.Executions[0].TimestampUtc);
            Assert.AreEqual(OrderStatus.Filled, order.Status);
            Assert.AreEqual(2L, order.FilledQuantity);
        }

        [TestMethod]
        public void GivenInvalidSourceSnapshots_WhenCreated_ThenExistingTicksExceptionsRemainAndOrdersStayUntouched()
        {
            var order = Order("one");
            IReadOnlyList<MarketTick>[] snapshots =
            {
                null,
                new MarketTick[] { Tick(T), null },
                new[] { Tick(T.AddTicks(1)), Tick(T) }
            };
            foreach (IReadOnlyList<MarketTick> snapshot in snapshots)
            {
                var source = new FakeSource(() => snapshot);
                Exception failure = snapshot == null
                    ? (Exception)Capture<ArgumentNullException>(() =>
                        new ReplayMatchingSessionFactory(source).Create(new[] { order }))
                    : Capture<ArgumentException>(() =>
                        new ReplayMatchingSessionFactory(source).Create(new[] { order }));
                Assert.AreEqual("ticks", ((ArgumentException)failure).ParamName);
                Assert.AreEqual(1, source.LoadCalls);
                Assert.AreEqual(0L, order.FilledQuantity);
                Assert.AreEqual(OrderStatus.Submitted, order.Status);
            }
        }

        [TestMethod]
        public void GivenInvalidOrders_WhenCreated_ThenExistingOrdersExceptionsRemainWithoutMutation()
        {
            var first = Order("dup");
            var duplicate = Order("dup");
            var factory = new ReplayMatchingSessionFactory(new FakeSource(() =>
                new[] { Tick(T) }));
            Assert.AreEqual("orders", Capture<ArgumentNullException>(
                () => factory.Create(null)).ParamName);
            Assert.AreEqual("orders", Capture<ArgumentException>(
                () => factory.Create(new LimitOrder[] { first, null })).ParamName);
            Assert.AreEqual("orders", Capture<ArgumentException>(
                () => factory.Create(new[] { first, duplicate })).ParamName);
            Assert.AreEqual(0L, first.FilledQuantity);
            Assert.AreEqual(0L, duplicate.FilledQuantity);
            Assert.AreEqual(OrderStatus.Submitted, first.Status);
        }

        [TestMethod]
        public void GivenSourceFailure_WhenCreated_ThenExactExceptionPropagatesAndLaterCreateReloads()
        {
            var expected = new IOException("test source failure");
            var order = Order("one");
            int next = 0;
            var source = new FakeSource(() =>
            {
                if (++next == 1) throw expected;
                return new[] { Tick(T) };
            });
            var factory = new ReplayMatchingSessionFactory(source);
            Assert.AreSame(expected, Capture<IOException>(() => factory.Create(new[] { order })));
            Assert.AreEqual(0L, order.FilledQuantity);
            Assert.AreEqual(OrderStatus.Submitted, order.Status);
            var session = factory.Create(new[] { order });
            Assert.AreEqual(2, source.LoadCalls);
            Assert.AreEqual(1, session.TotalCount);
        }

        [TestMethod]
        public void GivenDifferentSourceFailures_WhenCreated_ThenSpecificExceptionsAreNeverWrapped()
        {
            Exception[] failures =
            {
                new FileNotFoundException("missing test input"),
                new UnauthorizedAccessException("denied test input"),
                new IOException("unavailable test input"),
                new ApplicationException("custom source failure")
            };
            var order = Order("one");
            foreach (Exception expected in failures)
            {
                var source = new FakeSource(() => { throw expected; });
                var factory = new ReplayMatchingSessionFactory(source);
                Exception failure = null;
                try { factory.Create(new[] { order }); }
                catch (Exception actual)
                {
                    failure = actual;
                }
                Assert.AreSame(expected, failure);
                Assert.AreEqual(1, source.LoadCalls);
                Assert.AreEqual(0L, order.FilledQuantity);
            }
        }

        [TestMethod]
        public void GivenSourceCollectionChangesAfterCreate_WhenReplayed_ThenDefensiveTickSnapshotIsRetained()
        {
            var first = Tick(T);
            var second = Tick(T.AddTicks(1));
            var sourceTicks = new List<MarketTick> { first, second };
            var session = new ReplayMatchingSessionFactory(new FakeSource(() => sourceTicks))
                .Create(new LimitOrder[0]);
            sourceTicks[0] = Tick(T);
            sourceTicks.Add(Tick(T.AddTicks(2)));
            sourceTicks.RemoveAt(1);
            sourceTicks.Clear();
            session.Play();
            Assert.AreSame(first, session.Advance(TimeSpan.Zero).MarketTicks[0]);
            Assert.AreSame(second, session.Advance(TimeSpan.FromTicks(1)).MarketTicks[0]);
            Assert.AreEqual(2, session.EmittedCount);
            Assert.AreEqual(ReplayState.Completed, session.State);
        }

        [TestMethod]
        public void GivenOrdersCollectionChangesAfterCreate_WhenMatched_ThenOriginalReferencesAndPriorityRemain()
        {
            var first = Order("first", quantity: 1);
            var second = Order("second", quantity: 1);
            var replacement = Order("replacement", quantity: 1);
            var orders = new List<LimitOrder> { first, second };
            var session = new ReplayMatchingSessionFactory(new FakeSource(() =>
                new[] { Tick(T, volume: 2) })).Create(orders);
            orders[0] = replacement;
            orders.RemoveAt(1);
            orders.Add(replacement);
            orders.Clear();
            session.Play();
            ReplayMatchBatch batch = session.Advance(TimeSpan.Zero);
            Assert.AreEqual(2, batch.Executions.Count);
            Assert.AreEqual("first", batch.Executions[0].OrderId);
            Assert.AreEqual("second", batch.Executions[1].OrderId);
            Assert.AreEqual(OrderStatus.Filled, first.Status);
            Assert.AreEqual(OrderStatus.Filled, second.Status);
            Assert.AreEqual(OrderStatus.Submitted, replacement.Status);
        }

        [TestMethod]
        public void GivenNewOrSharedOrders_WhenSessionsCreated_ThenNoAggregateCloneOrResetOccurs()
        {
            var first = Order("one", quantity: 2);
            var second = Order("one", quantity: 2);
            var factory = new ReplayMatchingSessionFactory(new FakeSource(() =>
                new[] { Tick(T, volume: 1) }));
            var firstSession = factory.Create(new[] { first });
            var secondSession = factory.Create(new[] { second });
            firstSession.Play();
            secondSession.Play();
            firstSession.Advance(TimeSpan.Zero);
            Assert.AreEqual(1L, first.FilledQuantity);
            Assert.AreEqual(0L, second.FilledQuantity);
            secondSession.Advance(TimeSpan.Zero);
            Assert.AreEqual(1L, second.FilledQuantity);
            var sharedSession = factory.Create(new[] { first });
            Assert.AreEqual(1L, first.FilledQuantity);
            sharedSession.Play();
            sharedSession.Advance(TimeSpan.Zero);
            Assert.AreEqual(2L, first.FilledQuantity);
            Assert.AreEqual(OrderStatus.Filled, first.Status);
        }

        [TestMethod]
        public void GivenHeaderOnlyCsv_WhenFactoryCreates_ThenEmptySessionUsesExistingLifecycle()
        {
            WithCsv(Header + "\n", path =>
            {
                var session = new ReplayMatchingSessionFactory(
                    new CsvMarketDataSource(path)).Create(new LimitOrder[0]);
                Assert.AreEqual(0, session.TotalCount);
                Assert.AreEqual(ReplayState.Ready, session.State);
                Assert.IsNull(session.VirtualTimeUtc);
                session.Play();
                Assert.AreEqual(ReplayState.Completed, session.State);
                Assert.AreEqual(0, session.Advance(TimeSpan.Zero).MarketTicks.Count);
            });
        }

        [TestMethod]
        public void GivenCsvMissingOrMalformed_WhenFactoryCreates_ThenOriginalFileAndFormatErrorsPropagate()
        {
            WithCsv(Header + "\ninvalid,AAPL,10,1\n", path =>
            {
                var order = Order("one");
                var factory = new ReplayMatchingSessionFactory(new CsvMarketDataSource(path));
                var failure = Capture<CsvMarketDataFormatException>(() =>
                    factory.Create(new[] { order }));
                Assert.AreEqual(2, failure.LineNumber);
                Assert.AreEqual("TimestampUtc", failure.FieldName);
                Assert.AreEqual(0L, order.FilledQuantity);
                File.Delete(path);
                Capture<FileNotFoundException>(() => factory.Create(new[] { order }));
                Assert.AreEqual(0L, order.FilledQuantity);
            });
        }

        [TestMethod]
        public void GivenCsvMarketTickValidationFailure_WhenCreated_ThenLineFieldAndInnerExceptionRemain()
        {
            WithCsv(Header + "\n2026-09-14T01:30:00.0000000+00:00,AAPL,0,1\n", path =>
            {
                var factory = new ReplayMatchingSessionFactory(new CsvMarketDataSource(path));
                var failure = Capture<CsvMarketDataFormatException>(() =>
                    factory.Create(new LimitOrder[0]));
                Assert.AreEqual(2, failure.LineNumber);
                Assert.AreEqual("Price", failure.FieldName);
                Assert.IsInstanceOfType(failure.InnerException,
                    typeof(ArgumentOutOfRangeException));
                Assert.AreEqual("price",
                    ((ArgumentOutOfRangeException)failure.InnerException).ParamName);
            });
        }

        [TestMethod]
        public void GivenCsvChangesBetweenCreates_WhenFactoryCreatesAgain_ThenFileIsReread()
        {
            WithCsv(Header + "\n" + FirstRow + "\n", path =>
            {
                var factory = new ReplayMatchingSessionFactory(new CsvMarketDataSource(path));
                var first = factory.Create(new LimitOrder[0]);
                Assert.AreEqual(1, first.TotalCount);
                File.WriteAllText(path, Header + "\n" + FirstRow + "\n" + SecondRow + "\n",
                    new UTF8Encoding(false, true));
                var second = factory.Create(new LimitOrder[0]);
                Assert.AreEqual(2, second.TotalCount);
                Assert.AreNotSame(first, second);
                Assert.AreEqual(1, first.TotalCount);
            });
        }

        [TestMethod]
        public void GivenRealCsvIntegration_WhenPlayedAndAdvanced_ThenSourceOrderPartialFinalAndReadOnlyBatchesHold()
        {
            WithCsv(Header + "\n" + FirstRow + "\n" + SecondRow + "\n", path =>
            {
                var order = new LimitOrder("one", "AAPL", OrderSide.Buy, 11m, 5);
                var factory = new ReplayMatchingSessionFactory(new CsvMarketDataSource(path));
                var session = factory.Create(new[] { order });
                Assert.AreEqual(2, session.TotalCount);
                Assert.AreEqual(ReplayState.Ready, session.State);
                Assert.AreEqual(0L, order.FilledQuantity);
                session.Play();
                ReplayMatchBatch first = session.Advance(TimeSpan.Zero);
                Assert.AreEqual(1, first.MarketTicks.Count);
                Assert.AreEqual(10.25m, first.MarketTicks[0].Price);
                Assert.AreEqual(2L, first.MarketTicks[0].Volume);
                Assert.AreEqual(1, first.Executions.Count);
                Assert.AreEqual(10.25m, first.Executions[0].ExecutionPrice);
                Assert.AreEqual(2L, first.Executions[0].ExecutedQuantity);
                Assert.AreEqual(T, first.Executions[0].TimestampUtc);
                Assert.AreEqual(OrderStatus.PartiallyFilled, order.Status);
                Assert.AreEqual(2L, order.FilledQuantity);
                Assert.AreEqual(3L, order.RemainingQuantity);
                ReplayMatchBatch second = session.Advance(TimeSpan.FromSeconds(1));
                Assert.AreEqual(1, second.MarketTicks.Count);
                Assert.AreEqual(10.50m, second.MarketTicks[0].Price);
                Assert.AreEqual(3L, second.MarketTicks[0].Volume);
                Assert.AreEqual(1, second.Executions.Count);
                Assert.AreEqual("one", second.Executions[0].OrderId);
                Assert.AreEqual("AAPL", second.Executions[0].Symbol);
                Assert.AreEqual(10.50m, second.Executions[0].ExecutionPrice);
                Assert.AreEqual(3L, second.Executions[0].ExecutedQuantity);
                Assert.AreEqual(T.AddSeconds(1), second.Executions[0].TimestampUtc);
                Assert.AreEqual(OrderStatus.Filled, order.Status);
                Assert.AreEqual(5L, order.FilledQuantity);
                Assert.AreEqual(0L, order.RemainingQuantity);
                Assert.AreEqual(ReplayState.Completed, session.State);
                Assert.AreEqual(2, session.EmittedCount);
                Assert.AreEqual(0, session.RemainingCount);
                Assert.AreSame(second.MarketTicks[0], session.Current);
                Assert.AreEqual(T.AddSeconds(1), session.VirtualTimeUtc);
                AssertReadOnly(first.MarketTicks);
                AssertReadOnly(first.Executions);
                AssertReadOnly(second.MarketTicks);
                AssertReadOnly(second.Executions);
                Assert.AreEqual(10.25m, first.Executions[0].ExecutionPrice);
            });
        }

        [TestMethod]
        public void GivenBuyTen_WhenFourFillThenSixAreCancelled_ThenLaterCrossingTickDoesNotFill()
        {
            const string firstTick =
                "2026-09-14T01:30:00.0000000+00:00,AAPL,100,4";
            const string secondTick =
                "2026-09-14T01:30:01.0000000+00:00,AAPL,99,6";

            WithCsv(Header + "\n" + firstTick + "\n" + secondTick + "\n", path =>
            {
                var order = new LimitOrder("TP-1", "AAPL", OrderSide.Buy, 100m, 10L);
                var factory = new ReplayMatchingSessionFactory(new CsvMarketDataSource(path));
                var session = factory.Create(new[] { order });

                session.Play();
                ReplayMatchBatch first = session.Advance(TimeSpan.Zero);

                Assert.AreEqual(1, first.MarketTicks.Count);
                Assert.AreEqual(100m, first.MarketTicks[0].Price);
                Assert.AreEqual(4L, first.MarketTicks[0].Volume);
                Assert.AreEqual(1, first.Executions.Count);
                Assert.AreEqual("TP-1", first.Executions[0].OrderId);
                Assert.AreEqual(100m, first.Executions[0].ExecutionPrice);
                Assert.AreEqual(4L, first.Executions[0].ExecutedQuantity);
                Assert.AreEqual(OrderStatus.PartiallyFilled, order.Status);
                Assert.AreEqual(10L, order.Quantity);
                Assert.AreEqual(4L, order.FilledQuantity);
                Assert.AreEqual(6L, order.RemainingQuantity);

                session.CancelOrder("TP-1");

                Assert.AreEqual(OrderStatus.Cancelled, order.Status);
                Assert.AreEqual(10L, order.Quantity);
                Assert.AreEqual(4L, order.FilledQuantity);
                Assert.AreEqual(6L, order.RemainingQuantity);

                ReplayMatchBatch second = session.Advance(TimeSpan.FromSeconds(1));

                Assert.AreEqual(1, second.MarketTicks.Count);
                Assert.AreEqual(99m, second.MarketTicks[0].Price);
                Assert.AreEqual(6L, second.MarketTicks[0].Volume);
                Assert.AreEqual(0, second.Executions.Count,
                    "A cancelled order must not consume later matching liquidity.");
                Assert.AreEqual(OrderStatus.Cancelled, order.Status);
                Assert.AreEqual(10L, order.Quantity);
                Assert.AreEqual(4L, order.FilledQuantity);
                Assert.AreEqual(6L, order.Quantity - order.FilledQuantity);
                Assert.AreEqual(6L, order.RemainingQuantity);
                long effectiveRemainingQuantity = order.Status == OrderStatus.Cancelled
                    ? 0L
                    : order.RemainingQuantity;
                Assert.AreEqual(0L, effectiveRemainingQuantity);
            });
        }

        [TestMethod]
        public void GivenFactoryType_WhenInspected_ThenOnlySpecifiedPublicSurfaceExists()
        {
            Type type = typeof(ReplayMatchingSessionFactory);
            Assert.IsTrue(type.IsSealed);
            ConstructorInfo[] constructors = type.GetConstructors();
            Assert.AreEqual(1, constructors.Length);
            Assert.AreEqual(typeof(IMarketDataSource),
                constructors[0].GetParameters()[0].ParameterType);
            MethodInfo[] methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.DeclaredOnly);
            Assert.AreEqual(1, methods.Length);
            Assert.AreEqual("Create", methods[0].Name);
            Assert.AreEqual(typeof(ReplayMatchingSession), methods[0].ReturnType);
            Assert.AreEqual(typeof(IReadOnlyList<LimitOrder>),
                methods[0].GetParameters()[0].ParameterType);
        }

        private static MarketTick Tick(DateTimeOffset timestamp, string symbol = "AAPL",
            long volume = 1)
        {
            return new MarketTick(symbol, timestamp, 10m, volume);
        }

        private static LimitOrder Order(string id, long quantity = 2)
        {
            return new LimitOrder(id, "AAPL", OrderSide.Buy, 11m, quantity);
        }

        private static TException Capture<TException>(Action action) where TException : Exception
        {
            try { action(); }
            catch (TException failure)
            {
                if (failure.GetType() != typeof(TException))
                    Assert.Fail("Expected exact exception type " + typeof(TException).Name);
                return failure;
            }
            Assert.Fail("Expected " + typeof(TException).Name);
            return null;
        }

        private static void AssertReadOnly<T>(IReadOnlyList<T> snapshot)
        {
            var list = snapshot as IList<T>;
            Assert.IsNotNull(list);
            Assert.IsTrue(list.IsReadOnly);
            Capture<NotSupportedException>(() => list.Add(default(T)));
            Capture<NotSupportedException>(() => list.RemoveAt(0));
            Capture<NotSupportedException>(() => list.Clear());
        }

        private static void WithCsv(string content, Action<string> check)
        {
            string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "FactoryCsv-" + Guid.NewGuid().ToString("N"));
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
            internal int LoadCalls { get; private set; }

            internal FakeSource(Func<IReadOnlyList<MarketTick>> load)
            {
                this.load = load;
            }

            public IReadOnlyList<MarketTick> Load()
            {
                LoadCalls++;
                return load();
            }
        }
    }
}
