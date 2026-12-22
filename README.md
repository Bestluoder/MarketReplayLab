# MarketReplayLab

MarketReplayLab is a learning-focused WPF desktop laboratory for demonstrating a deterministic market-replay and limit-order matching vertical slice. The MVP release candidate loads strict CSV market ticks, replays them on a Core-owned virtual clock, matches staged limit orders, presents executions and active-order state, and supports cancellation of eligible runtime orders.

## MVP release candidate

- Strict UTF-8 CSV v1 market-data loading with source-order preservation and line/field diagnostics.
- Deterministic replay with explicit virtual UTC time, decimal speed scaling, Pause/Resume, Step, and manual elapsed Advance.
- WPF automatic playback driven by Dispatcher-thread pulses and monotonic Stopwatch elapsed.
- Validated Buy/Sell limit orders, deterministic tick-volume matching, partial and full fills, immutable executions, and active-order snapshots.
- Staged templates for the next Load, fresh runtime orders on Reload, and cancellation of eligible current-session orders.
- Read-only, non-sortable Emitted Ticks, Active Orders, and Executions views.
- A tracked deterministic demo and a production-path release acceptance test.

## Quick Start

1. Install Visual Studio 2019 and the .NET Framework 4.8 Developer Pack.
2. Open `MarketReplayLab.sln` and select `Debug | Any CPU`.
3. Set `MarketReplayLab.Wpf` as the startup project and rebuild the solution.
4. Run the application and load [`samples/market-replay-demo.csv`](samples/market-replay-demo.csv).
5. Follow [`DEMO_GUIDE.md`](DEMO_GUIDE.md) to stage the three demo orders and verify the expected ticks, executions, final states, cancellation, and Reload behavior.

## Technology

- C# 7.3
- WPF
- .NET Framework 4.8
- Visual Studio 2019-compatible traditional MSBuild projects
- Visual Studio 2019 bundled MSTest assembly 10.0.0.0 (file version 16.0.32802.440), executed by VSTest Console 16.11.0
- `Debug | Any CPU` and `Release | Any CPU`

## Projects

- `MarketReplayLab.Core`: domain models, business rules, state machines, and service interfaces. It contains the `MarketTick` value contract, format-neutral `IMarketDataSource` port, deterministic `ReplayEngine`, `LimitOrder` aggregate, simplified `LimitOrderMatcher`, `ReplayMatchingSession`, and `ReplayMatchingSessionFactory`, and must remain independent of WPF and Infrastructure.
- `MarketReplayLab.Infrastructure`: CSV, future JSON, file-system, and external-data adapters. It references Core and contains the CSV v1 market-data source.
- `MarketReplayLab.Wpf`: WPF presentation layer. It references Core and Infrastructure; the CSV replay dashboard uses `MainViewModel`, binding, and `ICommand` with a minimal MainWindow code-behind.
- `MarketReplayLab.Tests`: MSTest coverage for Core, Infrastructure, and WPF presentation orchestration, including a production-path acceptance test against the tracked demo CSV.

Dependency direction:

```text
MarketReplayLab.Wpf -> MarketReplayLab.Core
MarketReplayLab.Wpf -> MarketReplayLab.Infrastructure
MarketReplayLab.Infrastructure -> MarketReplayLab.Core
MarketReplayLab.Tests -> MarketReplayLab.Core
MarketReplayLab.Tests -> MarketReplayLab.Infrastructure
MarketReplayLab.Tests -> MarketReplayLab.Wpf
```

No project may introduce a reverse or circular dependency.

## Build

Run from the repository root in Command Prompt or PowerShell:

```bat
scripts\build.cmd
scripts\build.cmd Release
```

The script finds Visual Studio 2019 MSBuild with `vswhere` and defaults to `Debug | Any CPU`. The solution has no NuGet package dependencies.

## Test

```bat
scripts\test.cmd
```

The test script builds the test project, locates Visual Studio 2019 VSTest, executes the test assembly, and rejects a run that discovers zero tests.

## Full verification

```bat
scripts\verify.cmd
```

`verify.cmd` checks the repository and required files, explicitly skips NuGet restore because no project has package dependencies, builds Debug, runs MSTest, performs Git whitespace checks, and rejects tracked or unignored build artifacts. It prints `FINAL PASS` only if every stage succeeds.

