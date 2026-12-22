using System;
using System.Collections.Generic;
using System.Numerics;
using MarketReplayLab.Core.MarketData;

namespace MarketReplayLab.Core.Replay
{
    public sealed class ReplayEngine
    {
        private static readonly BigInteger FractionalDenominator = BigInteger.Pow(10, 28);
        private readonly MarketTick[] _ticks;
        private int _nextIndex;
        private BigInteger _speedNumerator;
        private BigInteger _fractionalTickNumerator;

        public ReplayEngine(IReadOnlyList<MarketTick> ticks)
        {
            if (ticks == null)
            {
                throw new ArgumentNullException(nameof(ticks));
            }

            _ticks = new MarketTick[ticks.Count];
            DateTimeOffset? previousTimestampUtc = null;

            for (int index = 0; index < ticks.Count; index++)
            {
                MarketTick tick = ticks[index];
                if (tick == null)
                {
                    throw new ArgumentException(
                        "Replay snapshot contains a null tick at index " + index + ".",
                        nameof(ticks));
                }

                if (previousTimestampUtc.HasValue
                    && tick.TimestampUtc < previousTimestampUtc.Value)
                {
                    throw new ArgumentException(
                        "Replay snapshot timestamp moves backwards at index " + index + ".",
                        nameof(ticks));
                }

                _ticks[index] = tick;
                previousTimestampUtc = tick.TimestampUtc;
            }

            State = ReplayState.Ready;
            SpeedMultiplier = 1m;
            _speedNumerator = FractionalDenominator;
            VirtualTimeUtc = _ticks.Length == 0
                ? (DateTimeOffset?)null
                : _ticks[0].TimestampUtc;
        }

        public ReplayState State { get; private set; }

        public int TotalCount => _ticks.Length;

        public int EmittedCount => _nextIndex;

        public int RemainingCount => TotalCount - _nextIndex;

        public MarketTick Current { get; private set; }

        public decimal SpeedMultiplier { get; private set; }

        public DateTimeOffset? VirtualTimeUtc { get; private set; }

        public void SetSpeed(decimal speedMultiplier)
        {
            if (speedMultiplier <= 0m)
            {
                throw new ArgumentOutOfRangeException(nameof(speedMultiplier));
            }

            BigInteger speedNumerator = ToScaledSpeedNumerator(speedMultiplier);
            SpeedMultiplier = speedMultiplier;
            _speedNumerator = speedNumerator;
        }

        public IReadOnlyList<MarketTick> Advance(TimeSpan elapsed)
        {
            if (elapsed < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(elapsed));
            }

            if (State != ReplayState.Playing)
            {
                return Array.AsReadOnly(new MarketTick[0]);
            }

            BigInteger totalNumerator = (BigInteger)elapsed.Ticks * _speedNumerator
                + _fractionalTickNumerator;
            BigInteger newFractionalNumerator;
            BigInteger wholeTicks = BigInteger.DivRem(
                totalNumerator, FractionalDenominator, out newFractionalNumerator);
            if (wholeTicks > long.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(elapsed));
            }

            DateTimeOffset nextVirtualTimeUtc;
            try
            {
                nextVirtualTimeUtc = VirtualTimeUtc.Value.AddTicks((long)wholeTicks);
            }
            catch (ArgumentOutOfRangeException)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(elapsed), "Virtual replay time is out of range.");
            }

            int nextIndex = _nextIndex;
            while (nextIndex < _ticks.Length
                && _ticks[nextIndex].TimestampUtc <= nextVirtualTimeUtc)
            {
                nextIndex++;
            }

            var due = new MarketTick[nextIndex - _nextIndex];
            Array.Copy(_ticks, _nextIndex, due, 0, due.Length);
            bool emitsLastTick = due.Length > 0 && nextIndex == _ticks.Length;

            VirtualTimeUtc = emitsLastTick
                ? due[due.Length - 1].TimestampUtc
                : nextVirtualTimeUtc;
            _fractionalTickNumerator = emitsLastTick
                ? BigInteger.Zero
                : newFractionalNumerator;
            _nextIndex = nextIndex;
            if (due.Length > 0)
            {
                Current = due[due.Length - 1];
                if (emitsLastTick)
                {
                    State = ReplayState.Completed;
                }
            }

            return Array.AsReadOnly(due);
        }

        public void Play()
        {
            if (State == ReplayState.Completed)
            {
                return;
            }

            if (RemainingCount == 0)
            {
                State = ReplayState.Completed;
                return;
            }

            State = ReplayState.Playing;
        }

        public void Pause()
        {
            if (State == ReplayState.Playing)
            {
                State = ReplayState.Paused;
            }
        }

        public bool TryAdvance(out MarketTick tick)
        {
            tick = null;
            if (State != ReplayState.Playing)
            {
                return false;
            }

            if (_nextIndex >= _ticks.Length)
            {
                State = ReplayState.Completed;
                return false;
            }

            tick = _ticks[_nextIndex];
            _nextIndex++;
            Current = tick;
            if (tick.TimestampUtc > VirtualTimeUtc.Value)
            {
                VirtualTimeUtc = tick.TimestampUtc;
            }

            if (_nextIndex == _ticks.Length)
            {
                VirtualTimeUtc = tick.TimestampUtc;
                _fractionalTickNumerator = BigInteger.Zero;
                State = ReplayState.Completed;
            }

            return true;
        }

        public void Reset()
        {
            State = ReplayState.Ready;
            _nextIndex = 0;
            Current = null;
            VirtualTimeUtc = _ticks.Length == 0
                ? (DateTimeOffset?)null
                : _ticks[0].TimestampUtc;
            _fractionalTickNumerator = BigInteger.Zero;
        }

        private static BigInteger ToScaledSpeedNumerator(decimal speedMultiplier)
        {
            int[] bits = decimal.GetBits(speedMultiplier);
            int scale = (bits[3] >> 16) & 0xFF;
            BigInteger coefficient = new BigInteger(unchecked((uint)bits[0]))
                + (new BigInteger(unchecked((uint)bits[1])) << 32)
                + (new BigInteger(unchecked((uint)bits[2])) << 64);
            return coefficient * BigInteger.Pow(10, 28 - scale);
        }
    }
}
