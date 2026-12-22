using System.Windows.Media;
using MarketReplayLab.Core.Indicators;

namespace MarketReplayLab.Wpf.Charts
{
    internal static class SmaPalette
    {
        // Kind/period identity, not collection index: removal/reload never recolors other series.
        // Finite palette may repeat; EMA additionally has a dashed trace and a type-labelled legend.
        internal static Brush Color(int period, IndicatorKind kind = IndicatorKind.SMA)
        {
            switch ((period % 8 + (kind == IndicatorKind.EMA ? 3 : kind == IndicatorKind.RSI ? 5 : 0)) % 8)
            {
                case 0: return Brushes.Teal;
                case 1: return Brushes.SaddleBrown;
                case 2: return Brushes.DodgerBlue;
                case 3: return Brushes.DarkOrange;
                case 4: return Brushes.MediumVioletRed;
                case 5: return Brushes.ForestGreen;
                case 6: return Brushes.DarkViolet;
                default: return Brushes.SlateGray;
            }
        }
    }
}