## MVP boundary

The completed MVP is an in-memory, single-threaded desktop demonstration. Core remains deterministic: it never reads the system clock, schedules work, or depends on WPF or Infrastructure. Tests supply explicit elapsed values or controlled timing seams, and the release acceptance test drives the tracked demo through the real CSV adapter, session factory, replay engine, matcher, orders, batches, and executions.

The MVP deliberately has no database or persistence, export, live market connection, broker integration, positions, realized or unrealized P&L, risk manager, order replacement/editing, background worker, telemetry, installer, or auto-updater. CSV v1 is intentionally strict and does not support quoted fields, embedded commas, comments, escaping, streaming, or partial results.

### MarketTick contract

`MarketReplayLab.Core.MarketData.MarketTick` is an immutable, sealed value object containing a normalized symbol, UTC `DateTimeOffset`, positive decimal price, and non-negative long volume. Symbols are trimmed and normalized with invariant uppercase. Equality and hash codes use all four normalized values. Zero volume is valid for a price observation without traded volume.

### Market-data source contract and CSV v1

`MarketReplayLab.Core.MarketData.IMarketDataSource` returns a complete, validated, source-ordered `IReadOnlyList<MarketTick>` snapshot. Core knows nothing about CSV, paths, or file-system APIs. `MarketReplayLab.Infrastructure.MarketData.CsvMarketDataSource` is the synchronous file adapter; each `Load()` rereads the configured file and returns an independent read-only snapshot.

CSV v1 uses exactly this header and field order:

```csv
TimestampUtc,Symbol,Price,Volume
2026-09-14T01:30:00.0000000+00:00,AAPL,229.15,100
```

Header names are trimmed and compared case-insensitively. Data fields are trimmed; timestamps use ISO-8601 round-trip parsing, and timestamps and numbers use invariant culture. Rows remain in file order and normalized UTC timestamps must be non-decreasing. Only strict UTF-8 is accepted, with or without the UTF-8 BOM; UTF-16, UTF-32, malformed UTF-8, and replacement fallback are rejected. Both LF and CRLF are supported. This deliberately strict version does not support quoted fields, embedded commas, comments, escaping, streaming, or partial results.

### Deterministic replay core

`MarketReplayLab.Core.Replay.ReplayEngine` accepts an already validated `IReadOnlyList<MarketTick>`, takes a defensive ordered snapshot, and advances exactly one tick per explicit `TryAdvance()` call. Its lifecycle is `Ready`, `Playing`, `Paused`, and `Completed`; `Reset()` replays the same snapshot from the beginning. CSV loading remains separate from replay behavior.

The engine is a deterministic, single-threaded domain object. It does not read system time or use a timer, scheduler, background thread, callback, or UI dependency. `Advance(elapsed)` receives elapsed time explicitly from the caller; the Core does not schedule calls or observe real time.

Its virtual UTC time starts at the first tick timestamp (or `null` for an empty snapshot), and speed defaults to `1m`. `SetSpeed()` accepts any positive decimal multiplier, affects only later `Advance()` calls, and neither moves time nor emits data by itself. Each decimal speed is treated as an exact coefficient/scale ratio; integer arithmetic with a common `10^28` denominator retains fractional TimeSpan-tick progress across calls and speed changes, so elapsed partitioning cannot change the result through decimal-product rounding. Every not-yet-emitted tick at or before the inclusive virtual-time boundary is returned in source order as a read-only batch. After `Play()`, `Advance(TimeSpan.Zero)` emits the first timestamp group without requiring a nonzero delay.

`Pause()` freezes virtual time; resuming with `Play()` counts only subsequently supplied elapsed time. When the final tick is emitted, `Completed` uses that tick's timestamp as the canonical terminal UTC time and discards excess elapsed time and fractional progress. Later `Advance()` calls are no-ops, so terminal time does not depend on elapsed partitioning. `Reset()` restores the first virtual timestamp and clears fractional progress while retaining the chosen speed and defensive snapshot. Manual `TryAdvance()` remains one-tick-at-a-time and uses the same terminal-time rule on its final tick. Timing overflow fails before any replay state is changed. Real-time UI scheduling and adapters are not part of Day 3B.

### Limit-order state machine

