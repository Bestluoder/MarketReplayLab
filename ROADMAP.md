# Roadmap

## MVP release candidate — complete

The deterministic desktop vertical slice is complete and packaged as an MVP release candidate. Completed capabilities are:

1. Immutable, validated UTC `MarketTick` values and a format-neutral market-data port.
2. Strict UTF-8 CSV v1 loading with ordered, read-only snapshots and actionable diagnostics.
3. A deterministic replay state machine with explicit virtual time, exact decimal speed scaling, partition-invariant elapsed handling, and canonical terminal time.
4. Validated mutable limit orders with partial/full fills, cancellation, terminal protection, and quantity invariants.
5. Deterministic caller-ordered tick-volume matching and immutable execution results.
6. Replay/matching session composition and fresh source-to-session construction.
7. A WPF MVVM dashboard with Load, automatic Play, Pause/Resume, Step, Advance, and Apply Speed.
8. Staged order templates for the next Load and fresh runtime orders per successful Load.
9. Read-only emitted-tick, active-order, and execution presentation without sorting or aggregation.
10. Eligible current-session order cancellation delegated to the Core aggregate.
11. A tracked deterministic demo CSV, production-path MVP acceptance test, and reproducible demo guide.

The remaining MVP release gates are a user-run demo following `DEMO_GUIDE.md` and an independent final Reviewer/fast-forward merge gate. They validate presentation and integration; they are not missing product features.

## Future / optional

These items are explicitly outside the completed MVP and are not prerequisites for its release candidate:

- Positions, average cost, and realized/unrealized P&L
- Risk management rules
- Session persistence and recovery
- Export and reporting
- Live market data
- Broker integration
- Order replacement/editing, cancel-all, and undo
- Background or asynchronous workflows
- Installer, auto-updater, logging framework, and telemetry

Any future item must be planned as its own bounded batch with independent acceptance criteria and must preserve the existing dependency direction.
