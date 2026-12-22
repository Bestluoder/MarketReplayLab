using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using MarketReplayLab.Wpf.ViewModels;
using Microsoft.Win32;

namespace MarketReplayLab.Wpf.Views
{
    public partial class HistoricalChartView : UserControl
    {
        // Pure presentation sizing. Bind rather than subscribing strongly to ViewModel lifetime events.
        public static readonly DependencyProperty ReserveRsiPanelProperty = DependencyProperty.Register(
            nameof(ReserveRsiPanel), typeof(bool), typeof(HistoricalChartView),
            new PropertyMetadata(false, (d, e) => ((HistoricalChartView)d).UpdateQueryHeight()));
        public bool ReserveRsiPanel { get => (bool)GetValue(ReserveRsiPanelProperty); set => SetValue(ReserveRsiPanelProperty, value); }
        public HistoricalChartView()
        {
            InitializeComponent();
            SetBinding(ReserveRsiPanelProperty, new Binding(nameof(HistoricalChartViewModel.HasRsiIndicators)));
        }
        private void OnChartAreaSizeChanged(object sender, SizeChangedEventArgs args)
        { UpdateQueryHeight(); }
        // GridSplitter writes local row heights. Remove those presentation values when hiding records,
        // so the collapsed style can reclaim all space without replacing the chart or its viewport.
        private void HideInlineDecisions(object sender, RoutedEventArgs args)
        {
            if (InlineChartRow == null || InlineDecisionRow == null) return;
            InlineChartRow.Height = new GridLength(2, GridUnitType.Star);
            InlineDecisionRow.ClearValue(RowDefinition.HeightProperty);
        }
        private void UpdateQueryHeight()
        {
            // Pure layout: short windows scroll query details instead of squeezing out the chart.
            if (QueryScroll != null && ChartArea != null)
            {
                if (InspectionScroll != null)
                    InspectionScroll.MaxHeight = System.Math.Max(40, System.Math.Min(160, ChartArea.ActualHeight - 500));
                double evidenceReserve = System.Math.Max(0, (InspectionScroll?.MaxHeight ?? 40) - 40);
                // At minimum size, controls plus the 6px splitter keep the former 40px budget.
                QueryScroll.MaxHeight = System.Math.Max(34, ChartArea.ActualHeight - (ReserveRsiPanel ? 480 : 360) - evidenceReserve - 6);
                // Cap user resizing as well as automatic sizing; preserve the chart's reserved space.
                ControlsRow.MaxHeight = QueryScroll.MaxHeight;
            }
        }
        // Native file-dialog interaction only; data access and validation belong to the ViewModel/source.
        private void BrowseCsv(object sender, RoutedEventArgs args)
        {
            var dialog = new OpenFileDialog { Filter = "OHLCV CSV (*.csv)|*.csv|All files (*.*)|*.*", CheckFileExists = true };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            {
                var vm = DataContext as HistoricalChartViewModel;
                if (vm != null) vm.CsvPath = dialog.FileName;
            }
        }
    }
}
