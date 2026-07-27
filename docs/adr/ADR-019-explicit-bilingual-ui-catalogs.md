# ADR-019: Use explicit bilingual UI catalogs resolved at application startup

Status: Accepted

## Context

CurveAlign v0.3.4 adds a complete English interface while preserving Simplified Chinese.
Runtime language replacement would require rebuilding a stateful `MainWindow` that can
own active Qt workers, result columns, confirmation requests, and hardware restoration
status. Scattered inline conditionals would make safety prompts and error messages easy
to omit in one language.

The product is distributed as a single executable and does not require translators or
external locale files at runtime.

## Decision

- Keep explicit, source-controlled English and Simplified Chinese dictionaries with one
  identical key set.
- Resolve the effective language before constructing `MainWindow`.
- Support three persisted preferences: follow system, Simplified Chinese, and English.
- Treat a Qt system locale whose language is Chinese as Simplified Chinese; use English
  for every other system language.
- Give an explicit user preference priority over system detection.
- Apply a changed preference on the next launch instead of rebuilding the active window.
- Pass the resolved language into the main window, table model, and every product dialog.
- Keep stable report/log identifiers in English and localize only user-facing display
  strings.
- Embed both `CHANGELOG.md` and `CHANGELOG.en.md`, selecting the one that matches the
  active UI language.
- Test catalog key parity, language resolution, persistence, and representative full UI
  construction.

## Consequences

Language behavior is deterministic for an entire process lifetime and cannot destroy
active hardware state. New UI text must be added to both dictionaries, which intentionally
creates a reviewable duplication cost. Changing language requires one restart. Reports
remain machine-readable across UI languages.
