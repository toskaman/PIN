# Validation registry — what has already been tested (do not retest unless the related code changes)

## PIN client launcher — 16 November 2026

- `Tools/PinLauncher/Test-Launcher.ps1`: **21/21** (install, idempotence, server change, byte-identical restore ×2, repair after a Steam file check, update detection, legacy exe un-patched, unknown exe refused without changes).
- Real test (dev install, prod-1962 client): PLAY → login screen, TCP 4400/4401/4402 connected; restore → 30,898 identical files (SHA-256). Do not retest unless `Tools/PinLauncher` or `client_patch` changes.

## Mission 635 — NPE_LOADOUT_TUTORIAL tutorial wired, 9 November 2026

Cause found: the server never sent the `TUTORIAL_EVENT` / `NPE_LOADOUT_TUTORIAL` encounter message that arms the tutorial on the client (TutorialEventManager.lua → `ON_NPE_LOADOUT_TUTORIAL_START` → Loadout.lua/PaperdollSlotting.lua `OnTutorialStart`). Without it, opening the loadout sends nothing. Fix in `MissionService.LoadoutTutorial.cs`: the message is sent while 635 waits for its rows 0/1 (retried 60 s after the client's 30 s timeout); `OpenedLoadout` received through `UIToEncounterMessage` → row 0; row 1 is closed by real server-side equipment (SlotGear accepted and saved in the active loadout, a higher-level weapon of the same family), never by the `ItemEquipped` UI message alone. Tests `LoadoutTutorialTests` 4/4, `NativeMissionUiRouteTests` 22/22.

**In game (real client, 09/11 17:01)**: `mission 635` → s2c `EncounterToUIMessage` `TUTORIAL_EVENT` `{"Event":"NPE_LOADOUT_TUTORIAL","ItemSDBID":131708,"Slot":1}` → client `ON_UI_ENCOUNTER_MESSAGE` then **`ON_NPE_LOADOUT_TUTORIAL_START` (ItemSDBID 131708, Slot 1)**. The missing link is proven. Opening the loadout itself needs a player action (the UI event injected by the agent does not open the panel; no physical input) → still ACT-108 manual: open the loadout (row 0), put the highlighted weapon in the primary slot (row 1), reward, persistence. 635 status: **PARTIAL (server→client link validated)**. Captures `Tools/testdrive/runs/captures/20261109T170150_*_r31_m635_tutorial_start.png`.

## Round 31 — 9 November 2026 (no client)

- Collision: all 281 chunks of every zone prebuilt, 0 failure, 3,118,171 statics; flat pieces → 5 cm slabs, 400 → 15 approximations (BUG-0147). Evidence `research/testing/COLLISION_CACHE_PREBUILD_20261109*.txt`. Tests `FlatConvexPieceTests` 3/3.
- Natural mission audit: **210/278** (floor raised from 208). Outpost NPCs present in the harness.
- **Live dungeon matrix (ACT-102)**: full run `Tools/testdrive/runs/mcp_20261109T154050`, real client, **21/21 missions completed**, 786 cases: 638 PASS, 96 N/A (timed/scripted rows), 51 ASSISTED (35 pre-instance rows forced by the runner, now proven natural by the audit; 16 teleported trips), 1 FAIL that was a harness false positive (743 row 5: the closing line of a scripted sequence ends during death; harness fixed).
- **In-game collision streaming**: checked outside the hub (zone 448, 1.8 km) — 5 chunks streamed, server ground = client position.
- MCP timeline: large payloads spilled to disk, `TimelineSpillTests` 2/2.
- **In-game streaming outside the hub VALIDATED** (real client, zone 448, teleport to (1300,-1300) about 1.8 km from the hub): 5 chunks streamed in <20 s, server ground 686.93 vs client position 686.96. Capture `Tools/testdrive/runs/captures/20261109T154014_472971400_r31_stream_outside_hub.png`.

## Mission 635 — static client/server link, 4 November 2026

Focused suite `NativeMissionUiRouteTests`: **22/22 PASS**. The tests confirm that the server decodes a `ClientUIEvent("loadout")`, advances only the opening stage, and refuses to let an opening receipt or a weapon upgrade complete the next stage. They do not prove that the real client sends this packet, nor that the normal path starts the `NPE_LOADOUT_TUTORIAL` context. The prod-1962 component sends `OpenedLoadout` to the encounter only if `OnTutorialStart` was received. Direct administrative activation and an isolated visual opening are therefore not enough to certify this link. Mission 635 stays **PARTIAL**; no synthetic receipt and no injected progress. The `PIN635_MCP2` markers were removed from the source client and the new candidate patch after a targeted backup; the natural path remains untested. The network settings of the candidate and of the dev client point to the external address; Internet access itself still waits for router forwarding. Details, fingerprints, test log and the condition for the next PASS: [Mission 635 static diagnosis](research/testing/MISSION635_STATIC_ROUTE_DIAGNOSIS_20261104.md). The new package passed installation without starting the game: [clean client patch audit](research/testing/runs/client-patch-clean-20261104/AUDIT.md).

## Mission 635 — diagnosis of the loaded component, 30 October 2026

**New evidence: the installed copy of PaperdollSlotting.lua is really loaded.** In `live-20261030T132325`, a constant marker logged through the native log function in OnComponentLoad shows up in the client log. Debug.Log was not suitable: the component calls Debug.EnableLogging(false). This rules out the hypothesis of a file ignored at start-up; it does not yet prove the panel_open path during a physical opening.

World/HUD really inspected. The P authorisation arrived at 45.82 s for a 45 s limit: correct refusal by the harness, **no P sent**, no objective validated. A new identical attempt was interrupted: the Windows control again reported a stop through Escape. No other UI input after that signal. Temporary native markers removed from the repository/installed copies, restored byte for byte to the pre-instrumentation freeze; removal backup `D:/DevBackups/PIN/PIN_2026-10-30_13-30-28.zip`, these two files only. Final parent global check: 0 game/server processes.

Mission 635 remains PARTIAL at rank 0; panel_open after a physical opening, rank 1, completion, rewards, natural acquisition and persistence remain unvalidated. No experimental progress relay kept. Next restart: check the handler actually run on P with a fresh authorisation, after re-enabling the Windows control. Report: `research/testing/MISSION635_LOADED_COMPONENT_20261030.md`. The Claim, dungeon and paginated export validations remain separate.


## Mission 635 — continued on 30 October: trace repaired, relay removed, stop requested

**Mission still PARTIAL, no new progress PASS.** MCP extraction fixed: paginated local export instead of the large aggregate; complete native evidence 30 pages / 1911 events / 566,230 bytes, then 29 pages / 1845 events / 548,801 bytes, with no ring gap reported (configured filters still apply). The targeted Python/Lua tests passed 16 cases before rollback; C# 16/16 PASS, including a loadout repeat unable to finish the weapon upgrade. Both C# cases remain.

Attempted fixed relay Game.SendMissionUiMessage('loadout') in PaperdollSlotting: targeted review with no blocking defect and green component tests, but **not validated in game**. Run 123449 after P: no visible panel; run 124351 with Windows Raise activation on the clean window: panel really visible 0.3 s after P, native function present in the API list, mission still at rank 0 and no ClientUIEvent seen in the complete configured trace. This does not prove which file/component was actually run; cause open, no mission fix declared.

Several diagnostic attempts were refused before activation/input by the foreground checks or the sandbox. Unsupported client_eval probe replaced by read-only client_op.api. Last attempt 124742 closed before activation. The Windows control then reported a user stop through Escape: attempts interrupted, no new UI input. Temporary markers removed, then the unvalidated relay removed from the repository/installed copies, byte-for-byte restore of the pre-relay originals. Planned Lua regression kept out of normal discovery pending implementation; no false green test after rollback. Paginated extraction and C# tests kept. Client and three servers closed cleanly, final flush successful; parent global check: zero game/server processes.

Report: `research/testing/MISSION635_RECEIPT_REMEDIATION_20261030.md`; removal: `research/testing/runs/mission635-client-20261030/live-20261030T124742/stop-and-rollback.json`. Next point: prove which Lua file/component is loaded and its real opening path before any new relay; then test rank 1, completion, rewards and persistence. Coloured preview and client errors remain unresolved. Claim 143125 keeps its separate PASS. No process left running.


## Mission 635 — client attempt of 30 October 2026: PARTIAL

`live-20261030T122209`: world/HUD and fresh captures inspected; administrative activation of 635, stage 0 unchanged during a negative wait. Physical P press (runtime binding CharacterSheet, keycode 80): Character Overview/equipment screen really opened, but the mission still at rank 0 "Open Loadout Menu". The client files link this screen to loadout; `OpenedLoadout` depends on the tutorial context. **No credit in this fixture, cause not established; natural acquisition and tutorial context untested.** Do not declare the mission working, nor conclude that the natural path is broken. Stage 1 "Slot Weapon Upgrade / Upgrade Primary Weapon", completion, rewards and reconnect remain NOT_RUN.

23 preliminary checks PASS, but the overall attempt errored: MCP timeline extraction >200,000 characters, so no complete trace, no conclusion on the absence/presence of a network receipt. Character preview shown with a coloured texture, cause unknown. Client log: 17 ERROR lines; logs of the three servers: 0 ERR/FTL. Six source/client/SDB/binary fingerprints unchanged; loaded/disk metadata match. Final flush true; client and three servers closed cleanly, final global inventory 0. Fixes limited to the new harness (full-size capture and exact player lookup), no gameplay changed. Earlier attempts refused by the safeguards are kept in the report.

Report: `research/testing/MISSION635_CLIENT_VALIDATION_20261030.md`. Real capture: `Tools/testdrive/runs/captures/20261030T122347_430061700_mission635-after-menu.png`.

**Single next point: link the natural/tutorial activation of 635 to the OpenedLoadout signal; paginate the trace before any new test.** The preview visual and client errors need a separate diagnosis. The five manual-interaction missions remain open, 635 partly tested. Claim 143125 keeps its targeted PASS; no global release certification.


## Real test of 30 October 2026 — Claim 143125 working in this attempt

**Targeted functional PASS** — `live-claim-20261030T003359`, dedicated character ClaimQA3dfe: world/HUD inspected, the Arsenal Compensation Package title and Claim button inspected on a fresh capture, then a single physical MCP click at the observed centre (798,666). Capture after the click inspected: panel closed, world/HUD visible. Physical W input for 0.25 s: 1.7677 m of movement, client/server positions match; movement returns validated.

39 harness checks PASS, no failure. Prior administrative opening: package consumed, 7 pieces and 1 auxiliary weapon granted (322 → 329 entries). After Claim: 329 entries, item/resource fingerprints, XP, elite and version unchanged; durable named schema identical before/after and matching the runtime. No second grant in the tested window. Complete configured trace with no ring gap: one `AcceptRewards` processed for the right character, sequence 5263, message 225, length 4. **Payload/Index value not decoded in this evidence**, and wiretap filters still apply; do not claim every packet was captured. No artificial ACK and no direct Lua Claim call.

Loaded/disk binary match (MVID `eaa48f54-5ace-4796-aa36-ebb77eb4cf73`, .NET 10.0.9); source/runtime fingerprints unchanged before/after. Client: one load end and 0 ERROR lines; GameServer range kept: 0 ERR/FTL. Final flush successful, zero forced client stops, client and three servers closed cleanly; final global inventory: zero game/server processes. No code changed. Evidence reviewed by the parent, without an additional independent review.

Evidence: `research/testing/runs/package-claim-physical-20261025/live-claim-20261030T003359/root-evidence-review-20261030.json`, `claims.json`, before/after captures and the related timeline. **Natural opening from the inventory remains NOT_RUN**. The click blocker described in the historical entries is now lifted for this scenario only, without global release certification.

Single next point: client interaction of mission 635 (Open Loadout Menu), then 399/425/867/1025; then simultaneous physical fire/abilities and real multi-zone load. The nine contentless missions, other uncovered packages and the paused all_items_used sweep remain separate.


## Check of 30 October 2026 — Claim render visible; click remaining

Review of the evidence from `live-claim-20261029T131117` (attempt of 29/10). The harness now waits for a world/HUD inspection before opening: first capture still on the logo, second really in game. The capture `Tools/testdrive/runs/captures/20261029T131252_758608600_claim-button-before-click.png`, visually inspected on 30/10, shows **Arsenal Compensation Package** and the **Claim** button. The "logo only" blocker of the previous attempts therefore no longer describes this latest result. No gameplay or renderer change.

**Physical Claim still NOT_RUN**: no authorised coordinates before expiry (`No inspected Claim click coordinates`), no click sent. The historical image cannot authorise a click now. Still to do: panel closing, controls returning, and no second grant after Claim. The administrative opening consumed the package (322 entries → 329, package 1 → 0), saved/runtime named state matching before Claim; natural opening through the inventory untested. Client: one load end, zero ERROR lines. Flush successful, zero forced client stops, supervisor closed without error and zero clean servers left; process check on 30/10: no game/server process running.

Restart order: **1. new bounded physical Claim attempt with a fresh capture and a check after the click; 2. client interactions 399/425/635/867/1025; 3. simultaneous physical fire/abilities; 4. real multi-zone load.** Other gaps: nine missions with no distributed content, removed/undistributed systems, other uncovered reward packages. `exhaustive.all_items_used` stays paused: do not mistake it for a finished test. Keep the Round 27–30 validations without replaying them needlessly. Full release not certified.

Report: `research/testing/RENDER_READINESS_REMEDIATION_20261029.md`. No new in-game test started on 30/10 for this documentation close-out.

## Restart of 29 October 2026 — Claim 143125: harness fixed, visual validation blocked

The more recent Round 27–30 validations take precedence over the older lists: 21 dungeons completed, races between two players, wrong instance, shared lag, restart, ghost sessions and 864 collision have their own evidence. None of these scenarios was replayed here; no full release certification.

Two fixes limited to the test controller: compilable metadata script keeping the MVID check; exact comparison of canonical GUIDs with the protocol mask `0xffffffffffffff00`, with the QA name and process identity. No gameplay change. The first attempt on 29/10 had loaded the world but wrongly expected typed GUIDs to be equal; it was not a game loading failure.

New attempt `live-claim-20261029T125740`: real client and Release .NET 10 servers, loaded MVID equal to the disk, dedicated fixture; real administrative opening of 143125, exactly 7 pieces + 1 auxiliary weapon and package consumed (322 entries including the package → 329, package gone). Runtime/saved named state matching before Claim. **Natural opening through the inventory is not tested.**

**Physical Claim BLOCKED / NOT_RUN**: full-size desktop capture submitted to two independent inspections, Firefall logo only, no title or button visible. The MCP re-centring with a wait had been run before this capture. No Claim click authorised/sent; panel closing, controls returning and no double grant after Claim remain unchecked. The timeout is kept as a failure of the visual validation, without a false PASS. A historical ACK does not replace this evidence.

Logs of the last attempt: client one load end, 0 ERROR lines; server range kept, 0 ERR/FTL lines. This does not certify every network message: the wiretap capture excludes Movement/TimeSync/Ack/Pose in particular. Final flush successful, no forced client stop; client and three servers belonging to the attempt stopped, final inventory 0 game/server processes. The controller's "external_servers_preserved" field refers to the supervisor's servers, which the supervisor then closed; not the old identities from 25/10.

Report: `research/testing/PACKAGE_CLAIM_PHYSICAL_RESUME_20261029.md`; evidence: `research/testing/runs/package-claim-physical-20261025/`. Next priority: get the real render to finish Claim, then client interactions 399/425/635/867/1025 (garage/store/map/equipment), simultaneous physical fire/abilities, authorised resumption of `exhaustive.all_items_used`. Also remaining: missing/undistributed content, other uncovered packages and real multi-zone load; the two-client successes do not certify all of that load. `Firefall:OperatorContact` filled in on 29/10 (`MSDOS10 via https://github.com/toskaman/PIN/issues`); publishing upstream is still up to the owner (`! git push upstream release/2026-10-14`).


## Historical visual evidence completed on 25/10 — 143125 refusal of 23/10

31 targeted tests / 9 native checks PASS on the 23/10 freeze; private message visible in `Tools/testdrive/runs/captures/20261023T162536_758922400_after-package-refusal-chat.png`, complete network stream and data kept. Old attempt closed normally, 0 clean identities left. This evidence predates the payout implemented in Round 26b; it does not replace the current package status. **Physical Claim still to check**, with the panel closing and no double grant. Do not replay validations already obtained without a relevant change.

## Round 30 (26/10) — BUG-0146: empty collision sub-mesh in 864 (Havok error since 14/10) skipped instead of losing the whole file; entry into 864 0 ERR, `spawn.audit` 448/1003/864 PASS (`runs/mcp_20261026T163534`), 491 completed 12 cases 0 FAIL (`runs/mcp_20261026T163915`). Do not replay unless collision loading changes.

## Round 29 (26/10) — `dungeon.multi` automates WRONG_INSTANCE (1010 / boss of 803) and TWO_PLAYER_RACE (2 real clients: 1010 boss, 836 "Find the Lift" + Executioner): 6/6 PASS in game, `runs/r29_multi_20261026_1136`. Round 29b: lag in a shared instance (`--relay`, 150±30 ms each way, 1% loss, 2 clients) → TWO_PLAYER_RACE_LAG + LAG_PROFILE PASS, 9/9 (`runs/r29_multi_20261026_1200`); BUG-0144 (empty instance reused without its boss) fixed. Round 29e: default pack 19 PASS / 0 FAIL after the network fixes, `dungeon.multi` 9/9 + `tandem.death_respawn` PASS (`runs/r29_multi_20261026_1431`). Round 29d: 21 dungeons completed in `dungeon.matrix` with the fixed server/harness (`r29_matrix_rest2_20261026_1352`: 343 cases 0 FAIL); BUG-0145 (ghost sessions after a killed client) fixed and checked in game. Round 29c: `dungeon.matrix` drops the previous state before replaying a mission (false PASS on 502); 502 completed in game, 12 cases 0 FAIL (`runs/r29_m502_20261026_1213`). Do not replay unless missions/encounters/squads change.

## Round 28 (26/10) — dungeon.matrix EARLY_ORDER PASS in game (837, 838, 862, 863, 1010, 836: next stage tried too early with no effect; boss killed from the first stage → mission completed in order). BUG-0143: an instance boss killed outside its arena credits the instance player (1010 no longer blocks). `runs/mcp_20261026T073051`. TWO_PLAYER_RACE PASS (2 clients in a squad, 1010 and 836: boss and "reach" stage raced → one credit each, `runs/r28_two_player_race/results.md`). WRONG_INSTANCE PASS in game (instance 803 boss killed with 1010 active → no credit; GateKeeper in 1171 → 1010 completed).

## Round 27 (26/10) — dungeon.matrix SERVER_RESTART PASS in game: 751 (stage 7) and 836 (stage 8) resume inside the instance at the same stage after a hard stop + restart of every server and the client; missions completed, 0 FAIL / 154 cases (`Tools/testdrive/runs/r27b_restart_20261026_0141`).

## Round 26i (25/10) — FULL RELEASE PIPELINE GREEN: build 0 errors, C# 1604/1604, pytest 212, preflight OK, 16 in-game scenarios PASS (all_items, all_machines, all_npcs 3109, all_thumpers, all_vehicles, thumping_full, missions, titan, warfront, 5 world events, death_respawn).


## Round 26g (24/10) — dungeon.matrix 506+815 PASS in game, reconnect 815 PASS (automatic transport to 1100).


## Round 26e — full suite **1596/1596** (Debug, 24/10 22:43), build 0 errors.


## Round 26e — collision unloading validated in game: hub 331,381 statics / 3050 MB → Coral Forest 450,014 / 3535 MB → back to the hub: 4 chunks unloaded in 2 s, 331,381 / 2933 MB, far ray finds no ground (released).


## Round 26e (24/10) — in game: 815 and 497 completed after a reconnect; 506/502 restored and return credited (runs r26_live3/r26_live4).


## Round 26d (24/10) — in game: all_machines 267/267 without client errors; 838 completed without forcing; worldevent_lgv PASS.


## Round 26c (24/10) — dungeon.matrix in game: 11 missions completed (751, 837, 497, 861, 862, 491, 863, 1010, 507, 1045, 836); reconnects PASS; remaining failures = BUG-0140 (815/506/502).


## Round 26b (24/10) — validated in game
- Collision streaming: server ray at Coral Forest wp 453 hits z 402.1 (before: no ground). Capture `Tools/testdrive/runs/captures/20261024T134240_285042000.png`.
- 143125: real lockbox screen + inventory (+7 pieces from 8189, +1 weapon from 8190), capture `20261024T134712_483494700.png`.
- `release.worldevent_lgv` PASS (`runs/mcp_20261024T135255`). dungeon.matrix 751/837 completed, RECONNECT 815 PASS (`runs/r26_live_20261024_1647`).
- Tests: 700/700 (Missions/Audit/Vendor/Movement/Bounty), natural audit 205/278.


## Round 26 (24/10) — build 0 errors, 1577/1577; 143125 refusal message (targeted tests); BUG-0128 boss positions (not yet replayed in game).


## Targeted check of 23 October — package 143125 (outside the current in-game validation)

12 tests of the current .NET 10 code PASS, 0 FAIL / 0 SKIP; build 0 errors / 1952 warnings. 3916 watched fingerprints unchanged, 9 DLLs recorded. Anti-loss refusal 41856 checked, **package grants still OPEN**. Report: `research/testing/UNRESOLVED_REWARD_CACHE_CURRENT_VERIFICATION_20261023.md`; TRX: `research/testing/runs/unresolved-reward-cache-current-20261023/cache-current-targeted.trx`. Current 68/full/native runs NOT_RUN. The historical before/after v2 captures are logos, not visual evidence of opening/refusal. This entry does not requalify any Round 23–25 validation and avoids a new replay without a relevant change.

Updated: 2026-10-16 (Rounds 19 → 23). Each row gives its evidence. A row only needs replaying if the code
of the related system changes. The "TO DO" items are listed at the bottom.

## Validated in game (real prod-1962 client + servers)
| System | Result | Date / evidence |
| --- | --- | --- |
| **3D preview / Power Rating on first opening (BUG-0156)** | first P press after login, large inventory: preview, Power Rating 399, Equipment Score 42,893; no more 80404 warning; live pack 19 PASS | 11/11 17:32, Round 33 |
| **Red Beans store (UI)** | HUD icon → Firecat purchase for 100 RB, OWNED, balance 171 persisted | 11/11 16:17, Round 32 |
| **Login / playtime rewards** | real streak (1), calendar 10005 Check In → 98172, Claim day 1; playtime Claim → Field Report + statusfx 6917, resumes after a reconnect (BUG-0153/0154/0155) | 11/11 16:16, Round 32 |
| **Garage by terminal (physical E)** | full Character Overview, Repair enabled → Repair Shop opens; Battleframe Station opens (BUG-0151) | 11/11 15:01, Round 32 |
| **Full inventory at login (3417 items)** | all equipment and the chassis received, `is_equipped` correct (BUG-0150/0152); suite 1773/1773 | 11/11 15:12, Round 32 |
| **Mission 635 "Battleframe Loadout" (physical input)** | P → OpenedLoadout; weapon dragged into Primary → completed (+500 XP), persists after a restart | 11/11 14:08, Round 32 |
| **Loadout / garage (BUG-0149)** | slots filled on opening, 3D preview visible; secondary + servo equipped by drag and drop, kept after a restart | 11/11 14:13, Round 32 |
| **Garage drag and drop with deferred event binding (BUG-0156)** | first opening after login: 3D preview, Power Rating 399, score 42,893; secondary weapon swapped by physical drag and drop then put back; 0 server ERR; live pack 19 PASS | 12/11 14:21, Round 34 |
| Full .NET suite, Round 32 | **1771 PASS / 0 FAIL**; live pack 19 PASS | 11/11 14:05 |
| Multi-zone transfer 448→1030→448 | Loading 13.7 s / 5.9 s, PlayerReady, Playing | 14/10, Round 21, `live_20261014T125828` |
| Mission 425 (garage) | SIN/interact/terminal_sin no longer advance it; stage 2 kept after a reconnect | 14/10, Round 22 |
| Elite reroll | `EliteLevels_RerollCompleted` received (3 cards) | 14/10, Round 22 |
| Elite cards (`AdditionalInfo=[level]`) | no more "Found 0 uint data entries" errors at login/reroll | 14/10 22:28, Round 22e |
| Network objective index (0-based) | no more "objectiveIdx … found in order" nor "Could not find objectives for Mission 472" | 14/10 22:28, Round 22e |
| Strict accounts | 2 real clients (testdrive/testdrive2) in game without 4xx; unsigned requests → 401 | 14/10, Round 22 |
| Doors (terminals 3396/3397 + 3 others) | client interaction `Player.BeginInteraction` → ShutterDoorPassage, 5 doors opened | 14/10, Round 22 (all_machines) |
| Charge (Dreadnaught) — free camera after use | validated in game by the user (up/down/left/right, normal sensitivity) | Round 22k |
| Dungeons 838 / 836 (approximate directed content) | full run in game: 838 22/22 stages + Ogrix boss + rewards; 836 14/14 stages + Executioner; 537 tests | Round 22l |
| Squads | invite, accept, leave, promote, kick | Round 19 |
| Squad roster (level, frame, gender, elite) | full Squad.GetRoster on both sides (2 real clients) through PlayerStateDetails (chat AltType 5/6) | Round 22j |
| Squad kill sharing (13.11) | mission 306 completed for both members | Round 19 |
| Marketplace | unique item listing (durability/module escrow), 5% / 10% fees, buy orders | Round 19 |
| Inventory | weight counter 14/155 → 14/165 after an extension | Round 19 |
| Red Beans store | inventory extension purchase, character id through `window.Red5` | Round 20 |
| Equipment | invalid requests refused (Result 0), slot/type/ownership checked | Round 20 |
| Loot | Crystite pickup | Round 19 |
| Mail dialogue 11138→11139 (P1-3) | played in game: the client detects the data loop ("Dialog Script 11138 creates an infinite loop. Ending script at 11139") and stops it after 11139; no visible loop | 14/10 23:57, Round 22f |
| Door terminal 3396 at 0.9 m | the server answers `AddOrUpdateInteractives` (type 0B GenericHold, 2000 ms) to every request; the client alternates ON_INTERACT_AVAILABLE/UNAVAILABLE (client-side aim/orientation check) — physical E key not testable without control of the PC | 14/10 23:58, Round 22f |
| **Multi-client certification**: 6 real clients (6 accounts, 4 of them created through the client flow in strict mode) spread 2/2/2 over 448, 1030 and 162 | all Playing; `tandem.*`/`protocol.*` PASS for each (8–10 PASS, 2 SKIP); real NPC combat in 162 (20 NPCs); 10.8 min of load: tick lag 31–33 ms, managed memory ~205 MB stable, **0 server ERR/FTL** | 15/10 00:52–01:03, Round 22g |
| **Simulated network lag**: UDP relay (Matrix 26000→25000, game 26001→25001) 40±10 ms each way (RTT ~95 ms), 1% loss; public ports through `ServerData/public_ports.json` | login, world, 15 `tandem/protocol/agent` scenarios PASS, 448→1030 transfer in 4.2 s, lost packets resent without disconnecting | 15/10 01:08, Round 22h |
| **Endurance > 1 h**: 2 clients in 448 + 16 NPCs, 60 continuous minutes (Round 22j, 15/10 14:01–15:01): working set 2044→1850 MB, GC 210→200 MB, 0 ERR/FTL | validated |
| **Endurance**: 2 clients in 448 + 16 NPCs, 27 continuous minutes | tick lag 31 ms stable, managed memory 173–206 MB (no leak), working set ~2.1 GB stable, 0 server ERR/FTL | 15/10 01:11–01:38, Round 22i |
| **Inner Verides door — physical E key** (SendInput, real client) | terminal 3397 → local effect 11488 (door animated, player only) → `ShutterDoorPassage`: 3 s lock, then ForcedMovement to the other side, permissions restored — same sequence as the 2016 retail capture (2019.68 s → 2022.67 s) | 16/10 22:46, Round 23 |
| **Glider platform (pad 2122) — retail chain** | stepping on the pad: the client sends `LocalProximityAbilitySuccess` 793655 → ability 37482 → effects 1051/2458/7081 → 3418/3417 (glider + HUD), ForcedMovement **Type 5** velocity (0,0,30) like retail (Type 5, (0,0,33) on 35181); no more server auto-launch | 16/10 22:40, Round 23 |
| **Mission 471 complete** | pad → "Use the Glider Pad"; 6-ring course started by the launch; 6/6 rings → 471 completed (+1250 XP, 125 Crystite) | 16/10 22:41, Round 23 (rings crossed through fixture teleport; ring positions approximated, see BUG-0071) |
| **Fire / ability / reload through physical input** (left mouse, key 1, R through SendInput) | `SelectWeapon` → `FireBurst` → 13× `FireWeaponProjectile` → `FireEnd`; `ActivateAbility` slot 0 (35366); `ReloadWeapon` then `FireCancel` during the reload — all handled server-side, 0 ERR/FTL | 16/10 22:49, Round 23 |
| **Spawn tables (summons)** | Hisser Queen 1029 + ability 34415 → 3 Hisser Broodlings created (1 → 4 NPCs); 8 summons rebuilt (see APPROXIMATION_REGISTER), other tables logged as no-op | 16/10 22:52, Round 23 (server) |
| **Mission 472 "Retake the SIN Server Core" end to end** | 3 Strifebringers (2102) → 3/3, base 709, 710, SIN terminal 3200 (a single stage), exits 711/613/712/499 one by one, Corporal Platt → mission completed (BUG-0102) | 17/10 04:05, Round 23 (server teleport/interaction fixtures) |
| **Mission 473 "Assist the Accord Thumper"** | 180 s defence at site 691 with Aranha waves every 45 s, player standing still → completed (+2000 XP, 200 Crystite, Personal Thumper 75117) (BUG-0103) | 17/10 04:14, Round 23 |
| **Mission 474 "Investigate the Melding Signature"** | arcporter 613 → mixed group (4) at site 614, killed → Fuller's LGV → completed (+2500 XP, 250 Crystite) (BUG-0104). NPE chain 470→474 complete in game | 17/10 04:18, Round 23 |
| **Mission 470 "Investigate Verides SIN Relay Station"** | 777 → 2640 (1 stage) → 2742 (1 stage) → 776 → completed | 17/10 04:46, Round 23 |
| Full .NET suite after Round 23 | **1542 PASS / 0 FAIL / 0 SKIP** (5 min 34 s) | 17/10 04:44 |
| **Missions 469 / 633** | 469: SIN tower → interface → completed; 633: LGV 716 → defence 718 (waves at the player's level, survived) → 691 → completed (+500 XP) | 17/10 05:00, Round 23 |
| **Mission 508 "Investigate Chosen Presence"** | 17 waypoints → Executioner (2332) spawned/killed → door controls (only terminal 3492 validates) → completed (BUG-0105) | 17/10 05:05, Round 23 |
| **NPE chain 23 complete** (469, 475, 470, 471, 472, 633, 508, 851, 636, 849) | each mission played/validated in game in Round 23; 851 flies back to Copacabana, 849 gives the Cobra XLR, chains into 815 (BUG-0106) | 17/10 05:18, Round 23 |
| **815 Everything Is Shadow** (WARCOM, zone 1100) | glider → 10 s transport → instance → Chosen Shadow Operative boss → return → +9000 XP, chains into 867; re-entry after a restart OK (BUG-0107) | 17/10 05:55, Round 23 |
| **867 / 866 / 869** (repair, perks, salvage/augmentation) | real server events (RepairRequest, SlotModuleRequest, SalvageRequest, ExecuteTinkeringPlan) → missions completed, chain up to 817 (BUG-0108). Garage UI to confirm by hand | 17/10 06:20, Round 23 |
| **817 Bathsheba** (zone 1104) and **495 Crash Down** (zone 1003, queue 2101) | transport/queue → directed content/boss → return → missions completed, chain into 743 (BUG-0109) | 17/10 09:18, Round 23 |
| **743 Razorwind** (zone 1102) | Cato → transport → directed content → wp727 → end, +11000 XP, chains into 1025 (BUG-0110) | 17/10 09:32, Round 23 |
| **1025 Red Bean Store** | store opening (bridge) + glider pad 86514 purchase (5 RB) → mission completed, chains into 751; 866/867 through SetPerks/Repair (BUG-0111). Store UI to confirm by hand | 17/10 10:02, Round 23 |
| **751 No Exit** (zone 1117) | Cato → transport → wp738 → waves → +12000 XP, chains into 837 (BUG-0112) | 17/10 10:14, Round 23 |
| **837 Safehouse** (zone 1113) | Hammer (no NPC) auto → transport → arrival → hidden row → waits for level 15 (BUG-0113) | 17/10 10:18, Round 23 |
| **837 end (level 15)** and **810 WARCOM** (zone 1101) | 837 completed at level 15; 810 Mullen auto → transport → directed content → +16000 XP, chains into 850 (BUG-0114) | 17/10 10:32, Round 23 |
| **850** (module + agent wp788) and **868** (thumper defence) | module event → proximity → +45000 XP; 868 restored → timers → wave → completed (BUG-0115) | 17/10 10:36, Round 23 |
| **747 Catch of the Day** (zone 1134) | level 17 → Harrelson → transport → 2 entry rows → Behemoth → +16000 XP, chains into 742 (BUG-0116) | 17/10 10:46, Round 23 |
| **742 Off the Grid** (zone 1106) | Harrelson → transport → directed content → +18000 XP, chains into 497 (BUG-0117) | 17/10 10:55, Round 23 |
| **497 Prison Break** (zone 1155, queue 2121) | Song → instance → level 20 → Warden → battleframe purchase → +12000 XP, chains into 861 (BUG-0118) | 17/10 11:00, Round 23 |
| **861 Faulkner** (zone 1154) | level 23 → Prince → transport → directed content → +23000 XP, chains into 506 (BUG-0119) | 17/10 11:11, Round 23 |
| **506 Icebreaker** (revalidated) and **862 Agrievan** (zone 803) | 506 → +20000 XP; 862 level 28 → Finch → transport → directed content → Agrievan → completed (BUG-0120) | 17/10 11:16, Round 23 |
| **491 Unearthed** (zone 864, queue 2102) | level 30 → LeRoy → instance → Colossus → completed (BUG-0121) | 17/10 11:27, Round 23 |
| **863** (zone 1151) and **direct Sertão entry** | 863 Bruce (FOB Sagan) → transport → double boss → +33000 XP, chains into 502; entry without an outpost → arrival outpost, no more bounce to New Eden (BUG-0122) | 17/10 11:31, Round 23 |
| **502** (revalidated) and **1010** (zone 1171) | 502 → return to Sertão without bounce, +22000 XP; 1010 level 38 → Dunai → transport → 2 entry rows → Gatekeeper → completed (BUG-0123) | 17/10 11:44, Round 23 |
| **507, 536, 1045** (end of the Accord campaign) | 507 Rasheed → Razor's Edge → +25000 XP; 536 dropship wp703; 1045 beacon auto → transport 1181 → Septix → completed (BUG-0124) | 17/10 11:56, Round 23 |
| **Original mission voices and scripts** (Round 24) | client dialogues played (portrait + subtitles); 810 and 837 replayed with their original script end to end (BUG-0125) | 17/10 14:39, Round 24 |
| Teleport to zone 12 | refused (`IsPlayableZone` guard) | Round 20b |

## Validated by exhaustive automatic sweeps (TestDrive, real client)
| Sweep | Result | Evidence |
| --- | --- | --- |
| `exhaustive.all_abilities` | PASS | `mcp_20261014T130039`; re-PASS after the Charge fix (Round 22k, `r22k_abilities`, + all_deployables 3902/3902, 401 unit tests) |
| `exhaustive.all_deployables` | 3902/3902 PASS | `mcp_20261014T141322` |
| `exhaustive.all_npcs` | 3109/3109 PASS | `mcp_20261014T144341`; re-PASS Round 22k (`r22k_world`) |
| `exhaustive.all_thumpers` | 61/61 PASS | `mcp_20261014T151331`; re-PASS Round 22k (`r22k_world`) |
| `exhaustive.all_machines` | 1st pass: 180+ machines OK; 2nd pass (`machines_r22`): **GameServer AccessViolation** in Bepu BroadPhase after ~96 machines → fix (`SimulationGate` lock + NaN/double-body guards); 3rd pass `machines_r22b`: **PASS 267/267, 0 server error/exception** | Round 22f; 267/267 re-PASS Round 22k (`r22k_machines2`) |
| `exhaustive.all_items` | 60125/60125 items created/removed, 0 server exceptions; only failure: the client stopped answering a few times under the load (agent came back) | `exh_r22` |
| `exhaustive.all_items_used` | 25,950 items used/equipped, 0 failures (stopped at id 104649 at the owner's request, to resume) | `exh_r22` |
| Standard scenarios (agent/protocol/tandem/release) | 18 PASS, 5 structural SKIP | Round 21 |

## Validated outside the game (build / tests / package)
| Item | Result |
| --- | --- |
| Release build, .NET 10 | 0 errors; servers on runtime 10.0.9 without errors |
| Targeted tests (filter `r13/test_filter.txt`) | 356/356 on net10.0 |
| Item identity across logins | synthetic tests + 2 real characters (257/258 items) |
| Portable package `D:\DevBackups\pin_pkg_r22_net10` | Initialize OK, Smoke PASS, `StartServers.bat` starts the 3 servers |
| GDPR erasure `--erase-account` | tested on a copy of ServerData |
| Legal pages `/legal/privacy`, `/legal/terms` | HTTP 200 |
| Flagged NuGet dependencies | resolved (Caching.Memory 9.0.20, SQLitePCLRaw 3.0.2) |
| Git | branch `release/2026-10-14` (a7e7e84, 1bffa30, f30bf0c) |

## Known and accepted (do not investigate again)
- "Failed to find the current battleframe in the elitelevels cache" at login: client RE 0x8d7a80 / 0x8a09d4 — the cache is
  reset on "Entering match" on the client side, then filled at ClientReady; a single transient error, no effect.
- `OnInventoryEntryChanged` (PaperdollSlotting) during sweeps: retail Lua bug (missing widget) — guard added in
  `client_patch/.../PaperdollSlotting.lua` and in the local installation.
- 404 AssetStream 00180091/00213608.bnk, "visual record 0", missing poses/omesh: files absent from the client installation.
- `all_battleframes`: the Lua loadout-change API requires a user action; harness limit.
- Copacabana repair station: positions from the 2016 captures, server interaction present.

## TO DO (not validated)
- **Round 25 (20/10)**: `exhaustive.all_items` **PASS 60,125/60,125** (runs `release_20261019_2240` + `r25_all_items_resume`, client restarted 6× automatically). Spawns: 21 instance entries + 21 respawns OK, 173 waypoints audited (BUG-0137), 4 fixed. Spawn tables 23/77 (205723 and 627073 checked in game).
- (historical) `exhaustive.all_items` rerun on 19/10 (`Tools/testdrive/runs/release_20261019_2240`): **FAIL**, 21,700/60,125 items, client unresponsive around ids 99904 and 100104 (agent timeout). To resume from 100104 after diagnosing the client freeze (deferred at the owner's request).
- Round 25 (20/10): original scripts/voices wired for the 12 remaining instances (BUG-0125). Validated in game: 836 complete (sequences rows 2-13, Fuller/Aero voices, Chosen waves, outro, +17,000 XP) and the start of the 1045 sequence (Dr Fong). The other 10: unit tests only, to play line by line. 495: instance texts missing from the client data.
- Server collision outside the hubs: `LoadMapsCollision` stays `false` by default (checked 20/10).
- Fire/abilities: validated through physical input (Round 23); several simultaneous clients with physical input is not feasible on a single PC (one window focus).
- Dungeon content (doors/consoles 838…); spawn tables: 8 summons rebuilt (Round 23); inventory on 19/10: 77 abilities, 20 tables rebuilt in total (12 added on 19/10, see APPROXIMATION_REGISTER), the rest without source text.
- [x] `Firefall:OperatorContact` filled in (29/10, `MSDOS10 via https://github.com/toskaman/PIN/issues`; `/legal/privacy` shows the contact, `/legal/terms` too).

## Tools / restart notes
- Public ports (NAT, lag relay): `ServerData/public_ports.json` (`{ "Matrix": p, "GameServer": p }`); the test file was renamed `public_ports.json.lagtest-disabled`.
- Long sweeps: `python -m Tools.testdrive run <scenarios> --all --launch --out <folder>` started outside MCP; make no other MCP calls meanwhile.
- Lag: MCP tools `network_start` (relays 26000→25000 and 26001→25001) + `public_ports.json`.
- Test accounts: testdrive@ … testdrive6@pin.local, local QA accounts only (characters Ares Operative, AresWingman, AresThird…AresSixth).
- Git: branch `release/2026-10-14` pushed to `origin` (29/10 `3a413bb`; public since 24/12), `upstream` is up to the owner.
- 2026-10-18 Round 24b: `dungeon.walkthrough` (21 missions) + `spawn.audit` (36 zones, real client) - BUG-0131 fixes; re-verification run `Tools/testdrive/runs/r24b_verify`.
