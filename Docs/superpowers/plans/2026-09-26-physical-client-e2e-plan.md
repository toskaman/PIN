# Physical Firefall Client E2E Implementation Plan

> **For agentic workers:** Use `subagent-driven-development` or `executing-plans` task by task. Steps use checkboxes for tracking. Follow `AGENTS.md`: incremental delta backup of targeted existing files before edits, purge archives older than 90 days, and record location/files. Keep `research/` synchronized with measured evidence. Scope and authorization come from the user's explicit A-to-Z mission.

**Goal:** A reproducible full-content test pipeline that drives the real physical `FirefallClient.exe` and certifies build-specific client/server/historical parity.

**Architecture:** A process runner drives the actual client and local services; typed traces join Matrix v32/GSS v74 packets to `master.log`, client `console.log`, visuals, and persistence. A manifest freezes each feature denominator and its intended build; each scenario emits auditable evidence and a verdict.

**Tech Stack:** .NET 9 server/test projects; Python 3 orchestration; PowerShell launch; `Lib/AeroMessages` and existing protocol definitions; physical Firefall `prod-1962` PE/SDB; 0.7/0.8 artifacts for thumping/crafting.

**Design:** `docs/superpowers/specs/2026-09-26-physical-client-e2e-design.md`  
**Tracking:** `research/testing/PHYSICAL_E2E_EVIDENCE_LEDGER.md`  
**Current completion:** `OPEN`; no milestone below is represented as complete.

---

## File map and invariants

Existing first slice: `tools/physical_e2e/smoke.py` and `Tests/PhysicalE2E/test_smoke.py`. Add production units under `tools/physical_e2e/`: `manifest.py` (inventory), `cluster.py` (service lifecycle), `client.py` (physical process), `driver.py` (input and screenshots), `trace.py`/`decoder.py`/`parity.py` (causal evidence), `oracle.py` (build-specific expectations), `coverage.py` (denominator report), `fixtures.py` (disposable account/character reset), and `scenarios/*.yaml` (player actions). Put focused Python tests in `Tests/PhysicalE2E/`, and retain generated runs outside Git under `tools/physical_e2e/runs/<run_id>/`. Existing `Tests/DualLogAnalyzer/log_analyzer.py` may be retained for legacy entity-presence checks; change it only after preserving its behavior and writing stricter tests. Do not turn the synthetic `PcapReplayBotTests.cs` into a historical oracle.

Every manifest/scenario/verdict record has `feature_id`, `zone_id`, `source_version`, `exact_build_or_unknown`, `client_sha256`, `sdb_sha256`, `server_commit`, `oracle_ids`, `artifact_paths`, and a status. Failing, blocked, and unverified rows count against completion. Every reference URL must be verified, dated, and version-fingerprinted. Never publish auth secrets in logs or artifacts.

## Milestone 1 — Freeze identity and denominators

**Files:** create `tools/physical_e2e/manifest.py`, `Tests/PhysicalE2E/test_manifest.py`; update `research/testing/PHYSICAL_E2E_EVIDENCE_LEDGER.md` after measurement.

- [ ] Read `research/FIREFALL_VERSION_POLICY.md`, `research/BATTLEFRAME_MASTER_MATRIX.md`, `research/ALL_MISSION_REWARDS_SDB.md`, `research/ZONE_RESEARCH_MATRIX.md`, and all three `UdpHosts/GameServer/StaticDB/CustomData/spawners_zone*.json` files. Use runtime `E:/SteamLibrary/steamapps/common/Firefall/system/db/clientdb.sd2` (32,080,490 bytes; SHA-256 `DE6858FD1E3028CC887A87D71D2315DA4C74ED99FAA11CEC7AB09A7BBA60AD47` on 2026-09-26), not zero-byte repository SDB placeholders. Verify client/SDB hashes with `Get-FileHash -Algorithm SHA256 -LiteralPath <path>` on each run; record hashes, not binary copies.
- [ ] Write manifest tests that reject duplicate feature keys, untagged versions, missing source paths, or a denominator that silently drops rows. Verify counted baseline: 120/55 zone 448, 48/18 zone 162, 58/25 zone 1030, 226/98 combined per-file totals, 39 SDB zones, 16 frame entries, 563 SDB missions, 278 playable catalogue entries. Treat different count as a changed fixture requiring review, not automatic failure of future game data.
- [ ] Generate rows for dynamic spawns, mission objective nodes, actions, events, vehicles, items and perks from source records. Mark unsupported classifications `UNVERIFIED` with reason. An older LootRoller addon names Amazon as `ZONE_1049`; treat this as a lead until exact `prod-1962` client/SDB and historical identity are verified.
- [ ] Run `python -m unittest discover -s Tests/PhysicalE2E -p 'test_*.py' -v` and inspect generated manifest counts. Acceptance: every expected input row has unique stable ID and build intent; no fabricated global census.

