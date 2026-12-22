using System;

namespace MarketReplayLab.Core.MarketData
{
    public sealed class MarketTick : IEquatable<MarketTick>
    {
        public MarketTick(
            string symbol,
            DateTimeOffset timestampUtc,
            decimal price,
            long volume)
        {
            if (symbol == null)
            {
                throw new ArgumentNullException(nameof(symbol));
            }

            string normalizedSymbol = symbol.Trim();
            if (normalizedSymbol.Length == 0)
            {
                throw new ArgumentException("Symbol cannot be empty or whitespace.", nameof(symbol));
            }

            if (price <= 0m)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(price),
                    price,
                    "Price must be greater than zero.");
            }

            if (volume < 0L)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(volume),
                    volume,
                    "Volume cannot be negative.");
            }

            Symbol = normalizedSymbol.ToUpperInvariant();
            TimestampUtc = timestampUtc.ToUniversalTime();
            Price = price;
            Volume = volume;
        }

        public string Symbol { get; }

        public DateTimeOffset TimestampUtc { get; }

        public decimal Price { get; }

        public long Volume { get; }

        public bool Equals(MarketTick other)
        {
            if (ReferenceEquals(null, other))
            {
                return false;
            }

            if (ReferenceEquals(this, other))
            {
                return true;
            }

            return StringComparer.Ordinal.Equals(Symbol, other.Symbol)
                && TimestampUtc.Equals(other.TimestampUtc)
                && Price == other.Price
                && Volume == other.Volume;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as MarketTick);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hashCode = 17;
                hashCode = (hashCode * 31) + StringComparer.Ordinal.GetHashCode(Symbol);
                hashCode = (hashCode * 31) + TimestampUtc.GetHashCode();
                hashCode = (hashCode * 31) + Price.GetHashCode();
                hashCode = (hashCode * 31) + Volume.GetHashCode();
                return hashCode;
            }
        }

        public static bool operator ==(MarketTick left, MarketTick right)
        {
            return ReferenceEquals(left, right)
                || (!ReferenceEquals(left, null) && left.Equals(right));
        }

        public static bool operator !=(MarketTick left, MarketTick right)
        {
            return !(left == right);
        }
    }
}
