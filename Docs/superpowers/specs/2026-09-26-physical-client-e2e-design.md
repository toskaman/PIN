# Physical Firefall Client E2E Design

**Date:** 2026-09-26  
**Objective:** automate all intended, accessible Firefall gameplay through the actual `FirefallClient.exe`, with causal Matrix v32/GSS v74 correlation and build-specific historical oracles.  
**Reality check:** design and inventory work do not certify full A-to-Z execution. Current evidence gate is `OPEN` in `research/testing/PHYSICAL_E2E_EVIDENCE_LEDGER.md`.

## Version and evidence contract

Default feature source is 2016 `prod-1962` 1.6/1.7. Runtime inputs are `E:/SteamLibrary/steamapps/common/Firefall/system/bin/FirefallClient.exe` (SHA-256 `9EB5EAE9A2ED14D16B8C92D5BCD65C716CBF021C5F9635DBBD8FCB1FFC2627E9`) and `E:/SteamLibrary/steamapps/common/Firefall/system/db/clientdb.sd2` (SHA-256 `DE6858FD1E3028CC887A87D71D2315DA4C74ED99FAA11CEC7AB09A7BBA60AD47`) as measured 2026-09-26; repository SDB placeholders are zero bytes. Thumping and molecular-printer crafting use intentional 0.7/0.8 overrides (`research/FIREFALL_VERSION_POLICY.md`). Each scenario declares its target era, exact build where known, and source confidence. Old videos guide qualitative behavior; strict 1:1 numbers require exact-build SDB/client/capture/official numeric note. [Red 5's 1.7 notes](https://steamcommunity.com/app/227700/allnews/) changed damage resistances, and [1.6.1946 notes on the same page](https://steamcommunity.com/app/227700/allnews/) changed Sertao encounter counts and rates. These are concrete version-contamination tests.

Source chain: historical URL and retrieval date → build fingerprint → expected value and tolerance → physical-client action → decoded packet and paired log lines → server state → client visual/state → verdict. Preserve disconfirming examples. Unknown equals `UNVERIFIED`, not pass.

## Components and interfaces

| Unit | Responsibility | Proposed location / output |
|---|---|---|
| Manifest extractor | Freeze client/SDB hashes, server commit, exact zone/mission/frame/action/encounter/item denominators. | Future `tools/physical_e2e/manifest.py`; tests in `Tests/PhysicalE2E/test_manifest.py`. |
| Cluster/client runner | Start WebHost, Matrix, GameServer and physical PE; collect readiness, ports, exit codes; isolate disposable character state. | Existing first slice `tools/physical_e2e/smoke.py` with `Tests/PhysicalE2E/test_smoke.py`. Later split into `tools/physical_e2e/cluster.py` and `client.py` as needed; use `client_patch/Firefall_Game_Files/LaunchClient.ps1` as launch reference. |
| Input/observation adapter | Drive mouse/keyboard or validated injected input; capture screenshots and non-invasive runtime observations. The adapter reports how input entered the engine. | Future `tools/physical_e2e/driver.py`; optional build-matched native hook under `tools/physical_e2e/native/` only after interface validation. |
| Trace collector/decoder | Tail client `console.log`, server `master.log`, and packet capture; decode Matrix v32/GSS v74 through protocol definitions. | Future `tools/physical_e2e/trace.py`, `decoder.py`; tests in `Tests/PhysicalE2E/`; reuse `Lib/AeroMessages` definitions. |
| Assertion engine | Join by run/time/session/socket/entity/ability/mission IDs; compare authoritative state, client state, and historical oracle; fail on missing counterparts. | Future `tools/physical_e2e/parity.py`, `oracle.py`; emit `verdict.json` and human report. |
| Scenario DSL/fixtures | Declarative preconditions, actions, expected events, cleanup, reset/retry; identity stable across reruns. | Future `tools/physical_e2e/scenarios/*.yaml`, `fixtures.py`; no server-only teleport counted as traversed movement. |
| Coverage compiler | Generate one row per versioned feature, show missing/excluded cases; never quietly shrink denominator. | Future `tools/physical_e2e/coverage.py`; update `research/testing/PHYSICAL_E2E_EVIDENCE_LEDGER.md` summary from durable evidence. |

Only `smoke.py` and `test_smoke.py` exist in this new package at this review. Remaining paths describe future units. The latest inspected report, `tools/physical_e2e/runs/20260926T183647Z/report.json`, launched the physical client and captured selected-character/`Enter World` screenshots, but failed the same-character zone-448 ready gate; packet parity remains `UNVERIFIED`. Each future runner output must store `run_id`, hashes, build intent, scenario ID, environment, timestamps, inputs, raw logs/PCAP, decoded events, persisted-state hashes, media, historical citations, and verdict. Passwords/tokens are redacted at collection.

## Readiness and parity state machine

`SERVICES_READY → CLIENT_PROCESS → AUTH_OK → MATRIX_CONNECTED → GSS_CONNECTED → ZONE_STREAMED → CHARACTER_LIVING → ACTION → OBSERVED → RECONCILED → PERSISTED → CLEAN_EXIT`. Each transition needs a bounded timeout and raw evidence pointer. A process that starts but never reaches `CHARACTER_LIVING` is failure, not partial success. A hidden/virtual display is acceptable only after a physical-client smoke run proves rendering, input, and logs still advance. Direct server calls may set up disposable fixtures but cannot satisfy player-action assertions.

The parity engine should compare semantic messages, not byte-for-byte packets with changing socket IDs, nonces, clocks, or retransmits. Normalize those fields in a documented map. Match request/ack/response and state transition by causal IDs and bounded windows; assert values for position/velocity, health/damage/status, cooldown, NPC aggro, mission objective, loot/inventory, and persistence. Report every normalized field and mismatch. For physics, predeclare tolerance from precision/tick rate and test trajectories across multiple samples; never choose tolerance after seeing a mismatch. For randomized loot, validate table membership and statistically justified distribution over seeded or adequately sampled runs, not a single drop.

## Coverage expansion order

1. **Known-good smoke:** auth, zone 448 spawn, movement, one Assault shot, mission 470, inventory, logout/reconnect. Existing manual reports provide a starting script, not automated pass.
2. **World census:** three current spawn files contain 226 points/98 per-file camp names. Add dynamic encounter, mission, SDB-derived, and missing-zone sources before calling census global. For each: coordinate, faction, count, respawn, patrol/aggro, reward. Original patrol routes remain a source gap.
3. **All zones:** freeze the 39 SDB ZoneRecord rows; classify playable, mission instance, special/test, inaccessible. Traverse New Eden, Sertao, Devil's Tusk, BWA, Miru, Kanaloa where mapped. An older LootRoller addon labels `ZONE_1049` as Amazon; verify it against the physical `prod-1962` client before treating it as a target zone.
4. **Combat matrix:** all 16 frames, each eligible weapon/fire mode/skill/HKM/perk from SDB; fixed loadout, target, range, level, and AI state; measured damage and movement trajectories.
5. **Mission/event matrix:** reconcile 563 SDB mission rows with 278 playable catalogue entries; execute objective graph, ARES jobs, tornado, thumper, crashed LGV and other world events, including failure/retry and reward paths.
6. **World systems:** enumerate vehicles and gliders, calldown/drive/fly/exit; consume/equip/trade/craft/loot; level, unlock, save/reconnect. Keep 0.7/0.8 thumping and crafting oracles separate.

## Acceptance and limits

Per-scenario pass requires physical process evidence, expected client action, decoded packets, both log streams, state agreement, persistence where relevant, and a compatible historical oracle. A source gap produces `HISTORICALLY_UNVERIFIED`; inability to enter content produces `BLOCKED` with reason. Suite `100%` requires every frozen, intended row pass or formally justified exclusion, zero unexplained desync, and independent audit of raw artifacts. No current artifact establishes that suite-wide state.
