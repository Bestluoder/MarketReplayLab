# MarketReplayLab

![.NET Framework 4.8](https://img.shields.io/badge/.NET_Framework-4.8-512BD4) ![WPF / MVVM](https://img.shields.io/badge/WPF-MVVM-3B6EA8) ![Tests](https://img.shields.io/badge/Tests-617%2F617_PASS-218C74) ![Verification](https://img.shields.io/badge/Verification-FINAL_PASS-218C74) ![Zero NuGet Dependencies](https://img.shields.io/badge/NuGet_dependencies-zero-218C74) ![Deterministic Core](https://img.shields.io/badge/Core-deterministic-218C74)

A .NET Framework 4.8 WPF laboratory for deterministic market replay. It began as a tick replay and limit-order matching vertical slice and now includes historical OHLCV charts, indicators, strategy decisions, portfolio accounting, and run inspection. The included market data is simulated.

> **Verification status:** `scripts\verify.cmd` exited 0 with **617/617 tests PASS**, **0 warnings**, **0 errors**, and **FINAL PASS**. The separate Release build also passed with 0 warnings and 0 errors.

## Visual showcase

### 1. Historical strategy run & equity curve

Two captures of the compiled Historical Chart view from the same completed 21-bar simulated SMA crossover replay: candlesticks, SMA overlays, signal/fill markers, account metrics, and the Performance tab's equity curve and drawdown.

![Actual WPF candlestick and performance tabs from one completed simulated SMA crossover run](docs/assets/historical-chart-equity.png)

### 2. Strategy decision evidence & candle anchoring

Selecting a strategy decision anchors the inspected candle and displays the captured rule, SMA periods and values, previous/current relation, and entry/exit condition. The panel reads immutable decision evidence captured at decision time.

![Actual WPF decision inspection anchored to a selected candle](docs/assets/decision-evidence.png)

### 3. Deterministic tick replay & limit-order matching

A WPF capture surface bound to the **compiled `MainViewModel`** shows real output from `samples/market-replay-demo.csv`: three source-ordered ticks, three runtime orders, and three matcher executions. *(Note: the shipping `MainWindow` currently hosts the historical chart view, so this image illustrates the compiled tick-matching presentation model rather than a separate shipping window.)*

![WPF capture surface bound to the compiled tick replay view model](docs/assets/tick-replay-matching.png)

## What the lab does

| Slice | Implemented behavior |
| --- | --- |
| Historical data & charts | CSV and Binance historical bar sources; fixed-time aggregation, resampling, and UTC calendar bars; WPF candlesticks and volume, time navigation, SMA overlays and markers; SMA, EMA, and RSI calculations. |
| Strategies, evidence & accounting | Buy-and-Hold and SMA Crossover; decisions with immutable rule/parameter/indicator/condition evidence; next-Bar-Open execution; long-only portfolio, fee and slippage costs, equity curve, return, drawdown, and trade metrics. |
| Tick replay & matching core | Strict UTF-8 CSV loading; a Core-owned virtual UTC clock; explicit step, elapsed advance, speed, pause, and resume; caller-ordered tick-volume limit matching; partial/full fills; cancellation; immutable executions and active-order snapshots. |
| Run handling & export | Playback controls, record inspection, strategy comparison, and ZIP snapshot export. |

The historical screenshot uses tracked **simulated** BTCUSDT bars. Its displayed result is a demonstration of deterministic accounting, not an investment claim.

## Architecture and replay pipeline

```mermaid
flowchart LR
  A["Market data sources<br/>CSV / historical bars"] --> B["Core virtual-clock replay<br/>ticks or OHLCV bars"]
  B --> C["Strategy + immutable<br/>decision evidence"]
  B --> D["Limit-order matcher"]
  C --> E["Portfolio + fees<br/>equity / drawdown"]
  D --> E
  C --> F["WPF charts and inspection"]
  E --> F
```

`MarketReplayLab.Core` owns domain contracts, rules, replay, strategies, and portfolio state. `MarketReplayLab.Infrastructure` supplies CSV, network, and ZIP adapters. `MarketReplayLab.Wpf` uses MVVM bindings and commands. The Core receives time and data explicitly; it does not read the wall clock or depend on WPF.

## AI-agent engineering loop

```mermaid
flowchart LR
  A["Spec + invariants"] --> B["RED test"]
  B --> C["Minimal GREEN"]
  C --> D["scripts\\verify.cmd<br/>Debug build + tests"]
  D --> E["Read-only diff review"]
  E --> F["Release build + GUI verification"]
  F --> A
```

The agent working agreement requires a reproducing test before a bug fix, no weakened assertions, Debug and Release builds, tests, `scripts\verify.cmd`, and `git diff --check` before a batch is complete. This showcase batch changes documentation and image assets only. The verifier passed all 617 tests.

### Development evolution

| Stage | Demonstrated milestone | Test evidence available for this showcase |
| --- | --- | --- |
| Day 1: Tick Contract | Immutable normalized ticks and format-neutral market-data port | Historical stage; count not rerun independently |
| MVP Release Candidate | Deterministic tick replay, matching, staged orders, and WPF presentation model | Historical stage; count not rerun independently |
| Historical Strategy & Chart Lab | OHLCV replay, indicators, strategy evidence, portfolio, equity, export | **617/617 tests PASS; 0 warnings; 0 errors; FINAL PASS** |

## Run locally

1. Install Visual Studio 2019 and the .NET Framework 4.8 Developer Pack.
2. Open `MarketReplayLab.sln` and build `Debug | Any CPU`.
3. Run `MarketReplayLab.Wpf`. Choose the simulated historical example, load it, select SMA Crossover, and start replay.
4. For the tick contract and matching scenario, use `samples/market-replay-demo.csv` with the steps in [DEMO_GUIDE.md](DEMO_GUIDE.md).

```bat
scripts\build.cmd
scripts\build.cmd Release
scripts\test.cmd
scripts\verify.cmd
```

The solution has no NuGet package dependencies. `verify.cmd` builds Debug, runs MSTest, checks Git whitespace, and rejects version-control-visible build artifacts. A Release build is a separate required batch check.
