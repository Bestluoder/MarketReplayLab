using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Matching;
using MarketReplayLab.Core.Orders;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Infrastructure.MarketData;
using MarketReplayLab.Wpf.Commands;
using MarketReplayLab.Wpf.Timing;

namespace MarketReplayLab.Wpf.ViewModels
{
    public sealed class MainViewModel : INotifyPropertyChanged, IDisposable
    {
        private static readonly TimeSpan AutomaticPulseInterval = TimeSpan.FromMilliseconds(100);
        private readonly Func<string, IMarketDataSource> marketDataSourceFactory;
        private readonly Func<IMarketDataSource, IReadOnlyList<LimitOrder>, ReplayMatchingSession>
            sessionFactory;
        private readonly IReplayPulseScheduler pulseScheduler;
        private readonly IMonotonicElapsedSource elapsedSource;
        private readonly ObservableCollection<MarketTick> emittedTicks;
        private readonly ObservableCollection<ActiveOrderRow> activeOrders;
        private readonly ObservableCollection<OrderExecution> executions;
        private readonly RelayCommand loadCommand;
        private readonly RelayCommand playCommand;
        private readonly RelayCommand pauseCommand;
        private readonly RelayCommand stepCommand;
        private readonly RelayCommand advanceCommand;
        private readonly RelayCommand applySpeedCommand;
        private readonly RelayCommand addOrderCommand;
        private readonly RelayCommand removeOrderCommand;
        private readonly RelayCommand cancelOrderCommand;
        private readonly ObservableCollection<StagedLimitOrder> stagedOrders;
        private readonly IReadOnlyList<OrderSide> orderSides;
        private IReadOnlyList<LimitOrder> activeRuntimeOrders;
        private ReplayMatchingSession session;
        private string csvPath = string.Empty;
        private string elapsedText = "00:00:01";
        private string speedMultiplierText = "1";
        private string errorMessage = string.Empty;
        private string orderIdText = string.Empty;
        private string orderSymbolText = string.Empty;
        private string limitPriceText = string.Empty;
        private string quantityText = string.Empty;
        private OrderSide selectedOrderSide = OrderSide.Buy;
        private StagedLimitOrder selectedStagedOrder;
        private ActiveOrderRow selectedActiveOrder;
        private bool disposed;

        public MainViewModel()
            : this(path => new CsvMarketDataSource(path),
                new DispatcherTimerPulseScheduler(AutomaticPulseInterval),
                new StopwatchElapsedSource())
        {
        }

        public MainViewModel(Func<string, IMarketDataSource> marketDataSourceFactory)
            : this(marketDataSourceFactory,
                new DispatcherTimerPulseScheduler(AutomaticPulseInterval),
                new StopwatchElapsedSource())
        {
        }

        internal MainViewModel(Func<string, IMarketDataSource> marketDataSourceFactory,
            IReplayPulseScheduler pulseScheduler,
            IMonotonicElapsedSource elapsedSource)
            : this(marketDataSourceFactory, pulseScheduler, elapsedSource,
                (source, orders) => new ReplayMatchingSessionFactory(source).Create(orders))
        {
        }

