using System;
using System.Diagnostics;

namespace MarketReplayLab.Wpf.Timing
{
    internal sealed class StopwatchElapsedSource : IMonotonicElapsedSource
    {
        private readonly Stopwatch stopwatch = new Stopwatch();

        public bool IsRunning { get { return stopwatch.IsRunning; } }

        public void StartSegment()
        {
            stopwatch.Restart();
        }

        public TimeSpan TakeElapsedAndRestart()
        {
            TimeSpan elapsed = stopwatch.Elapsed;
            stopwatch.Restart();
            return elapsed;
        }

        public TimeSpan StopSegment()
        {
            TimeSpan elapsed = stopwatch.Elapsed;
            stopwatch.Reset();
            return elapsed;
        }

        public void CancelSegment()
        {
            stopwatch.Reset();
        }
    }
}
