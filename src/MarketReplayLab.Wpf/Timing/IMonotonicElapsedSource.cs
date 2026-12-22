using System;

namespace MarketReplayLab.Wpf.Timing
{
    internal interface IMonotonicElapsedSource
    {
        bool IsRunning { get; }
        void StartSegment();
        TimeSpan TakeElapsedAndRestart();
        TimeSpan StopSegment();
        void CancelSegment();
    }
}
