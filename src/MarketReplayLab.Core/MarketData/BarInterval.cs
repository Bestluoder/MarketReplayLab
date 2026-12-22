using System;

namespace MarketReplayLab.Core.MarketData
{
    public enum BarIntervalKind { Fixed, UtcWeek, UtcMonth }

    /// <summary>
    /// Immutable UTC bucket identity. Fixed grids retain the 0001-01-01 anchor. Calendar weeks
    /// start Monday and months start on day 1. A calendar interval has no fixed-duration surrogate.
    /// This additive Core model does not change the existing fixed catalog or provider/ZIP contracts.
    /// </summary>
    public sealed class BarInterval : IEquatable<BarInterval>
    {
        private BarInterval(BarIntervalKind kind, TimeSpan? duration)
        { Kind = kind; FixedDuration = duration; }

        public BarIntervalKind Kind { get; }
        public TimeSpan? FixedDuration { get; }
        public static BarInterval UtcWeek { get; } = new BarInterval(BarIntervalKind.UtcWeek, null);
        public static BarInterval UtcMonth { get; } = new BarInterval(BarIntervalKind.UtcMonth, null);
        public static BarInterval Fixed(TimeSpan duration)
        {
            if (duration <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration));
            return new BarInterval(BarIntervalKind.Fixed, duration);
        }

        public DateTimeOffset GetBucketStart(DateTimeOffset time)
        {
            time = time.ToUniversalTime();
            if (Kind == BarIntervalKind.UtcMonth)
                return new DateTimeOffset(time.Year, time.Month, 1, 0, 0, 0, TimeSpan.Zero);
            // 0001-01-01 is Monday; modulo seven days is exactly the UTC Monday grid.
            long width = Kind == BarIntervalKind.UtcWeek ? TimeSpan.TicksPerDay * 7 : FixedDuration.Value.Ticks;
            return new DateTimeOffset(time.Ticks - time.Ticks % width, TimeSpan.Zero);
        }

        public bool IsAligned(DateTimeOffset time) => time.ToUniversalTime() == GetBucketStart(time);

        /// <summary>End of the bucket containing time. False means the exclusive end is outside DateTimeOffset.</summary>
        public bool TryGetBucketEnd(DateTimeOffset time, out DateTimeOffset end)
        {
            DateTimeOffset start = GetBucketStart(time);
            end = default(DateTimeOffset);
            if (Kind == BarIntervalKind.UtcMonth)
            {
                if (start.Year == 9999 && start.Month == 12) return false;
                end = start.AddMonths(1);
            }
            else
            {
                long width = Kind == BarIntervalKind.UtcWeek ? TimeSpan.TicksPerDay * 7 : FixedDuration.Value.Ticks;
                if (width > DateTimeOffset.MaxValue.Ticks - start.Ticks) return false;
                end = new DateTimeOffset(start.Ticks + width, TimeSpan.Zero);
            }
            return true;
        }

        public DateTimeOffset GetBucketEnd(DateTimeOffset time)
        {
            DateTimeOffset end;
            if (!TryGetBucketEnd(time, out end))
                throw new ArgumentOutOfRangeException(nameof(time), "Bucket exclusive end cannot be represented in UTC.");
            return end;
        }

        /// <summary>Exact number of wholly contained buckets in [start,end); partial edges are not counted.</summary>
        public long CountCompleteBuckets(DateTimeOffset start, DateTimeOffset end)
        {
            start = start.ToUniversalTime(); end = end.ToUniversalTime();
            if (start >= end) throw new ArgumentException("Start must precede end.", nameof(end));
            DateTimeOffset first = GetBucketStart(start);
            if (first != start && !TryGetBucketEnd(start, out first)) return 0;
            DateTimeOffset last = GetBucketStart(end);
            if (first >= last) return 0;
            if (Kind == BarIntervalKind.UtcMonth)
                return checked((last.Year - first.Year) * 12L + last.Month - first.Month);
            long width = Kind == BarIntervalKind.UtcWeek ? TimeSpan.TicksPerDay * 7 : FixedDuration.Value.Ticks;
            return (last.Ticks - first.Ticks) / width;
        }

        public bool Equals(BarInterval other) => other != null && Kind == other.Kind && FixedDuration == other.FixedDuration;
        public override bool Equals(object obj) => Equals(obj as BarInterval);
        public override int GetHashCode() => unchecked(((int)Kind * 397) ^ FixedDuration.GetHashCode());
    }
}
