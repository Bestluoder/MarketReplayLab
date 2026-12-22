# Tick Replay & Limit-Order Matching Verification Guide

> **Scope Note (Updated 2026-12-22):** The shipping `MainWindow` in `MarketReplayLab.Wpf` currently hosts the **Historical Strategy Workbench** (`HistoricalChartView`). This guide documents the deterministic **Tick Replay & Limit-Order Matching** vertical slice (`ReplayMatchingSession`, `LimitOrderMatcher`, `MainViewModel`) and its tracked demo dataset [`samples/market-replay-demo.csv`](samples/market-replay-demo.csv), which is verified automatically by the MSTest suite and reused by [TradingPractice](https://github.com/Bestluoder/TradingPractice).

## Automated End-to-End Verification

Run the test suite from the repository root to execute the production-path tick replay & matching acceptance tests against `samples/market-replay-demo.csv`:

```bat
scripts\test.cmd
```

Or run full repository verification (Debug build, all 617 tests, whitespace & artifact checks):

```bat
scripts\verify.cmd
```

## Tracked Demo Dataset (`samples/market-replay-demo.csv`)

The tracked CSV contains three source-ordered ticks:

1. `2026-09-14T01:30:00Z` — `AAPL`, Price `229.15`, Volume `100`
2. `2026-09-14T01:30:02Z` — `AAPL`, Price `229.00`, Volume `40`
3. `2026-09-14T01:30:05Z` — `MSFT`, Price `415.50`, Volume `75`

## Expected Deterministic Matching Outcomes

When staging three orders on `MainViewModel` / `ReplayMatchingSession` before loading `samples/market-replay-demo.csv`:

| Order | Side | Symbol | Limit Price | Qty | Expected Result |
| :--- | :--- | :--- | ---: | ---: | :--- |
| `ORD-1` | Buy | `AAPL` | `229.20` | `60` | Filled `60/60` on tick 1 (`229.15`) |
| `ORD-2` | Buy | `AAPL` | `229.15` | `100` | Partial fill `40` on tick 1 + `40` on tick 2 (`80/100`, `PartiallyFilled`, cancellable for remaining `20`) |
| `ORD-3` | Sell | `MSFT` | `415.00` | `50` | Filled `50/50` on tick 3 (`415.50`) |

All matching invariants (caller-ordered shared tick liquidity, no overfill, post-cancel protection, and exact `10^28` virtual clock scaling) are asserted in `tests/MarketReplayLab.Tests/`.
