# ARCA · 开发记录 / Development log

按提交的依赖顺序排列。合并点同时保留两条开发路径。日期采用原作者时区，版本列对应迁入的发布标签。

The rows follow commit ancestry. Dates use the original author’s local time. Release tags identify the matching archive snapshot.

| 日期 / Date | 版本 / Tag | 修改 / Change |
|---|---|---|
| 2026-07-23 |  | Initialize CurveAlign phase 0 |
| 2026-07-23 |  | Add Phase 0 hardware diagnostics |
| 2026-07-23 |  | Validate motherboard Vcore under all-thread light load |
| 2026-07-23 |  | Add Windows SMU read-only prerequisites |
| 2026-07-23 |  | Validate staggered all-thread light load |
| 2026-07-23 |  | Record user-confirmed core ranking |
| 2026-07-23 |  | Close Phase 0 hardware diagnostics |
| 2026-07-24 |  | Complete CurveAlign v0.1 desktop workflow |
| 2026-07-24 | `arca/v0.1.0` | Localize CurveAlign desktop UI in Chinese |
| 2026-07-24 | `arca/v0.1.1` | Make negative CO search floor configurable |
| 2026-07-24 | `arca/v0.1.2` | Select voltage reference from measured core baselines |
| 2026-07-24 | `arca/v0.1.3` | Add external workload mode |
| 2026-07-24 | `arca/v0.1.4` | Refresh reference for every CO candidate |
| 2026-07-24 | `arca/v0.1.5` | Speed up alignment and simplify the UI |
| 2026-07-24 | `arca/v0.1.6` | Stabilize voltage estimates and show live CO layouts |
| 2026-07-24 | `arca/v0.1.7` | Lock one reference voltage for the full run |
| 2026-07-24 | `arca/v0.1.8` | Add measured ranking and normalize final results |
| 2026-07-25 | `arca/v0.1.9` | Add target voltage CO profiles |
| 2026-07-25 | `arca/v0.1.10` | Fix target voltage test layouts |
| 2026-07-25 | `arca/v0.1.11` | Accelerate target voltage profiles |
| 2026-07-26 |  | Complete project documentation and architecture guide |
| 2026-07-26 | `arca/v0.1.12` | Bundle hardware components and simplify startup |
| 2026-07-26 | `arca/v0.1.13` | Add sampling presets elevation and runtime timer |
| 2026-07-26 | `arca/v0.1.14` | Simplify advanced sampling and CO controls |
| 2026-07-26 | `arca/v0.1.15` | Replace duty-cycle load with AVX2 memory workload |
| 2026-07-26 | `arca/v0.1.16` | Rate-limit the AVX2 all-thread workload |
| 2026-07-26 | `arca/v0.1.17` | Fix intermittent UI control locking |
| 2026-07-26 | `arca/v0.1.18` | Keep continuous load from starving sensor sampling |
| 2026-07-26 | `arca/v0.1.19` | Lighten continuous workload and simplify its UI |
| 2026-07-26 | `arca/v0.2.0` | release: CurveAlign v0.2.0 UI refresh |
| 2026-07-26 | `arca/v0.2.1` | release: build v0.2.1 as a single executable |
| 2026-07-26 | `arca/v0.2.2` | release: remove cross-version settings migration |
| 2026-07-26 | `arca/v0.2.3` | release: package CurveAlign v0.2.3 |
| 2026-07-26 | `arca/v0.2.4` | fix: preserve measured-ranking search acceleration |
| 2026-07-26 | `arca/v0.2.5` | fix: honor measured-ranking acceleration checkbox |
| 2026-07-26 | `arca/v0.2.6` | fix: show default voltage profile as voltage only |
| 2026-07-26 |  | docs: align v0.2.6 documentation with product behavior |
| 2026-07-27 | `arca/v0.2.7` | fix: hide Windows helper console windows |
| 2026-07-27 | `arca/v0.3.0` | feat: adopt Arca SMU backend for v0.3.0 |
| 2026-07-27 | `arca/v0.3.1` | feat: add session-scoped FMax control for v0.3.1 |
| 2026-07-27 | `arca/v0.3.2` | feat: add legacy SMU compatibility for v0.3.2 |
| 2026-07-27 | `arca/v0.3.3` | feat: improve hardware compatibility for v0.3.3 |
| 2026-07-27 |  | ci: preserve pinned third-party file hashes |
| 2026-07-27 |  | ci: update GitHub Actions runtimes |
| 2026-07-27 | `arca/v0.3.4` | feat: redesign bilingual UI for v0.3.4 |
| 2026-07-27 |  | docs: complete project documentation and architecture |
| 2026-07-27 | `arca/v0.4.0` | feat: migrate CurveAlign to C# for v0.4.0 |
| 2026-07-27 |  | ci: publish v0.4.0 release |
| 2026-07-27 |  | ci: add explicit release trigger |
| 2026-07-27 |  | ci: expose release workflow progress |
| 2026-07-27 |  | ci: capture release build diagnostics |
| 2026-07-27 |  | fix: support PowerShell 7 release builds |
| 2026-07-27 |  | ci: finalize reusable release workflow |
| 2026-07-28 | `arca/v0.4.1` | release: CurveAlign v0.4.1 |
| 2026-07-28 | `arca/v0.4.2` | release: CurveAlign v0.4.2 |
| 2026-07-28 | `arca/v0.4.3` | release: CurveAlign v0.4.3 |
| 2026-07-29 | `arca/v0.5.0` | release: CurveAlign v0.5.0 |
| 2026-07-29 | `arca/v0.5.1` | release: CurveAlign v0.5.1 |
| 2026-07-29 | `arca/v0.5.2` | release: CurveAlign v0.5.2 |
| 2026-07-29 | `arca/v0.5.3` | release: CurveAlign v0.5.3 |
| 2026-07-29 |  | release: CurveAlign v0.5.4 |
| 2026-07-29 | `arca/v0.5.4` | test: make CCD labels locale-independent |
| 2026-07-29 | `arca/v0.5.5` | release: CurveAlign v0.5.5 |
| 2026-07-29 |  | docs: update v0.5.5 documentation |
| 2026-07-29 |  | docs: refresh current product overview |
| 2026-07-30 |  | Add opt-in telemetry and version metadata |
| 2026-07-30 |  | fix telemetry receipt formatting |
| 2026-07-30 |  | Merge desktop telemetry work |
| 2026-07-30 |  | release: prepare CurveAlign v0.6.0 |
| 2026-07-30 |  | fix: preserve release privacy notice bytes |
| 2026-07-30 |  | feat: record hardware measurements across the frequency sweep |
| 2026-07-30 |  | fix: include release workflow in staged builds |
| 2026-07-30 |  | perf: reuse fixed alignment during contribution sweep |
| 2026-07-30 |  | fix: continue startup without a second launch after confirmation |
| 2026-07-30 |  | docs: finalize v0.6.0 release notes |
| 2026-07-31 | `arca/v0.6.0` | docs: clarify v0.6.0 hardware validation scope |
| 2026-07-31 |  | release: prepare v0.6.1 |
| 2026-08-01 |  | release: rebuild v0.6.1 with Arca SMU 0.3.3 |
| 2026-08-01 | `arca/v0.6.1` | fix: recover from rejected sample submissions |
| 2026-08-01 |  | release: prepare v0.6.2 |
| 2026-08-01 |  | fix: tolerate duplicate SMU Vcore timestamps |
| 2026-08-01 | `arca/v0.6.2` | release: finalize v0.6.2 timestamp hotfix |
| 2026-08-01 |  | release: publish cloud-authoritative v0.7.0 |
| 2026-08-01 |  | test: make UI assertions locale independent |
| 2026-08-02 |  | release: finalize verified v0.7.0 desktop update |
| 2026-08-02 |  | test: make source summary checks locale independent |
| 2026-08-02 |  | style: satisfy CI formatting checks |
| 2026-08-02 |  | fix: refine 0.7.0 result management and defaults |
| 2026-08-02 |  | test: keep screenshot previews offline |
| 2026-08-02 |  | test: make deletion confirmation locale independent |
| 2026-08-02 | `arca/v0.7.0` | fix: restore user control over result application |
| 2026-08-03 |  | release: prepare CurveAlign 0.7.1 |
| 2026-08-05 |  | fix: parse Arca 0.3.5 verified CO write acknowledgements |
| 2026-08-05 |  | docs: record v0.7.1 hotfix re-release |
| 2026-08-05 |  | docs: note public download site hotfix replacement |
| 2026-08-05 | `arca/v0.7.1` | fix: fall back to classic NUMA query on Windows 10 |
| 2026-08-08 |  | feat: add distributed calculation routing |
| 2026-08-08 |  | Merge distributed nodes |
| 2026-08-08 |  | fix: accept historical calculation terminal messages |
| 2026-08-08 |  | Merge terminal message compatibility |
| 2026-08-09 |  | feat: add a compact desktop view and a scrollable result summary |
| 2026-08-09 |  | Merge compact desktop layout |
| 2026-08-09 |  | Open the results editor from compact view |
| 2026-08-09 | `arca/v0.7.2` | Merge compact apply results |
| 2026-08-09 |  | feat: remove Dry Run in v0.7.3 |
| 2026-08-09 |  | Merge remove dry run |
| 2026-08-09 |  | feat: add silicon quality curves |
| 2026-08-10 |  | feat: add v0.7.3 stability tools and release assets |
| 2026-08-10 |  | fix: make release checks line-ending safe |
| 2026-08-10 |  | fix: normalize source fixtures across platforms |
| 2026-08-10 |  | Merge heavy load |
| 2026-08-11 |  | test: retain critical client safety scenarios |
| 2026-08-11 |  | Merge minimal critical tests |
| 2026-08-11 |  | feat: add device tuning curves |
| 2026-08-11 |  | docs: include tuning curves in v0.7.3 notes |
| 2026-08-11 | `arca/v0.7.3` | Merge device tuning curves |
| 2026-08-12 |  | feat: add tuning checkup |
| 2026-08-12 | `arca/v0.8.0` | Merge tuning checkup |
