using System;
using System.Windows.Threading;

namespace MarketReplayLab.Wpf.Timing
{
    internal sealed class DispatcherTimerPulseScheduler : IReplayPulseScheduler
    {
        private readonly DispatcherTimer timer;
        private bool disposed;

        internal DispatcherTimerPulseScheduler(TimeSpan interval)
        {
            if (interval <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(interval));

            timer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = interval
            };
            timer.Tick += OnTick;
        }

        public event EventHandler Pulse;

        public bool IsRunning { get { return timer.IsEnabled; } }
        internal TimeSpan Interval { get { return timer.Interval; } }

        public void Start()
        {
            if (disposed) throw new ObjectDisposedException(GetType().FullName);
            if (!timer.IsEnabled) timer.Start();
        }

        public void Stop()
        {
            if (timer.IsEnabled) timer.Stop();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Stop();
            timer.Tick -= OnTick;
            Pulse = null;
        }

        private void OnTick(object sender, EventArgs args)
        {
            EventHandler handler = Pulse;
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }
}
