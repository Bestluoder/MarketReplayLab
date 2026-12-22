namespace MarketReplayLab.Core.Strategies
{
    /// <summary>Stable identity and a resource key, without localized presentation text.</summary>
    public sealed class StrategyDescriptor
    {
        internal StrategyDescriptor(string id, string nameKey)
        {
            Id = id;
            NameKey = nameKey;
        }

        public string Id { get; }
        public string NameKey { get; }
    }
}