## Milestone 2 — Physical-client smoke harness

**Files:** extend existing `tools/physical_e2e/smoke.py` and `Tests/PhysicalE2E/test_smoke.py`; later split lifecycle/input into `tools/physical_e2e/cluster.py`, `client.py`, `driver.py`, `fixtures.py`; add `Tests/PhysicalE2E/test_lifecycle.py` and `tools/physical_e2e/scenarios/smoke_zone448.yaml` when scenario runner exists.

- [ ] Preserve current smoke tests for stale-log rejection and same-character client/server readiness; add fake-process tests where a Matrix startup timeout fails, child exit retains logs, and credentials are redacted. First run `tools/physical_e2e/runs/20260926T182817Z/report.json` failed at Matrix readiness; second `20260926T183111Z/report.json` reached client login/list HTTP 200. Third `20260926T183647Z/report.json` reached selected-character screen with `Enter World` visible, but still failed same-character zone-448 ready. Verify owned-window input/click and subsequent Oracle/Matrix transition before extending to gameplay.
- [ ] Implement service launcher from actual solution projects (`WebHostManager`, `MatrixServer`, `GameServer`) and physical PE launcher using the configured installed path. Reference `client_patch/Firefall_Game_Files/LaunchClient.ps1` for argument and working-directory behavior. Use a disposable character fixture and restore state after test. Detect `FirefallClient.exe` PID, auth, Matrix handshake, GSS entry, zone streaming, and living character through real evidence.
- [ ] Drive zone-448 spawn, fixed short movement, one Assault shot at live AI, one mission 470 interaction, inventory read, logout/reconnect. Capture screenshot/video and both logs. Do not mark a server-side command or simulated UDP bot as player input.
- [ ] Execute `dotnet test Tests/PIN.Tests/PIN.Tests.csproj -c Release /m:1 --filter FullyQualifiedName~HybridQa` as preexisting regression signal, then run `python -m unittest discover -s Tests/PhysicalE2E -p 'test_*.py' -v`. Acceptance: raw run folder shows physical PID and all readiness transitions; scenario survives one clean restart. Regression test results alone do not satisfy this milestone.

## Milestone 3 — Strict Matrix/GSS and dual-log parity

**Files:** create `tools/physical_e2e/trace.py`, `decoder.py`, `parity.py`, `Tests/PhysicalE2E/test_parity.py`; extend `tools/physical_e2e/scenarios/smoke_zone448.yaml` expected transactions.

- [ ] Write fixtures for Matrix v32 handshake, GSS v74 movement, weapon fire/hit, cooldown, mission update, loot/inventory, and retransmit. Tests must fail for missing response, mismatched entity/ability/mission ID, impossible order, position/health divergence, and unclassified mutation.
- [ ] Decode real packet capture with `Lib/AeroMessages` contracts; normalize socket IDs, sequence/retransmit, volatile timestamps and nonces only by explicit rule. Persist raw and decoded packet references, `master.log`/`console.log` byte offsets, and causal edges. `Tests/DualLogAnalyzer/log_analyzer.py` remains an entity-presence baseline until strict replacement passes these tests.
- [ ] Capture a fresh physical smoke session, join both logs and raw packets, compare server-authoritative values to client observations and persisted state. Define physics tolerance from tick interval/serialization before viewing failures. Record dropped/late packets separately from unexplained state mismatch.
- [ ] Run `python -m unittest discover -s Tests/PhysicalE2E -p 'test_*.py' -v` and the smoke scenario. Acceptance: mismatch fixtures fail; real smoke reports zero unexplained transactions with artifacts a reviewer can inspect. If capture is unavailable, mark `BLOCKED`, not parity pass.

## Milestone 4 — Historical oracle corpus

**Files:** create `tools/physical_e2e/oracle.py`, `Tests/PhysicalE2E/test_oracle.py`, versioned source records under `research/testing/physical_e2e_sources/`; update ledger.