`MarketReplayLab.Core.Orders.LimitOrder` is a single-threaded mutable aggregate with reference identity. Its constructor requires a nonempty trimmed OrderId, a nonempty symbol normalized by trim and invariant uppercase (without character or length limits), a defined Buy/Sell side, a positive decimal limit price, and a positive long quantity. It begins Submitted with zero filled quantity.

`ApplyFill(fillQuantity)` applies a positive quantity, producing PartiallyFilled or Filled without overfill. `Cancel()` moves Submitted or PartiallyFilled to Cancelled, preserves filled and remaining quantities, and is idempotent once Cancelled. Filled and Cancelled are protected against later fills; Filled cannot be cancelled. In every state, `FilledQuantity + RemainingQuantity == Quantity`; failed operations leave all state unchanged. This aggregate records quantities only: matching, execution price, order book, persistence, and UI are not implemented here.

### Simplified deterministic limit-order matching

`MarketReplayLab.Core.Matching.LimitOrderMatcher.Match(tick, orders)` uses one `MarketTick` as a trade-tick liquidity observation and a caller-ordered snapshot of `LimitOrder` references. Matching Buy orders require `tick.Price <= LimitPrice`; Sell orders require `tick.Price >= LimitPrice`. Symbols compare ordinally, and Submitted or PartiallyFilled orders alone are eligible. Eligible Buy and Sell orders share the tick's one volume pool, allocated strictly in caller input order, without limit-price or OrderId sorting.

The matcher validates all inputs and duplicate OrderIds before planning quantities and then applies each planned fill through `LimitOrder.ApplyFill()`. Each fill creates an immutable `OrderExecution` with the order's ID, symbol, and side, plus the tick's exact decimal price, UTC timestamp, and allocated quantity. The result is an independent read-only execution snapshot; unfilled orders remain unchanged. The execution price is the tick price, not the limit price.

Matching the same tick again is **not idempotent**: it may fill the current RemainingQuantity again. A caller such as `ReplayMatchingSession` must deliver each emitted tick only once per run. This educational trade-tick liquidity model is not a real exchange order book, bid/ask quote engine, or price-time-priority matcher. Order persistence and UI are not implemented here.

### Replay matching session

`MarketReplayLab.Core.Replay.ReplayMatchingSession` accepts an already loaded `MarketTick` snapshot and caller-prioritized `LimitOrder` references. It owns one `ReplayEngine` and one `LimitOrderMatcher`, but exposes neither. The constructor reuses ReplayEngine tick validation and defensively snapshots the order-reference sequence after rejecting null orders and ordinally duplicate OrderIds. It does not clone or fill orders during construction.

`Play()`, `Pause()`, `SetSpeed()`, replay status/counts, and virtual UTC time retain the engine's behavior. `CancelOrder(orderId)` validates a nonblank ID, uses exact ordinal lookup against the current runtime-order snapshot, and delegates directly to that aggregate's existing `Cancel()` method. Submitted and PartiallyFilled orders become Cancelled, repeated cancellation is the aggregate's idempotent no-op, and Filled cancellation retains the aggregate's failure contract; cancellation never advances replay or creates an execution. Each due tick from `Advance(elapsed)` is sent to the matcher exactly once in source order; the matcher uses that tick's own volume and updates the original orders before processing the next tick. `TryAdvance(out batch)` emits and matches at most one tick; when replay cannot advance, it returns false with a null batch and performs no match. Both methods return independent, read-only `ReplayMatchBatch` snapshots of emitted ticks and immutable `OrderExecution` values, ordered by tick and then caller order.

This session intentionally has no public Reset/Restart or processed-tick registry. To replay a completed sequence as a new matching session, the caller must construct a new session and supply orders in the desired initial state. CSV loading, file selection, WPF composition, UI scheduling, persistence, and real-time observation remain outside this Core batch. The educational trade-tick liquidity model still is not a full exchange order book.

### Market-data source to replay-session composition

`MarketReplayLab.Core.Replay.ReplayMatchingSessionFactory` accepts Core's format-neutral `IMarketDataSource`. Its constructor only retains that source and does not load data. Each `Create(orders)` calls `Load()` exactly once and passes the resulting tick snapshot and original order references to a new `ReplayMatchingSession`. It does not cache results, auto-Play or match, clone or reset orders, or duplicate the session's input validation. Source and session exceptions propagate unchanged; failures do not fill orders.

