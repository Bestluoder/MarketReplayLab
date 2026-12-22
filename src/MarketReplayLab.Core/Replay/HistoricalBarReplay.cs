using System;
using System.Collections;
using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;

namespace MarketReplayLab.Core.Replay
{
    /// <summary>Timer-free, single-caller Bar playback. Automatic and manual advances are separate.</summary>
    public sealed class HistoricalBarReplay
    {
        public HistoricalBarReplay(IEnumerable<Bar> bars)
        {
            if (bars == null) throw new ArgumentNullException(nameof(bars));
            var snapshot = new List<Bar>();
            Bar previous = null;
            foreach (Bar bar in bars)
            {
                if (bar == null || (previous != null && (bar.StartTimeUtc < previous.EndTimeUtc ||
                    !StringComparer.Ordinal.Equals(bar.Symbol, previous.Symbol))))
                    throw new ArgumentException("Bars must be non-null, single-symbol, sorted and non-overlapping.", nameof(bars));
                snapshot.Add(bar);
                previous = bar;
            }
            Bars = snapshot.AsReadOnly();
            Reset();
        }
        public IReadOnlyList<Bar> Bars { get; }
        public IReadOnlyList<Bar> PublishedBars { get; private set; }
        public ReplayState State { get; private set; }
        public DateTimeOffset? VirtualTimeUtc { get; private set; }
        public bool Play()
        {
            if (Bars.Count == 0 || (State != ReplayState.Ready && State != ReplayState.Paused)) return false;
            State = ReplayState.Playing;
            return true;
        }
        public bool Pause()
        {
            if (State != ReplayState.Playing) return false;
            State = ReplayState.Paused;
            return true;
        }
        public bool TryStep(out Bar bar)
        {
            bar = null;
            if (State != ReplayState.Ready && State != ReplayState.Paused) return false;
            return Advance(ReplayState.Paused, out bar);
        }
        public bool TryAdvance(out Bar bar)
        {
            bar = null;
            return State == ReplayState.Playing && Advance(ReplayState.Playing, out bar);
        }
        private bool Advance(ReplayState nextState, out Bar bar)
        {
            bar = null;
            int next = PublishedBars.Count;
            if (next == Bars.Count) return false;
            bar = Bars[next];
            PublishedBars = new Prefix(Bars, next + 1);
            VirtualTimeUtc = bar.EndTimeUtc;
            State = next + 1 == Bars.Count ? ReplayState.Completed : nextState;
            return true;
        }
        public void Reset()
        {
            State = ReplayState.Ready;
            VirtualTimeUtc = null;
            PublishedBars = new Prefix(Bars, 0);
        }
        // Immutable prefix snapshots share immutable Bar references; no O(n) copying on each pulse.
        private sealed class Prefix : IReadOnlyList<Bar>
        {
            private readonly IReadOnlyList<Bar> bars;
            internal Prefix(IReadOnlyList<Bar> bars, int count) { this.bars = bars; Count = count; }
            public int Count { get; }
            public Bar this[int index]
            {
                get { if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index)); return bars[index]; }
            }
            public IEnumerator<Bar> GetEnumerator() { for (int i = 0; i < Count; i++) yield return bars[i]; }
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
