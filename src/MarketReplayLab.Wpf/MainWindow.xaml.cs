using System;
using System.Windows;
using MarketReplayLab.Infrastructure.MarketData;
using MarketReplayLab.Infrastructure.Runs;
using MarketReplayLab.Wpf.Export;
using MarketReplayLab.Wpf.ViewModels;

namespace MarketReplayLab.Wpf
{
    public partial class MainWindow : Window
    {
        private readonly HistoricalChartViewModel historical;
        public MainWindow()
        {
            InitializeComponent();
            historical = new HistoricalChartViewModel(path => new CsvHistoricalBarSource(path, "local-csv"),
                action => { if (Dispatcher.HasShutdownStarted) throw new OperationCanceledException("Window dispatcher has shut down."); Dispatcher.Invoke(action); }, new SaveRunDialog(this), new HistoricalRunZipExporter(),
                () => new BinanceHistoricalBarSource());
            DataContext = historical;
            Closed += OnClosed;
        }

        private void OnClosed(object sender, EventArgs args)
        {
            Closed -= OnClosed;
            historical.Dispose();
        }
    }
}