        internal MainViewModel(Func<string, IMarketDataSource> marketDataSourceFactory,
            IReplayPulseScheduler pulseScheduler,
            IMonotonicElapsedSource elapsedSource,
            Func<IMarketDataSource, IReadOnlyList<LimitOrder>, ReplayMatchingSession> sessionFactory)
        {
            if (marketDataSourceFactory == null)
                throw new ArgumentNullException(nameof(marketDataSourceFactory));
            if (pulseScheduler == null)
                throw new ArgumentNullException(nameof(pulseScheduler));
            if (elapsedSource == null)
                throw new ArgumentNullException(nameof(elapsedSource));
            if (sessionFactory == null)
                throw new ArgumentNullException(nameof(sessionFactory));

            this.marketDataSourceFactory = marketDataSourceFactory;
            this.pulseScheduler = pulseScheduler;
            this.elapsedSource = elapsedSource;
            this.sessionFactory = sessionFactory;
            this.pulseScheduler.Pulse += OnAutomaticPulse;
            emittedTicks = new ObservableCollection<MarketTick>();
            EmittedTicks = new ReadOnlyObservableCollection<MarketTick>(emittedTicks);
            activeOrders = new ObservableCollection<ActiveOrderRow>();
            ActiveOrders = new ReadOnlyObservableCollection<ActiveOrderRow>(activeOrders);
            executions = new ObservableCollection<OrderExecution>();
            Executions = new ReadOnlyObservableCollection<OrderExecution>(executions);
            activeRuntimeOrders = Array.AsReadOnly(new LimitOrder[0]);
            stagedOrders = new ObservableCollection<StagedLimitOrder>();
            StagedOrders = new ReadOnlyObservableCollection<StagedLimitOrder>(stagedOrders);
            orderSides = Array.AsReadOnly(new[] { OrderSide.Buy, OrderSide.Sell });
            loadCommand = new RelayCommand(Load, () => true);
            playCommand = new RelayCommand(Play,
                () => State == ReplayState.Ready || State == ReplayState.Paused);
            pauseCommand = new RelayCommand(Pause, () => State == ReplayState.Playing);
            stepCommand = new RelayCommand(Step, () => State == ReplayState.Playing);
            advanceCommand = new RelayCommand(Advance, () => State == ReplayState.Playing);
            applySpeedCommand = new RelayCommand(ApplySpeed, () => HasSession);
            addOrderCommand = new RelayCommand(AddOrder, () => !disposed);
            removeOrderCommand = new RelayCommand(RemoveOrder,
                () => !disposed && SelectedStagedOrder != null);
            cancelOrderCommand = new RelayCommand(CancelOrder, CanCancelSelectedOrder);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            pulseScheduler.Stop();
            elapsedSource.CancelSegment();
            pulseScheduler.Pulse -= OnAutomaticPulse;
            pulseScheduler.Dispose();
            addOrderCommand.RaiseCanExecuteChanged();
            removeOrderCommand.RaiseCanExecuteChanged();
            cancelOrderCommand.RaiseCanExecuteChanged();
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public string CsvPath
        {
            get { return csvPath; }
            set { SetText(ref csvPath, value, nameof(CsvPath)); }
        }

        public string ElapsedText
        {
            get { return elapsedText; }
            set { SetText(ref elapsedText, value, nameof(ElapsedText)); }
        }

        public string SpeedMultiplierText
        {
            get { return speedMultiplierText; }
            set { SetText(ref speedMultiplierText, value, nameof(SpeedMultiplierText)); }
        }

        public ReplayState? State
        {
            get { return session == null ? (ReplayState?)null : session.State; }
        }

        public DateTimeOffset? VirtualTimeUtc
        {
            get { return session == null ? (DateTimeOffset?)null : session.VirtualTimeUtc; }
        }

        public int TotalCount { get { return session == null ? 0 : session.TotalCount; } }
        public int EmittedCount { get { return session == null ? 0 : session.EmittedCount; } }
        public int RemainingCount { get { return session == null ? 0 : session.RemainingCount; } }
        public MarketTick Current { get { return session == null ? null : session.Current; } }
        public ReadOnlyObservableCollection<MarketTick> EmittedTicks { get; }
        public ReadOnlyObservableCollection<ActiveOrderRow> ActiveOrders { get; }
        public ReadOnlyObservableCollection<OrderExecution> Executions { get; }
        public bool HasSession { get { return session != null; } }
        public string OrderIdText
        {
            get { return orderIdText; }
            set { SetText(ref orderIdText, value, nameof(OrderIdText)); }
        }
        public string OrderSymbolText
        {
            get { return orderSymbolText; }
            set { SetText(ref orderSymbolText, value, nameof(OrderSymbolText)); }
        }
        public OrderSide SelectedOrderSide
        {
            get { return selectedOrderSide; }
            set
            {
                if (selectedOrderSide == value) return;
                selectedOrderSide = value;
                OnPropertyChanged(nameof(SelectedOrderSide));
            }
        }
        public string LimitPriceText
        {
            get { return limitPriceText; }
            set { SetText(ref limitPriceText, value, nameof(LimitPriceText)); }
        }
        public string QuantityText
        {
            get { return quantityText; }
            set { SetText(ref quantityText, value, nameof(QuantityText)); }
        }
        public IReadOnlyList<OrderSide> OrderSides { get { return orderSides; } }
        public ReadOnlyObservableCollection<StagedLimitOrder> StagedOrders { get; }
        public StagedLimitOrder SelectedStagedOrder
        {
            get { return selectedStagedOrder; }
            set
            {
                if (ReferenceEquals(selectedStagedOrder, value)) return;
                selectedStagedOrder = value;
                OnPropertyChanged(nameof(SelectedStagedOrder));
                removeOrderCommand.RaiseCanExecuteChanged();
            }
        }
        public ActiveOrderRow SelectedActiveOrder
        {
            get { return selectedActiveOrder; }
            set
            {
                if (ReferenceEquals(selectedActiveOrder, value)) return;
                selectedActiveOrder = value;
                OnPropertyChanged(nameof(SelectedActiveOrder));
                cancelOrderCommand.RaiseCanExecuteChanged();
            }
        }

        public string ErrorMessage
        {
            get { return errorMessage; }
            private set { SetText(ref errorMessage, value, nameof(ErrorMessage)); }
        }

        public ICommand LoadCommand { get { return loadCommand; } }
        public ICommand PlayCommand { get { return playCommand; } }
        public ICommand PauseCommand { get { return pauseCommand; } }
        public ICommand StepCommand { get { return stepCommand; } }
        public ICommand AdvanceCommand { get { return advanceCommand; } }
        public ICommand ApplySpeedCommand { get { return applySpeedCommand; } }
        public ICommand AddOrderCommand { get { return addOrderCommand; } }
        public ICommand RemoveOrderCommand { get { return removeOrderCommand; } }
        public ICommand CancelOrderCommand { get { return cancelOrderCommand; } }

        private void Load()
        {
            bool resumeAutomaticPlayback = State == ReplayState.Playing;
            StopAutomaticPlayback();
            bool loaded = TryRun(() =>
            {
                StagedLimitOrder[] stagedSnapshot = new StagedLimitOrder[stagedOrders.Count];
                stagedOrders.CopyTo(stagedSnapshot, 0);
                var runtimeOrders = new LimitOrder[stagedSnapshot.Length];
                for (int index = 0; index < stagedSnapshot.Length; index++)
                    runtimeOrders[index] = stagedSnapshot[index].CreateRuntimeOrder();

                IMarketDataSource source = marketDataSourceFactory(CsvPath);
                if (source == null)
                    throw new InvalidOperationException("Market-data source was not created.");

                ReplayMatchingSession candidate = sessionFactory(source, runtimeOrders);
                if (candidate == null)
                    throw new InvalidOperationException("Replay session was not created.");

                var candidateRuntimeOrders = new LimitOrder[runtimeOrders.Length];
                Array.Copy(runtimeOrders, candidateRuntimeOrders, runtimeOrders.Length);
                session = candidate;
                activeRuntimeOrders = Array.AsReadOnly(candidateRuntimeOrders);
                if (emittedTicks.Count != 0) emittedTicks.Clear();
                if (executions.Count != 0) executions.Clear();
                Exception notificationFailure = ReplaceActiveOrderSnapshots();
                OnPropertyChanged(nameof(EmittedTicks));
                OnPropertyChanged(nameof(Executions));
                OnPropertyChanged(nameof(ActiveOrders));
                SpeedMultiplierText = session.SpeedMultiplier.ToString(CultureInfo.InvariantCulture);
                if (notificationFailure != null) throw notificationFailure;
            });

            if (!loaded && resumeAutomaticPlayback && State == ReplayState.Playing)
                StartAutomaticPlayback();
        }

        private void AddOrder()
        {
            decimal limitPrice;
            if (!decimal.TryParse(LimitPriceText, NumberStyles.Number,
                CultureInfo.InvariantCulture, out limitPrice))
            {
                ErrorMessage = "Limit price must be an invariant decimal.";
                return;
            }

            long quantity;
            if (!long.TryParse(QuantityText, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out quantity))
            {
                ErrorMessage = "Quantity must be an invariant integer.";
                return;
            }

            try
            {
                var validated = new LimitOrder(OrderIdText, OrderSymbolText,
                    SelectedOrderSide, limitPrice, quantity);
                foreach (StagedLimitOrder existing in stagedOrders)
                {
                    if (StringComparer.Ordinal.Equals(existing.OrderId, validated.OrderId))
                    {
                        ErrorMessage = "Duplicate Order ID: " + validated.OrderId;
                        return;
                    }
                }

                stagedOrders.Add(new StagedLimitOrder(validated));
                OrderIdText = string.Empty;
                OrderSymbolText = string.Empty;
                LimitPriceText = string.Empty;
                QuantityText = string.Empty;
                ErrorMessage = string.Empty;
            }
            catch (ArgumentException failure)
            {
                ErrorMessage = failure.Message;
            }
            catch (OverflowException failure)
            {
                ErrorMessage = failure.Message;
            }
        }

        private void RemoveOrder()
        {
            StagedLimitOrder selected = SelectedStagedOrder;
            if (selected == null) return;
            if (stagedOrders.Remove(selected)) SelectedStagedOrder = null;
        }

        private bool CanCancelSelectedOrder()
        {
            ActiveOrderRow selected = SelectedActiveOrder;
            return !disposed && session != null && selected != null
                && activeOrders.Contains(selected)
                && (selected.Status == OrderStatus.Submitted
                    || selected.Status == OrderStatus.PartiallyFilled);
        }

        private void CancelOrder()
        {
            ActiveOrderRow selected = SelectedActiveOrder;
            if (selected == null) return;
            RunSafely(() =>
            {
                session.CancelOrder(selected.OrderId);
                Exception notificationFailure = ReplaceActiveOrderSnapshots();
                OnPropertyChanged(nameof(ActiveOrders));
                if (notificationFailure != null) throw notificationFailure;
            });
        }

        private void Play()
        {
            RunSafely(() =>
            {
                session.Play();
                if (session.State == ReplayState.Playing && !pulseScheduler.IsRunning)
                    StartAutomaticPlayback();
            });
        }

        private void Pause()
        {
            pulseScheduler.Stop();
            try
            {
                TimeSpan pendingElapsed = elapsedSource.StopSegment();
                if (session.State == ReplayState.Playing)
                {
                    PresentBatch(session.Advance(pendingElapsed));
                    if (session.State == ReplayState.Playing) session.Pause();
                }

                ErrorMessage = string.Empty;
                RefreshSessionState();
            }
            catch (Exception failure)
            {
                HandleAutomaticFailure(failure);
            }
        }

        private void Step()
        {
            RunManualCommand(() =>
            {
                ReplayMatchBatch batch;
                if (session.TryAdvance(out batch)) PresentBatch(batch);
            });
        }

        private void Advance()
        {
            TimeSpan elapsed;
            if (!TimeSpan.TryParse(ElapsedText, CultureInfo.InvariantCulture, out elapsed)
                || elapsed < TimeSpan.Zero)
            {
                ErrorMessage = "Elapsed time must be a non-negative invariant TimeSpan.";
                return;
            }

            RunManualCommand(() => PresentBatch(session.Advance(elapsed)));
        }

        private void ApplySpeed()
        {
            decimal speed;
            const NumberStyles styles = NumberStyles.AllowLeadingWhite |
                NumberStyles.AllowTrailingWhite | NumberStyles.AllowLeadingSign |
                NumberStyles.AllowDecimalPoint;
            if (!decimal.TryParse(SpeedMultiplierText, styles,
                CultureInfo.InvariantCulture, out speed) || speed <= 0m)
            {
                ErrorMessage = "Speed must be a positive invariant decimal.";
                return;
            }

            if (session.State != ReplayState.Playing)
            {
                RunSafely(() =>
                {
                    session.SetSpeed(speed);
                    SpeedMultiplierText = session.SpeedMultiplier.ToString(
                        CultureInfo.InvariantCulture);
                });
                return;
            }

            pulseScheduler.Stop();
            try
            {
                TimeSpan pendingElapsed = elapsedSource.StopSegment();
                PresentBatch(session.Advance(pendingElapsed));
                if (session.State == ReplayState.Completed)
                {
                    SpeedMultiplierText = session.SpeedMultiplier.ToString(
                        CultureInfo.InvariantCulture);
                    StopAutomaticPlayback();
                }
                else
                {
                    session.SetSpeed(speed);
                    SpeedMultiplierText = session.SpeedMultiplier.ToString(
                        CultureInfo.InvariantCulture);
                    StartAutomaticPlayback();
                }

                ErrorMessage = string.Empty;
                RefreshSessionState();
            }
            catch (Exception failure)
            {
                HandleAutomaticFailure(failure);
            }
        }

        private void PresentBatch(ReplayMatchBatch batch)
        {
            Exception notificationFailure = null;
            foreach (MarketTick tick in batch.MarketTicks)
            {
                try { emittedTicks.Add(tick); }
                catch (Exception failure)
                {
                    if (notificationFailure == null) notificationFailure = failure;
                }
            }

            foreach (OrderExecution execution in batch.Executions)
            {
                try { executions.Add(execution); }
                catch (Exception failure)
                {
                    if (notificationFailure == null) notificationFailure = failure;
                }
            }

            if (batch.MarketTicks.Count != 0 || batch.Executions.Count != 0)
            {
                Exception snapshotFailure = ReplaceActiveOrderSnapshots();
                if (notificationFailure == null) notificationFailure = snapshotFailure;
                OnPropertyChanged(nameof(EmittedTicks));
                OnPropertyChanged(nameof(Executions));
                OnPropertyChanged(nameof(ActiveOrders));
            }

            if (notificationFailure != null) throw notificationFailure;
        }

        private Exception ReplaceActiveOrderSnapshots()
        {
            Exception notificationFailure = null;
            SelectedActiveOrder = null;
            try { activeOrders.Clear(); }
            catch (Exception failure) { notificationFailure = failure; }
            foreach (LimitOrder order in activeRuntimeOrders)
            {
                try { activeOrders.Add(new ActiveOrderRow(order)); }
                catch (Exception failure)
                {
                    if (notificationFailure == null) notificationFailure = failure;
                }
            }
            return notificationFailure;
        }

        private void RunSafely(Action action)
        {
            TryRun(action);
        }

        private bool TryRun(Action action)
        {
            try
            {
                action();
                ErrorMessage = string.Empty;
                RefreshSessionState();
                return true;
            }
            catch (CsvMarketDataFormatException failure)
            {
                ErrorMessage = "CSV line " + failure.LineNumber.ToString(CultureInfo.InvariantCulture)
                    + ", " + failure.FieldName + ": " + failure.Message;
            }
            catch (ArgumentException failure) { ErrorMessage = failure.Message; }
            catch (FormatException failure) { ErrorMessage = failure.Message; }
            catch (IOException failure) { ErrorMessage = failure.Message; }
            catch (UnauthorizedAccessException failure) { ErrorMessage = failure.Message; }
            catch (InvalidOperationException failure) { ErrorMessage = failure.Message; }
            catch (OverflowException failure) { ErrorMessage = failure.Message; }
            return false;
        }

        private void RefreshSessionState()
        {
            OnPropertyChanged(nameof(HasSession));
            OnPropertyChanged(nameof(State));
            OnPropertyChanged(nameof(VirtualTimeUtc));
            OnPropertyChanged(nameof(TotalCount));
            OnPropertyChanged(nameof(EmittedCount));
            OnPropertyChanged(nameof(RemainingCount));
            OnPropertyChanged(nameof(Current));
            loadCommand.RaiseCanExecuteChanged();
            playCommand.RaiseCanExecuteChanged();
            pauseCommand.RaiseCanExecuteChanged();
            stepCommand.RaiseCanExecuteChanged();
            advanceCommand.RaiseCanExecuteChanged();
            applySpeedCommand.RaiseCanExecuteChanged();
            cancelOrderCommand.RaiseCanExecuteChanged();
        }

        private void OnAutomaticPulse(object sender, EventArgs args)
        {
            if (disposed || !pulseScheduler.IsRunning || session == null
                || session.State != ReplayState.Playing)
                return;

            try
            {
                TimeSpan elapsed = elapsedSource.TakeElapsedAndRestart();
                PresentBatch(session.Advance(elapsed));
                if (session.State == ReplayState.Completed) StopAutomaticPlayback();
                ErrorMessage = string.Empty;
                RefreshSessionState();
            }
            catch (Exception failure)
            {
                HandleAutomaticFailure(failure);
            }
        }

        private void RunManualCommand(Action action)
        {
            bool resumeAutomaticPlayback = session != null
                && session.State == ReplayState.Playing && pulseScheduler.IsRunning;
            if (resumeAutomaticPlayback) StopAutomaticPlayback();

            TryRun(action);

            if (resumeAutomaticPlayback && session.State == ReplayState.Playing)
                StartAutomaticPlayback();
            else if (session == null || session.State != ReplayState.Playing)
                StopAutomaticPlayback();
        }

        private void StartAutomaticPlayback()
        {
            if (disposed || session == null || session.State != ReplayState.Playing)
                return;
            elapsedSource.StartSegment();
            pulseScheduler.Start();
        }

        private void StopAutomaticPlayback()
        {
            pulseScheduler.Stop();
            elapsedSource.CancelSegment();
        }

        private void HandleAutomaticFailure(Exception failure)
        {
            pulseScheduler.Stop();
            elapsedSource.CancelSegment();
            if (session != null && session.State == ReplayState.Playing)
            {
                try { session.Pause(); }
                catch (Exception pauseFailure)
                {
                    failure = new InvalidOperationException(
                        failure.Message + " Pause also failed: " + pauseFailure.Message,
                        failure);
                }
            }

            try
            {
                ErrorMessage = "Automatic replay stopped: " + failure.Message;
                RefreshSessionState();
            }
            catch
            {
                errorMessage = "Automatic replay stopped: " + failure.Message;
            }
        }

        private void SetText(ref string field, string value, string propertyName)
        {
            if (field == value) return;
            field = value;
            OnPropertyChanged(propertyName);
        }

        private void OnPropertyChanged(string propertyName)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
                handler(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
