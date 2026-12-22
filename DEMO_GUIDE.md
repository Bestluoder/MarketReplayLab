# MarketReplayLab MVP Demo Guide

This guide demonstrates the completed deterministic CSV-to-replay-to-matching vertical slice. It uses only the tracked sample at [`samples/market-replay-demo.csv`](samples/market-replay-demo.csv) and existing WPF controls.

## Environment

- Visual Studio 2019
- .NET Framework 4.8 Developer Pack
- `MarketReplayLab.Wpf` selected as the startup project
- Solution configuration `Debug | Any CPU`

## Start the application

1. Open `MarketReplayLab.sln` in Visual Studio 2019.
2. Set `MarketReplayLab.Wpf` as the startup project.
3. Select `Debug | Any CPU` and choose **Rebuild Solution**.
4. Start the WPF application.
5. Locate `samples\market-replay-demo.csv` beneath the repository root. In the application's **CSV path** field, enter the actual path to that file in your local clone. The repository-relative location is always:

   ```text
   samples\market-replay-demo.csv
   ```

## Stage the demo orders

Add these orders in exactly this sequence. After entering each row, select the stated Side and click **Add Order**.

| Order ID | Symbol | Side | Limit Price | Quantity |
| --- | --- | --- | ---: | ---: |
| `DEMO-BUY-AAPL` | AAPL | Buy | 100 | 100 |
| `DEMO-SELL-MSFT` | MSFT | Sell | 200 | 25 |
| `DEMO-NO-FILL` | MSFT | Buy | 199 | 10 |

The staging grid is explicitly **Orders for next Load**. Adding or removing a staged template does not alter a session that is already loaded.

## Run the automatic replay

1. Confirm the three staged rows are in the order above.
2. Enter the demo CSV path and click **Load**. The new runtime orders should all be Submitted; no tick or execution is emitted by Load.
3. Enter `1` or `2` in **Speed multiplier**, then click **Apply Speed**.
4. Click **Play**.
5. Observe the three tabs:
   - **Emitted Ticks** appends the source rows in CSV order.
   - **Active Orders** changes `DEMO-BUY-AAPL` from PartiallyFilled to Filled, then fills `DEMO-SELL-MSFT`.
   - **Executions** appends Core-produced executions without sorting, aggregation, or deduplication.
6. When State becomes Completed, select `DEMO-NO-FILL` in **Active Orders** and click **Cancel Selected Order**. Its status becomes Cancelled without adding an execution.
7. Click **Load** again. The emitted ticks and executions clear, and fresh runtime orders appear as Submitted. The staged templates remain available for this new Load.

## Expected ticks

| Sequence | Timestamp UTC | Symbol | Price | Volume |
| ---: | --- | --- | ---: | ---: |
| 1 | `2026-09-14T01:30:00.0000000+00:00` | AAPL | 100 | 40 |
| 2 | `2026-09-14T01:30:01.0000000+00:00` | AAPL | 99 | 60 |
| 3 | `2026-09-14T01:30:02.0000000+00:00` | MSFT | 200 | 25 |

## Expected executions

| Sequence | Order ID | Symbol | Side | Execution Price | Executed Quantity | Timestamp UTC |
| ---: | --- | --- | --- | ---: | ---: | --- |
| 1 | `DEMO-BUY-AAPL` | AAPL | Buy | 100 | 40 | `2026-09-14T01:30:00.0000000+00:00` |
| 2 | `DEMO-BUY-AAPL` | AAPL | Buy | 99 | 60 | `2026-09-14T01:30:01.0000000+00:00` |
| 3 | `DEMO-SELL-MSFT` | MSFT | Sell | 200 | 25 | `2026-09-14T01:30:02.0000000+00:00` |

## Expected final state

Before cancelling the remaining order:

| Order ID | Status | Filled | Remaining |
| --- | --- | ---: | ---: |
| `DEMO-BUY-AAPL` | Filled | 100 | 0 |
| `DEMO-SELL-MSFT` | Filled | 25 | 0 |
| `DEMO-NO-FILL` | Submitted | 0 | 10 |

- Replay State: Completed
- Total / Emitted / Remaining ticks: `3 / 3 / 0`
- Current: `MSFT / 200`
- Terminal Virtual UTC: `2026-09-14T01:30:02.0000000+00:00`
- After **Cancel Selected Order**, `DEMO-NO-FILL` is Cancelled with Filled `0`, Remaining `10`, and the execution count remains `3`.

## Other replay controls

- **Pause / Play**: Pause settles pending monotonic elapsed; Play resumes from a new origin, so paused duration is excluded.
- **Step**: while Playing, advances one source tick through the same replay and matching session.
- **Advance**: while Playing, applies the non-negative invariant `TimeSpan` in **Elapsed**, such as `00:00:01`.
- **Apply Speed**: changes only future elapsed scaling. While Playing, pending elapsed is first settled under the old speed.

For a controlled manual demonstration, Reload, choose a slow speed such as `0.1`, click Play, and then use Step or Advance before automatic playback reaches the later timestamps.

## Safe error demonstrations

- A missing CSV path displays an error and preserves the existing session and rows.
- A malformed CSV reports its physical line and field; CSV v1 intentionally rejects quoted fields, comments, blank data rows, and the wrong column count.
- Invalid order input is rejected through the existing Core `LimitOrder` validation contract.
- Candidate Load failure does not partially replace the current session, active orders, executions, emitted ticks, or timing state.

## Architecture to explain

```text
WPF presentation and composition
├─→ Core abstractions, replay session, matching, and order state
└─→ Infrastructure CSV adapter
      └─→ Core market-data port
```

- Core knows nothing about CSV paths or WPF.
- Infrastructure depends on Core and supplies the strict CSV v1 adapter.
- WPF depends on Core and Infrastructure and coordinates them through MVVM commands.
- Core exclusively owns virtual time, due ticks, speed scaling, matching, executions, and order state.
- The WPF `DispatcherTimer` supplies UI-thread pulses; `Stopwatch` measures monotonic elapsed, which is passed unchanged to Core.
- The application is an in-memory, single-threaded desktop demonstration. It has no persistence, live market feed, broker integration, positions, P&L, export, or order replacement.
