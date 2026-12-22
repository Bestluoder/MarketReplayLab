# MarketReplayLab Roadmap

## Completed Milestones

### Phase 1 — Deterministic Tick Replay & Limit-Order Matching (Shipped)
- Immutable `MarketTick` contract and strict UTF-8 CSV v1 loader (`IMarketDataSource` / `CsvMarketDataSource`).
- Core-owned deterministic `ReplayEngine` with virtual UTC clock and exact `10^28` `BigInteger` speed scaling.
- `LimitOrder` state machine, deterministic tick-volume `LimitOrderMatcher`, `ReplayMatchingSession`, and `MainViewModel` presentation layer.

### Phase 2 — Historical Strategy Workbench & Chart Lab (Shipped)
- Historical OHLCV bar sources (CSV and Binance adapter), fixed-time aggregation, resampling, UTC calendar bars, and canonical provenance digests.
- Technical indicators (`SMA`, `EMA`, `RSI`) and deterministic strategies (`BuyAndHoldStrategy`, `SmaCrossoverStrategy`) with immutable `StrategyDecisionEvidence`.
- Next-Bar-Open execution semantics, `LongOnlyPortfolio` with fee/slippage modeling, equity curve, return and max drawdown metrics.
- WPF `HistoricalChartView` with candlestick chart, overlays, signal/execution markers, decision-evidence inspection anchoring, strategy comparison, and ZIP run export.
- Verified with **617 / 617 MSTest passing**, 0 warnings, 0 errors (`scripts\verify.cmd` `FINAL PASS`, zero NuGet dependencies).

## Next Candidates (Not Yet Scheduled)

- Expose a unified mode switcher in `MainWindow` so users can toggle directly between the Historical Strategy Workbench and the Tick Replay & Matching view inside the shipping shell.
- Include structured `StrategyDecisionEvidence` records inside exported run ZIP archives.
- Add automated CI verification on `windows-latest`.