Core therefore has no CSV or file-path dependency. The WPF composition root now supplies Infrastructure's `CsvMarketDataSource` to this factory; CSV path entry and presentation are handled outside Core. Separate sessions built with fresh orders are independent; deliberately reusing the same mutable `LimitOrder` references shares their current state.

### WPF CSV replay dashboard

The existing `MarketReplayLab.Wpf` application lets the user type a CSV path and Load it through `CsvMarketDataSource` and `ReplayMatchingSessionFactory`. Play starts automatic UI playback; Pause stops it, while Step still emits one tick and Advance still accepts an explicit elapsed value. Emitted MarketTicks appear in a read-only grid with UTC time, symbol, price, and volume. State, counts, Current, and virtual UTC time come directly from the session.

The `Orders for next Load` area creates immutable staged limit-order templates from Order ID, Symbol, Buy/Sell side, invariant decimal limit price, and invariant integer quantity. Add and Remove change only this staging list; they do not alter, pause, or restart the currently loaded session. Each Load snapshots the staged order sequence and constructs fresh runtime `LimitOrder` instances through the existing Core constructor before creating the candidate session. Replay fills therefore mutate only that Load's runtime orders: staged templates remain unchanged, and a later Load begins again with new Submitted orders even if the prior runtime orders were partially or fully filled. A failed Load preserves the existing session, rows, staging list, selection, and input fields.

The dashboard keeps those staged templates separate from the active session. `ActiveOrders` exposes only immutable WPF snapshots of the same runtime `LimitOrder` references supplied to the current session; it never exposes the mutable aggregates themselves. After each successful replay batch, the snapshots show the resulting Submitted, PartiallyFilled, or Filled state and exact filled/remaining quantities. `Executions` appends the immutable `OrderExecution` objects returned by `ReplayMatchBatch` directly in Core batch order, without sorting, aggregation, deduplication, or execution recalculation.

A successful Load replaces the active runtime-order set and clears the prior active snapshots, executions, and emitted ticks before showing the new Submitted state. Candidate Load failure preserves the current session, active snapshots, execution history, ticks, staging state, and Day 6B playback lifecycle. The three read-only runtime grids are grouped as Emitted Ticks, Active Orders, and Executions tabs.

The Active Orders tab can select and cancel an eligible order in the currently loaded runtime session. The command is enabled only for Submitted or PartiallyFilled snapshots, delegates through `ReplayMatchingSession.CancelOrder`, immediately rebuilds the immutable presentation snapshots, and clears the now-stale selection. Cancellation preserves any filled quantity and the quantity invariant, emits no synthetic execution, does not affect emitted ticks, replay state, virtual time, speed, or the Day 6B timer segment, and never changes the staged templates used by the next Load. Filled and Cancelled rows are disabled in the UI; the Core aggregate still retains idempotent repeated cancellation for an already Cancelled order.

Elapsed input uses an invariant `TimeSpan` such as `00:00:01`. Speed input is a positive invariant decimal using `.` as its decimal separator, such as `1.25`; changing speed affects later Advance calls only. Errors are displayed in the window, with CSV format line/field diagnostics. A failed reload keeps the previous session and displayed ticks; a successful reload replaces them without automatically playing.

Automatic playback uses a fixed 100-millisecond WPF `DispatcherTimer` only as a UI-thread pulse scheduler. A `Stopwatch` measures the actual monotonic time between segment boundaries, and that elapsed value is passed unchanged to `ReplayMatchingSession.Advance`; Core remains the only virtual-clock and speed-scaling owner. Pause settles pending elapsed before pausing, Resume begins a new segment that excludes paused duration, and a speed change settles elapsed under the old speed before starting the new-speed segment. Completion, successful reload, and window disposal stop and clean up the timer. A failed reload preserves an old Playing session and restarts it from a new monotonic origin without counting load duration.

There is no timer interval setting, background thread, `Task.Run`, async workflow, file watcher, order editing/replacement, cancel-all or undo-cancel UI, position or profit-and-loss panel, persistence, or live data. Staged orders remain inputs for the next Load, not live injection into the current session.
