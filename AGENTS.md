# Agent Working Agreement

- Handle exactly one bounded batch per iteration; do not begin the next roadmap item automatically.
- Before editing, confirm the repository root and inspect `git status`.
- Preserve unknown files and user modifications. Stop when safe ownership or intent cannot be established.
- Put domain models, business rules, state machines, and service abstractions only in `MarketReplayLab.Core`.
- Put external I/O and concrete data-access adapters in `MarketReplayLab.Infrastructure`.
- Build WPF behavior with MVVM, binding, and `ICommand`; keep business logic out of code-behind.
- Before fixing a bug, create or confirm a test that reproduces it.
- Before completion, run Debug Build, Release Build, tests, `scripts\verify.cmd`, and `git diff --check`.
- Never skip tests, weaken assertions, hide failures, or report an unexecuted check as PASS.
- Do not change the .NET Framework target without explicit approval.
- Do not add large or unnecessary packages without explicit approval.
- End every bounded batch by updating `ROADMAP.md` or `LEARNING_LOG.md` with actual outcomes and the recommended next batch.
