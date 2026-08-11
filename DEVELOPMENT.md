# Cloud · 开发记录 / Development log

按提交的依赖顺序排列。合并点同时保留两条开发路径。日期采用原作者时区，版本列对应迁入的发布标签。

The rows follow commit ancestry. Dates use the original author’s local time. Release tags identify the matching archive snapshot.

| 日期 / Date | 版本 / Tag | 修改 / Change |
|---|---|---|
| 2026-07-29 |  | chore: initialize CurveAlign Cloud |
| 2026-07-30 |  | build cloud platform and secure admin login |
| 2026-07-30 |  | make admin dashboard client-version agnostic |
| 2026-07-30 |  | add device telemetry management |
| 2026-07-30 |  | support public 0.6 telemetry uploads |
| 2026-07-30 |  | preserve ranking samples and bound decompression |
| 2026-07-30 |  | secure device telemetry and admin controls |
| 2026-07-30 |  | Merge cloud platform admin login |
| 2026-07-30 |  | feat: collect hardware research measurements |
| 2026-07-30 |  | fix: enforce fixed contribution layouts |
| 2026-07-31 |  | feat: collect blocking diagnostics and separate protocol versions |
| 2026-08-01 |  | fix: distinguish hardware and active thread topology |
| 2026-08-01 |  | feat: redesign administration workspace |
| 2026-08-01 |  | fix: validate the SMU backend against the client release |
| 2026-08-01 |  | fix: preserve compatibility with earlier request formats |
| 2026-08-01 |  | feat: add filters for measurement submissions and offset deltas |
| 2026-08-01 |  | fix: raise upload rate limit for contribution sweeps |
| 2026-08-01 |  | feat: add cloud-authoritative calculation protocol v2 |
| 2026-08-02 |  | feat: refocus admin console on protocol v2 |
| 2026-08-02 |  | feat: separate and analyze protocol v2 contributions |
| 2026-08-02 |  | refine admin dashboard navigation and version scope |
| 2026-08-02 |  | fix: stabilize cloud configuration display and FMax |
| 2026-08-03 |  | release: prepare cloud services for CurveAlign 0.7.1 |
| 2026-08-06 |  | refactor: extract admin SPA infrastructure modules (phase 1) |
| 2026-08-06 |  | refactor: registry-driven admin shell (phase 2a) |
| 2026-08-06 |  | refactor: extract tables and detail shared modules (phase 2b) |
| 2026-08-06 |  | refactor: extract calculations view module (phase 2b) |
| 2026-08-06 |  | refactor: extract contributions view module (phase 2b) |
| 2026-08-06 |  | refactor: extract legacy sessions view module (phase 2b) |
| 2026-08-06 |  | refactor: extract research view module (phase 2b) |
| 2026-08-06 |  | refactor: extract devices view module (phase 2b) |
| 2026-08-06 |  | refactor: extract versions view module (phase 2b) |
| 2026-08-06 |  | refactor: extract version scope view module (phase 2b) |
| 2026-08-06 |  | refactor: extract dashboard view module and finalize app.js entrypoint (phase 2b) |
| 2026-08-06 |  | test: cover view registry integrity (phase 2c) |
| 2026-08-06 |  | refactor: relocate admin route registrations (phase 3) |
| 2026-08-06 |  | docs: record admin SPA refactor and module map (phase 4) |
| 2026-08-06 |  | merge: modularize the dashboard and view registry |
| 2026-08-06 |  | refactor: remove legacy (≤0.6.x) data UI from admin console |
| 2026-08-06 |  | merge: retire legacy data views |
| 2026-08-07 |  | feat: auto-refresh live admin views |
| 2026-08-07 |  | merge: auto-refresh live views |
| 2026-08-07 |  | feat: server-managed calculation protocol profiles and FMax catalog |
| 2026-08-07 |  | merge: calculation protocol management (profiles, FMax catalog, admin view) |
| 2026-08-07 |  | Fix parallel database initialization deadlocks |
| 2026-08-07 |  | merge: serialize database initialization under the advisory lock |
| 2026-08-07 |  | feat: admin system status card |
| 2026-08-07 |  | merge: admin system status card (db, memory, disk, uptime) |
| 2026-08-07 |  | feat: redesign the dashboard and navigation |
| 2026-08-07 |  | merge: update the dashboard layout and charts |
| 2026-08-08 |  | feat: operations center (backups, retention cleanup, alerts) |
| 2026-08-08 |  | merge: operations center, alerts, retention cleanup |
| 2026-08-08 |  | fix: make backup dumps readable by the unprivileged api container |
| 2026-08-08 |  | fix: detect invalid results inside configurations array |
| 2026-08-08 |  | feat: add distributed compute nodes |
| 2026-08-08 |  | ci: surface detailed test failures |
| 2026-08-08 |  | fix: harden node callback timing and migration idempotency |
| 2026-08-08 |  | fix: normalize PostgreSQL assignment timestamps |
| 2026-08-08 |  | fix: canonicalize node callback context |
| 2026-08-08 |  | feat: release distributed compute nodes |
| 2026-08-08 |  | fix: surface integrated hardware uploads |
| 2026-08-08 |  | Merge terminal upload admin |
| 2026-08-09 |  | Fix expired assignment resume |
| 2026-08-09 | `cloud/v0.7.2` | Merge expired assignment resume |
| 2026-08-09 |  | feat: require hardware calculations for v0.7.3 |
| 2026-08-09 |  | Merge remove dry run |
| 2026-08-09 |  | feat: serve verified silicon quality curves |
| 2026-08-10 |  | test: make silicon quality PostgreSQL checks deterministic |
| 2026-08-10 | `cloud/v0.7.3` | Merge silicon quality curve validation |
| 2026-08-10 |  | fix: cancel stalled evidence sessions |
| 2026-08-10 |  | test: align timeout fixtures with deadline policy |
| 2026-08-10 |  | test: remove unstable deadline scalar case |
| 2026-08-10 | `cloud/v0.7.4` | Merge evidence timeout |
| 2026-08-11 |  | test: retain critical Cloud disaster boundaries |
| 2026-08-11 |  | ci: make test budget check portable |
| 2026-08-11 |  | Merge minimal critical tests |
| 2026-08-11 |  | ci: scope payload equality guard to test-only changes |
| 2026-08-11 |  | Merge cloud CI product payload guard |
| 2026-08-11 |  | feat: add signed device tuning curves |
| 2026-08-11 | `cloud/v0.7.5` | Merge device tuning curves |
| 2026-08-12 |  | feat: add tuning checkups |
| 2026-08-12 |  | Merge tuning checkup |
| 2026-08-12 |  | fix: preserve heavy-load steady-state evidence |
| 2026-08-12 |  | Merge steady state validation |
| 2026-08-12 |  | fix: accept conservative steady-state claims |
| 2026-08-12 | `cloud/v0.8.0` | Merge conservative steady claim |