- [ ] Verify accessible official 2016 anchors: [Update 1.7](https://steamcommunity.com/app/227700/allnews/) for Devil's Tusk and no enemy damage-type resistance; [Patch 1.6.1946](https://steamcommunity.com/app/227700/allnews/) for Sertao encounter cap/rate change. Add exact URLs, retrieval date, publication date, claimed build, and direct passage paraphrase. Search 2012–2015 archive/wiki/YouTube per feature and store video URL plus timestamp and visible build fingerprint; do not reuse source-registry placeholder URLs as evidence.
- [ ] Test source selection: a 2013 damage or Sertao spawn number must not satisfy a `prod-1962` numeric oracle; a documented 0.7/0.8 thumping/crafting source may satisfy only its explicit override. Conflict or missing exact-build data yields `HISTORICALLY_UNVERIFIED`.
- [ ] Extract exact SDB/client numeric values where authoritative for static data; require physical observation for runtime physics, patrol, AI, cooldown, loot, and packet behavior. Record every approximation and alternate interpretation in `research/`.
- [ ] Run oracle unit tests and an independent disconfirming review. Acceptance: every expected assertion cites source/build and declares metric/tolerance; no cross-era silent fallback.

## Milestone 5 — World, zone, and instance sweep

**Files:** create `tools/physical_e2e/scenarios/world_spawns.yaml`, `zones.yaml`, `instances.yaml`, `Tests/PhysicalE2E/test_world_manifest.py`; update ledger after each run.

- [ ] Visit all 226 currently configured points and 98 camp-name groupings in the three JSON files via physical client. Assert real entity identity/faction, XYZ/orientation, spawn lifecycle, proximity behavior, kill/respawn timing and AI patrol/aggro path; collect repeated observations for stochastic timing. Flag any camp unsupported by exact-build historical position/route evidence.
- [ ] Inventory and cover additional dynamic, SDB, mission, encounter, instance, and other-map spawn sources before claiming global total. Seek original patrol routes and Amazon map identity in client assets, archives, and dated videos; mark unsupported routes/zone `UNVERIFIED` or `BLOCKED` with artifact/search record.
- [ ] Classify each of 39 SDB zones and physically enter each intended accessible world/instance; include New Eden 448, Sertao 1030, Devil's Tusk 162, BWA, Miru 1069, Kanaloa after ID mapping. Assert transfer, streaming, geometry collision, nav, death/rejoin, and return path. Acceptance: no zone is marked traversed solely because it appears in SDB or server transition table.

## Milestone 6 — Combat, missions, encounters, world systems

**Files:** generate `tools/physical_e2e/scenarios/combat/*.yaml`, `missions/*.yaml`, `events/*.yaml`, `vehicles/*.yaml`, `inventory/*.yaml`; add per-family tests in `Tests/PhysicalE2E/` and ledger rows.

- [ ] For all 16 battleframes, select each in real garage, enumerate every eligible weapon mode, skill, HKM, and perk from exact SDB/client data, and execute against live AI. Verify hit registration, damage/status, cooldown/charge, aggro, projectile trajectory, kill/revive, and save/reconnect under fixed loadouts. Random/level-dependent behavior needs declared sampling and oracle.
- [ ] Reconcile all 563 mission SDB rows with the 278 playable catalogue. For every playable campaign and ARES job, drive accept → each objective → complete/reward, plus fail/retry and reconnect. Link mission ID/objective ID to packets, logs, HUD and persistence. Classify the other SDB rows explicitly; never count them silently as passed or excluded.
- [ ] Trigger and clear tornado, 0.7/0.8 thumper defense, crashed LGV/thumper, Chosen/world events, BWA/Miru/Kanaloa operations where accessible. Assert phases, NPC behavior, loot tables, failure cleanup and repeatability. Separate the thumper override from 2016 baseline rules.
- [ ] Enumerate and operate every accessible LGV/glider/vehicle; obtain, consume and equip gear; test purchases, crafting, salvage, inventory capacity, level/unlock and persistence. Verify simultaneous client UI, packet, server storage and reconnect state. Acceptance: every manifest row has evidence or explicit non-pass reason.

## Milestone 7 — CI, audit, and completion gate

**Files:** create `tools/physical_e2e/coverage.py`, `Tests/PhysicalE2E/test_coverage.py`, runbook under `docs/`; update the ledger and relevant research matrices.

- [ ] Make one command start isolated services, run physical-client scenarios, preserve crash artifacts, stop processes and restore disposable data. Separate fast synthetic regression from physical-client gate in CI. A machine lacking the PE is `BLOCKED`, never green by omission.
- [ ] Reject completion if manifest denominator changes without review, any intended row is `FAIL`/`BLOCKED`/`UNVERIFIED`, any unexpected transaction remains, or evidence links cannot be opened. Require build-tagged source fit and reviewer signoff per subsystem.
- [ ] Re-run `dotnet test Tests/PIN.Tests/PIN.Tests.csproj -c Release /m:1` plus full physical suite; audit a sample from each feature family by opening raw packets, both logs, media and historical source. Publish exact pass/fail/blocked/unverified counts and reproducible run ID. Claim 100% only when every gate in `research/testing/PHYSICAL_E2E_EVIDENCE_LEDGER.md` is met.

## Present execution verdict

This plan is an implementation roadmap. Existing manual real-client evidence and synthetic tests are preserved, but full physical automation, strict packet parity, historical numeric coverage, Amazon mapping, and patrol-route provenance are not complete. User mission authorizes implementation work; no new approval gate is imposed by this plan.
