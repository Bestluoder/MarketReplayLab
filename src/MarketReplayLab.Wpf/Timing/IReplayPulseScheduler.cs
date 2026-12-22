using System;

namespace MarketReplayLab.Wpf.Timing
{
    internal interface IReplayPulseScheduler : IDisposable
    {
        event EventHandler Pulse;
        bool IsRunning { get; }
        void Start();
        void Stop();
    }
}
