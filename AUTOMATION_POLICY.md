# Automation Policy

## Allowed autonomous work

An agent may make low-risk changes that are directly required by the active bounded batch: create or edit repository-owned source, project, test, documentation, and local automation files; restore declared dependencies; build; test; inspect Git state; and correct in-scope failures found by those checks.

## Stop conditions

Stop and ask before changing the technical direction, target framework, architecture boundary, public scope, or large dependency footprint; modifying anything outside this repository; touching unknown user files; changing machine-wide configuration; or continuing without required development tools.

## Build and test repair loop

When a build or test fails, preserve the diagnostic output, identify the smallest in-scope cause, add or retain a meaningful regression assertion when applicable, make the minimal correction, and rerun the affected check plus the full verification gate. Never reinterpret a failed or zero-test run as success.

## Review gate

A reviewer checks correctness, bounded scope, architectural direction, test value and failure behavior, and Visual Studio 2019/.NET Framework 4.8 compatibility. Integration is allowed only after all applicable checks pass.

## Git safety and integration

- Destructive Git operations are prohibited.
- Never use `git reset --hard` to overwrite changes.
- Future feature batches use an independent branch or worktree and integrate only after verification succeeds.
- Day 0 is the empty repository's initial baseline, so it alone may create the first commit directly on `master`.
