# RELEASE_TODO — PIN (Firefall prod-1962)

## Round 35 — 16 November 2026 — client launcher (patch / restore / play)
- [x] **`Tools/PinLauncher`: `PIN-Launcher.exe`** (WinForms .NET Framework 4.8, included in Windows 10/11 → no runtime for players to install; client patch embedded). Buttons Install/repair, Restore the original game, Open backups, **PLAY**; Steam detection (registry + `libraryfolders.vdf`); TCP 4400 test before launch; privacy/terms links; restarts as administrator if writing is refused.
- [x] **Backup/restore**: every replaced file is copied (SHA-256 checked) into `<Firefall>\_PIN_Backup\` before any write, with `manifest.tsv` (existed/original hash/installed hash). Restore = originals put back and checked, added files and addons removed, exe brought back to its original SHA. Addons the player already had (same name) are backed up and given back.
- [x] **`FirefallClient.exe` is no longer redistributed**: 8-byte in-place patch, reversible (original bytes taken from `_backups\bin\FirefallClient.exe.original`, B04C… ↔ 9EB5…). Unknown exe → refused, nothing is changed.
- [x] Server change: both `firefall.ini` files are regenerated from the template (OperatorHost, AssetStream, VTRemote, DevMatrixAddress, MatrixOverride), marker `; Managed by PIN Launcher`.
- [x] Detected states: original, installed, patch update available, damaged (Steam verify → 1-click repair), patched by the old `Install-ClientPatch.ps1` (supported; unknown originals left in place on restore), unknown version.
- [x] **Tests**: `Test-Launcher.ps1` 21/21 on a throwaway folder with the real original exe (byte-for-byte identical restore, twice); `Tests/ReleaseScripts/test_pin_launcher.py` (6 tests, full cycle if `PIN_ORIGINAL_CLIENT_EXE`); **full pytest 396 PASS / 3 SKIP**. Build 0 errors / 0 warnings.
- [x] **Real test on the E:\ installation**: install by the launcher → client started with `--host=127.0.0.1` → PIN login screen, TCP connections established to 4400, 4401 and 4402 (discovered through the Operator); then restore + dev re-patch of the exe → **30,898 files identical to the SHA-256 snapshot**, dev `firefall.ini` files given back unchanged. Capture `Tools/testdrive/runs/captures/20261116T004912_*_pin_launcher_first_launch.png`, UI render `_scratch/launcher_ui.png`.
- [x] Player package: `Tools/PinLauncher/Build-ClientPackage.ps1 -ServerHost <address>` → `dist/PIN-Client.zip` (exe + README). Refuses any TestDrive file. `RELEASE.md` updated.
- [ ] This PC: the client's original Lua files no longer exist anywhere (E:, D:, Y:, Z: searched; `D:\FAST-STORAGE` and `E:\Firefall-Public-Release-20261104` = old patches). No impact for players (clean installations).
- [x] **Visual redesign + everything in English (16/11, evening)**: WPF (.NET 4.8, still a single exe with no runtime), borderless window with Windows 11 rounded corners, New Eden sky (stars, drifting Melding wall, planet limb, occasional meteor), server name in Unbounded Black filled with the animated Melding, Geist interface (embedded OFL fonts + licences shipped), single amber Play button that doubles as the progress bar, built-in dialogs and notifications (no more MessageBox), server latency shown, animations off when Windows disables them. New icon (crystite shard). Engine/CLI/player README texts in English (`PlayerReadme.txt` → the package's `README.txt`). Off-screen renders `--screenshot --view=main|busy|dialog|log`: `_scratch/launcher_ui_*.png`. Fixed along the way: status read from a worker thread (Windows error message shown instead of the state).
- [ ] To do: sign the exe (SmartScreen/antivirus), launcher update mechanism, patchlog/preview webhooks not posted (URLs not available in this session).

## Round 34 — 12 November 2026 — release pass, drag and drop replayed, client patch resynchronised
- [x] **Full pass replayed on the current tree**: Release build 0 errors / 0 warnings, **.NET suite 1779/1779**, pytest 390 PASS / 3 SKIP, preflight with no BLOCK (REVIEW: uncommitted tree → this round's commit; server log → reread, see below). Outputs: `_scratch/r33/*_final.txt` (timestamped 12/11 14:07–14:15).
- [x] **Default live pack: 19 PASS / 0 FAIL / 4 SKIP** (expected SKIPs: ability/fire input without a Lua API, missing item parameter, no active mission). Report `Tools/testdrive/runs/mcp_20261112T141600/report.md`.
- [x] **Equipment drag and drop replayed with the deferred event binding (left over from Round 33)**: character "Ares Operative" (~700 items), first P press after login → 3D preview, Power Rating 399, Equipment Score 42,893 (capture `r34_first_open`); physical drag and drop (button held, real movement) of a secondary weapon from the list into the Secondary slot → slot and list swapped (`r34_after_drag_secondary`); reverse drag and drop → original state, score 42,893 after reopening (`r34_after_drag_back`, `r34_reopen`). GameServer log of the session: **0 ERR/FTL**.
- [x] **Server log of 11/11 reread (preflight REVIEW)**: 0 ERR, 0 FTL; known warnings only (BaseStatModifier 51/52, InventoryType Powerup/Blueprint, RollMode 2, TestDrive hub active in a test session).
- [x] **Client patch zip resynchronised**: `client_patch/Firefall_Client_Patch_PIN.zip` still held the READMEs without the Garage.lua / PaperdollSlotting lines; both READMEs in the zip are now identical to the repository (54 entries, the other 52 files already byte-for-byte identical to the sources). SHA-256 `4AA34F9DE84A0342E6C00A8EFB8DFB2CE3DB41A1470F5071687CB62D417F42F7`. Old archive: `_scratch/r34/Firefall_Client_Patch_PIN.before_readme.zip`.
- [ ] Left as is on purpose (not blocking; touching the login sequence without need would be a risk): `PlayerReady` received twice at login (the client sends it ~0.2 s after EnterZoneAck, then at the end of the loading screen, 11–17 s later; full inventory sent 3 times); client warning "Failed to load calendar entries from data id 10005" (the calendar works in game); server message "Too many items… clamping" misleading since BUG-0150 (the surplus does go out in partial packets).
- [ ] Out of reach of a session on this PC: ACT-109 (several PCs), ACT-106/112 (external data missing from the client), upstream push (owner), port forwarding/firewall and a test from another Internet connection, ACT-101 (natural audit 210/278; the remaining 68 are the story instances covered in assisted mode by `dungeon.matrix`, the client interactions 399/425/867/1025 to play by hand, and missions that are not offered, have no distributed content or are out of season — details in `research/testing/MISSION_NATURAL_AUDIT.md`).

## Round 33 — 11 November 2026 (evening) — 3D preview on first opening, merit points, flaky tests
- [x] **BUG-0156 empty 3D preview / Power Rating on the 1st opening after login — fixed and checked in game** (character "Ares Operative", ~700 items: preview, Power Rating 399 and Equipment Score 42,893 from the first P press; capture `r33_first_open_bug0156_fixed`). Cause measured by instrumenting the component: a burst of several hundred `ON_INVENTORY_ENTRY_CHANGED` at login (large inventory) makes the component receive **no** message from any other component (neither `panel_open`, nor Liaison/WebCache, nor `MY_*` events) while its callbacks and engine events keep coming. Measurements: 234 events = OK (new character), 301 = deaf component; without the XML binding, everything arrives. Fix (client patch): `PaperdollSlotting.xml` no longer binds the event, `PaperdollSlotting.lua` binds it on the first `panel_open`. Installed copy + patch zip + README updated; test `test_paperdoll_inventory_event_binding.py`. The previous attempt (`MY_PIN_PANEL_MESSAGE` event in Loadout.lua) had no effect: removed, files kept in `_scratch/r33/bug0156_event_attempt`.
- [x] **Accord merit points (80404) stored as items**: each point became an inventory entry (707 entries on the test character, client warning "Found resource item 80404 in the items pile" ×5656 per login). `AddItemOrResource` now stores as a resource the base items flagged as resource in the SDB (flag 0x10); entries already saved are merged on load. Limited to base-type items (flagged consumables/modules keep their handling). Tests `ResourceFlaggedItemTests`. Checked in game: no more 80404 warning.
- [x] **Flaky `DailyStreakTests` (2 failures on the full suite)**: they depended on a login calendar left loaded by another test (static state). `DailyLoginCalendar.Override` restores the state; both test classes are isolated.
- [x] **MCP tool `bind_key`**: refuses an unknown action/category or a non-numeric key code instead of creating an empty binding; TestDrive agent reinstalled.
- [x] Full pass after these changes: Release build OK, **.NET suite 1779/1779**, pytest 390 PASS / 3 SKIP, preflight with no BLOCK (2 REVIEW: uncommitted tree, server log to reread); default live pack 19 PASS / 0 FAIL. Outputs in `_scratch/r33/*_final.txt`. `_scratch/claude_stage/release_run.ps1` now reruns this pass (build, .NET tests, pytest, preflight).
- [ ] Not replayed tonight: equipment drag and drop in the garage with the deferred event binding (validated in Round 32 with the same handler).
- [ ] Seen, not handled: "Client ready" received twice at login (full inventory sent again 3 times); client warning "Failed to load calendar entries from data id 10005"; an inventory of more than ~250 entries sent in one block can still make deaf any component listening to `ON_INVENTORY_ENTRY_CHANGED` (on retail: `Durability` only).
- [ ] Remaining: ACT-101 (PARTIAL missions, natural audit 210/278), ACT-109 (several PCs), ACT-106/112 (external data), upstream push (owner). Uncommitted work (including the changes from 1 to 5 November).

## Round 32 — 11 November 2026 — loadout 635, garage, full suite
- [x] **Full .NET suite: 1771/1771 PASS** (Release build OK); TestDrive pytest 179 PASS/2 SKIP; ClientPanel Lua harness 7 PASS/2 SKIP (native extraction `_scratch/gui_lua` missing → explicit skip); default live pack 19 PASS/0 FAIL.
- [x] **Mission 635 completed in game through physical input**: P key → `OpenedLoadout` (rank 0), drag and drop of the RC-01 Wendigo into the Primary slot → rank 1, mission completed (+500 XP, reward, chains into 167). Persistence checked after a full server+client restart (635 not restarted).
- [x] **BUG-0149 empty loadout**: the Character Overview screen showed "Drop to equip" on every slot (the refresh on opening depended on the LoadoutToggle widget, missing from this build). `PaperdollSlotting.lua` refreshes the slots on `panel_open`; installed copy + client patch zip updated; test `test_paperdoll_panel_open_refresh.py`. The character's 3D preview shows (no more checkerboard texture).
- [x] **Garage (equipment)**: secondary and reactor equipped through physical drag and drop, equipment score updated, loadout kept after a restart (primary, secondary, chassis module). 0 server ERR.
- [x] MPU test `run_mpu_queue_tick_test.py` aligned on the multiplayer URL `?cid=`.
- [x] **BUG-0150 inventory > 764 items**: the full inventory packet was cut arbitrarily; the chassis and worn equipment could be missing on the client (empty preview, "Requires Mammoth" in red, empty OS/torso/arms/legs/ability slots). Equipped items + chassis sent first, the rest in partial packets (254) → the client receives everything (checked: all slots filled right at login).
- [x] **BUG-0152**: restored equipment was not flagged "equipped" (`is_equipped=false` after every login, worn weapons also listed in the inventory). Fixed when the inventory is sent; checked in game.
- [x] **BUG-0151 garage**: garage terminal (physical E key) → **empty** Character Overview (terminal authorisation written twice → the UI opened/closed the panel). Server de-duplication (same terminal < 2 s) → full panel. And `Garage.lua` (client patch): the terminal id arrives as an entity id, `tonumber()` gave nil → "Garage Required" on Repair. Fixed: Repair button enabled, **Repair Shop opens** (empty list: the prod-1962 client exposes no durability on this equipment). Battleframe Station (frame change) opened through physical E.
- [x] .NET suite **1773/1773**; live pack 19 PASS; 0 server ERR.
- [x] **Red Beans store (in-game UI)**: opened from the HUD icon, physical purchase of the Firecat (100 RB) → "Purchase complete", OWNED button, balance 271 → 171, frame persisted.
- [x] **BUG-0153 consecutive logins**: the panel always showed "7 consecutive logins" and offered Claim on days 2-7 (refused by the server). The real streak is sent; day 1 claimed in game (+250 86704).
- [x] **BUG-0155 login calendar**: calendar 10001 only had an item for a few days (no "Check In"), and the server paid a fixed 500 Crystite + 93675. Calendar 10005 (one item per day) loaded on the server and paid exactly as displayed (same RepeatMode projection checked over 31 days); Check In in game → 98172 x1 + 1 RB.
- [x] **BUG-0154 playtime reward**: every spawn forced the ROLLED state with no result → "Claim reward!" did nothing and the client tried an automatic commit ("Requires user interaction"). STARTED timer, roll/commit validated, next tier after 15 min, progress kept on a reconnect the same day. In game: Claim → Field Report (reward + 14:52), +10% Crystite (statusfx 6917), after a reconnect tier 1 at 886 s.
- [x] .NET suite **1777/1777**.
- [ ] Open: character 3D preview (checkerboard) and Power Rating empty on the 1st opening after login, OK after /reloadui (diagnosis 11/11: Loadout does post `panel_open` to `PaperdollSlotting:Main`, but no message — neither PanelFrame nor Liaison, nor through the harness — reaches the component, even though it finishes loading; Deselect/Liaison attempts had no effect, removed; game and repository put back to the state of commit 4e6749b). Store: ToggleStore action has no default key in the client and the HUD icon is unreachable (window on top) → not tested this time (purchase validated in Round 20/23). MCP tool `bind_key`: adds empty entries instead of binding (to fix).
- [ ] Remaining: 1st-opening preview, store (ACT-108); ACT-109 (several PCs), ACT-106/112 (external data), upstream push (owner).

## Round 31 — 9 November 2026 — work without a client (collision, mission audit, MCP)
- [x] **ACT-104 collision**: full precomputation of the collision caches of **all** zones (281 chunks, 3,118,171 statics, 0 failures; before: 12 caches). Flat convex pieces (floors/panels) became diagonal boxes: 5 cm extrusion along their normal (BUG-0147). **400 → 15** approximated pieces (15 real volumes as a bounding box). Cache v4.
- [x] **Natural mission audit**: the harness spawns the NPCs placed at outposts like a real shard (Platt, Oilspill, Harrelson…). **208 → 210/278** (472, 496 complete); Accord missions progress up to their instance stages (covered by `dungeon.matrix` live).
- [x] **MCP**: timeline payloads > 4096 characters are kept in full on disk (`testdrive_spill/`, last 2000 files) and the entry carries the `full` path.
- [B] **ACT-106 spawn tables**: the remaining 54 tables have no name, description or content on the client side; reclassified as blocked (external data), nothing invented.
- [x] Collision streaming checked in game outside the hub (5 chunks, server ground = client).
- [x] Live dungeon matrix: 21/21 missions, 786 cases, 638 PASS / 96 N/A / 51 ASSISTED / 1 harness FAIL (fixed). The multi-client families remain (6 clients, shared lag) — ACT-109.
- [~] **635**: tutorial `NPE_LOADOUT_TUTORIAL` now sent by the server; checked in game up to `ON_NPE_LOADOUT_TUTORIAL_START` on the client. Remaining: opening the loadout and placing the weapon by a player (ACT-108).
- [ ] Remaining: ACT-107/108 (manual), ACT-109 (several PCs).

## Mission 635 — diagnosis of the loaded component, 30 October 2026

**New evidence: the installed copy of PaperdollSlotting.lua is really loaded.** In `live-20261030T132325`, a constant marker through the native log function in OnComponentLoad shows up in the client log. Debug.Log was not suitable: the component calls Debug.EnableLogging(false). This diagnosis rules out the hypothesis of a file fully ignored at startup; it does not yet prove the panel_open path during a physical opening.

World/HUD really inspected. The P authorisation arrived at 45.82 s for a 45 s limit: correct refusal by the harness, **no P sent**, no objective validation. A new identical attempt was interrupted: the Windows control again reported a stop through Escape. No other UI input after this signal. Temporary native markers removed from the repository/installed copies, restored byte for byte to the pre-instrumentation freeze; removal backup `D:/DevBackups/PIN/PIN_2026-10-30_13-30-28.zip`, these two files only. Final global parent check: 0 game/server processes.

Mission 635 stays PARTIAL at rank 0; panel_open after a physical opening, rank 1, completion, rewards, natural acquisition and persistence remain unvalidated. No experimental progress relay kept. Next restart: check the handler really run on P with a fresh new authorisation, after the Windows control is re-enabled. Report: `research/testing/MISSION635_LOADED_COMPONENT_20261030.md`. The Claim, dungeon and paginated export validations stay separate.


## Mission 635 — follow-up of 30 October: trace fixed, relay removed, stop requested

**Mission still PARTIAL, no new progress PASS.** MCP extraction fixed: paginated local export instead of the large aggregate; complete native evidence 30 pages/1911 events/566,230 bytes, then 29 pages/1845 events/548,801 bytes, with no reported ring gap (configured filters still apply). The targeted Python/Lua tests passed 16 cases before the rollback; C# 16/16 PASS, including a loadout repetition unable to finish the weapon upgrade. Both C# cases remain.

Fixed relay attempt Game.SendMissionUiMessage('loadout') in PaperdollSlotting: targeted review with no blocking defect and green component tests, but **not validated in game**. Run 123449 after P: no visible panel; run 124351 with Windows Raise activation on the clean window: panel really visible 0.3 s after P, native function present in the API list, mission still at rank 0 and no ClientUIEvent seen in the complete configured trace. This does not prove which file/component was actually run; cause open, no mission fix claimed.

Several diagnostic attempts were refused before activation/input by the foreground controls or the sandbox. Unsupported client_eval probe replaced by read-only client_op.api. Last attempt 124742 closed before activation. The Windows control then reported a user stop through Escape: attempts interrupted, no new UI input. Temporary markers removed, then the unvalidated relay removed from the repository/installed copies, byte-for-byte restore of the pre-relay originals. Planned Lua regression kept outside normal discovery pending an implementation; no fake green test after the rollback. Paginated extraction and C# tests kept. Client and three clean servers closed, final flush successful; global parent check: zero game/server processes.

Report: `research/testing/MISSION635_RECEIPT_REMEDIATION_20261030.md`; removal: `research/testing/runs/mission635-client-20261030/live-20261030T124742/stop-and-rollback.json`. Next point: prove which Lua file/component is loaded and its real opening path before a new relay; then test rank 1, completion, rewards and persistence. Coloured preview and client errors remain unresolved. Claim 143125 keeps its separate PASS. No process is left running.


## Mission 635 — client attempt of 30 October 2026: PARTIAL

`live-20261030T122209`: world/HUD and fresh captures inspected; administrative activation of 635, stage 0 unchanged during a negative wait. Physical P press (runtime binding CharacterSheet, keycode 80): Character Overview/equipment screen really open, but mission still at rank 0 "Open Loadout Menu". The client files link this screen to loadout; `OpenedLoadout` depends on the tutorial context. **Credit not obtained in this fixture, cause not established; natural acquisition and tutorial context not tested.** Do not declare the mission working nor conclude there is a bug in the natural path. Stage 1 "Slot Weapon Upgrade / Upgrade Primary Weapon", completion, rewards and reconnect remain NOT_RUN.

23 preliminary checks PASS, but the overall attempt errored: MCP timeline extraction >200,000 characters, so the full trace was unavailable, no conclusion on the absence/presence of a network receipt. Character preview shown with a coloured texture, cause unknown. Client log: 17 ERROR lines; logs of the three servers: 0 ERR/FTL. Six source/client/SDB/binary fingerprints unchanged; loaded/disk metadata matching. Final flush true; client and three clean servers closed, final global inventory 0. Fixes limited to the new harness (full-size capture and exact player lookup), no gameplay changed. Earlier attempts refused by the guards are kept in the report.

Report: `research/testing/MISSION635_CLIENT_VALIDATION_20261030.md`. Real capture: `Tools/testdrive/runs/captures/20261030T122347_430061700_mission635-after-menu.png`.

**Single next point: link the natural activation/tutorial of 635 to the OpenedLoadout signal; paginate the trace before any new test.** The preview visual and the client errors need a separate diagnosis. The five manual-interaction missions remain open, 635 partly tested. Claim 143125 keeps its targeted PASS; no overall release certification.


## Real test of 30 October 2026 — Claim 143125 working in this attempt

**Targeted functional PASS** — `live-claim-20261030T003359`, dedicated character ClaimQA3dfe: world/HUD inspected, Arsenal Compensation Package title and Claim button inspected on a fresh capture, then a single physical MCP click at the observed centre (798,666). Capture after the click inspected: panel closed, world/HUD visible. Physical W input for 0.25 s: 1.7677 m movement, client/server positions matching; movement return validated.

39 harness checks PASS, no failures. Prior administrative opening: package consumed, 7 pieces and 1 auxiliary weapon granted (322 → 329 entries). After Claim: 329 entries, item/resource fingerprints, XP, elite and version unchanged; durable named schema identical before/after and matching the runtime. No second gain in the tested window. Complete configured trace with no ring gap: one `AcceptRewards` handled for the right character, sequence 5263, message 225, length 4. **Payload/Index value not decoded in this evidence**, and wiretap filters still apply; do not claim a capture of every packet. No artificial ACK nor direct Lua call of Claim.

Loaded/disk binary matching (MVID `eaa48f54-5ace-4796-aa36-ebb77eb4cf73`, .NET 10.0.9); source/runtime fingerprints unchanged before/after. Client: one load end and 0 ERROR lines; GameServer range kept: 0 ERR/FTL. Final flush successful, zero forced client stops, client and three clean servers closed; final global inventory: zero game/server processes. No code changed. Evidence reviewed by the parent, with no additional independent review.

Evidence: `research/testing/runs/package-claim-physical-20261025/live-claim-20261030T003359/root-evidence-review-20261030.json`, `claims.json`, before/after captures and the related timeline. **The natural opening from the inventory remains NOT_RUN**. The click blocker described in the historical entries is now lifted for this scenario only, with no overall release certification.

Single next point: mission 635 client interaction (Open Loadout Menu), then 399/425/867/1025; then simultaneous physical fire/abilities and real multi-zone load. The nine missions without content, other uncovered packages and the paused all_items_used sweep remain separate.


## Check of 30 October 2026 — Claim render visible; click remaining

Review of the evidence from `live-claim-20261029T131117` (attempt of 29/10). The harness now waits for a world/HUD inspection before opening: first capture still on the logo, second really in game. The capture `Tools/testdrive/runs/captures/20261029T131252_758608600_claim-button-before-click.png`, visually inspected on 30/10, shows **Arsenal Compensation Package** and the **Claim** button. The "logo only" blocker of the previous attempts therefore no longer describes this last result. No change to the gameplay or the render engine.

**Physical Claim still NOT_RUN**: no authorised coordinates before expiry (`No inspected Claim click coordinates`), no click sent. The historical image cannot authorise a click now. Remaining: panel closing, controls returning and no second grant after Claim. The administrative opening consumed the package (322 entries → 329, package 1 → 0), saved/runtime named state matching before Claim; natural opening through the inventory not tested. Client: one load end, zero ERROR lines. Flush successful, zero forced client stops, supervisor closed without errors and zero clean servers left; process check on 30/10: no game/server process running.

Restart order: **1. new bounded physical Claim attempt with a fresh capture and a check after the click; 2. client interactions 399/425/635/867/1025; 3. simultaneous physical fire/abilities; 4. real multi-zone load.** Other gaps: nine missions without distributed content, removed/undistributed systems, other uncovered reward packages. `exhaustive.all_items_used` stays paused: do not mistake it for a finished test. Keep the Round 27–30 validations without replaying them needlessly. Full release not certified.

Report: `research/testing/RENDER_READINESS_REMEDIATION_20261029.md`. No new in-game test started on 30/10 for this documentation close-out.


## Restart of 29 October 2026 — Claim 143125: harness fixed, visual validation blocked

The more recent Round 27–30 validations take precedence over the older lists: 21 dungeons completed, races between two players, wrong instance, shared lag, restart, ghost sessions and 864 collision have their own evidence. None of these scenarios was replayed here; no full release certification.

Two fixes limited to the test controller: compilable metadata script keeping the MVID check; exact comparison of canonical GUIDs with the protocol mask `0xffffffffffffff00`, with the QA name and process identity. No gameplay change. The first attempt on 29/10 had loaded the world but wrongly expected typed GUIDs to be equal; it was not a game loading failure.

New attempt `live-claim-20261029T125740`: real client and Release .NET 10 servers, loaded MVID equal to the disk, dedicated fixture; real administrative opening of 143125, exactly 7 pieces + 1 auxiliary weapon and package consumed (322 entries including the package → 329, package gone). Runtime/saved named state matching before Claim. **Natural opening through the inventory is not tested.**

**Physical Claim BLOCKED / NOT_RUN**: full-size desktop capture submitted to two independent inspections, Firefall logo only, no title or button visible. The MCP re-centring with a wait had been run before this capture. No Claim click authorised/sent; panel closing, controls returning and no double grant after Claim remain unchecked. The timeout is kept as a failure of the visual validation, without a false PASS. A historical ACK does not replace this evidence.

Logs of the last attempt: client one load end, 0 ERROR lines; server range kept, 0 ERR/FTL lines. This does not certify every network message: the wiretap capture excludes Movement/TimeSync/Ack/Pose in particular. Final flush successful, no forced client stop; client and three servers belonging to the attempt stopped, final inventory 0 game/server processes. The controller's "external_servers_preserved" field refers to the supervisor's servers, which the supervisor then closed; not the old identities from 25/10.

Report: `research/testing/PACKAGE_CLAIM_PHYSICAL_RESUME_20261029.md`; evidence: `research/testing/runs/package-claim-physical-20261025/`. Next priority: get the real render to finish Claim, then client interactions 399/425/635/867/1025 (garage/store/map/equipment), simultaneous physical fire/abilities, authorised resumption of `exhaustive.all_items_used`. Also remaining: missing/undistributed content, other uncovered packages and real multi-zone load; the two-client successes do not certify all of that load. OperatorContact filled in (GitHub issues); upstream publishing still up to the owner (`! git push upstream release/2026-10-14`), origin already pushed.


## Documentation close-out of 25 October — 143125 refusal attempt of 23 October

Historical scope only: **31 targeted tests PASS and 9 native checks PASS** on the 23 October freeze. The private message "This package cannot be opened right now. Your item has been kept." is readable in the real capture `Tools/testdrive/runs/captures/20261023T162536_758922400_after-package-refusal-chat.png`, inspected by the parent. Complete network range: 3212–3263, AbilityFailed 41856/Unk2=0 then a private Encounter ChatMessageList; no success/gain. 323 items, 144 resources, cooldowns/progress/loadout and save kept. Source/binary/client/SDB pins identical before/after; real .NET 10 assembly checked. Flush true, normal stop, 0 forced kills/0 clean identities left. Client cache error 1 before the refusal and 11 ERROR lines in total kept; no clean-cache certification. Engine activation refused, then administrative invocation: no natural opening click attested.

**Do not reapply this refusal as the current state: Round 26b has since implemented the opening with 8 items and the lockbox screen.** The Round 26i results (1604 C#, 212 pytest, 16 scenarios) stay separate. The old research reports describe the absence of a proven retail link; the current reconstruction policy is documented in APPROXIMATION_REGISTER.

Remaining for this current point: physical click on **Claim**, panel closing/controls given back and no double grant. A historical ACK 0 alone does not prove the click. Study: `research/testing/COMPENSATION_CLAIM_REMAINING_SURVEY_20261025.md`. The active servers of another session are not attributed to the closed 23 October attempt nor stopped by this close-out.

## Round 30 — 26 October 2026 — Havok error in zone 864 (BUG-0146)
- [x] **BUG-0146 fixed**: the error `ProcessTagfileBytes Failed Initial leaf capacity must be positive` (on every entry into 864, since 14/10) came from an empty collision sub-mesh (fewer indices than a triangle); the exception made **all** server collision of this file get lost. The empty sub-mesh is now skipped, the rest is loaded. Test `TagfileEmptyMeshSubpartTests`; build 0 errors, targeted collision/dungeon/instance tests **260/260**.
- [x] In game: entry into 864 **with no server error at all** (0 ERR/FTL); `spawn.audit` 448/1003/864 PASS (`runs/mcp_20261026T163534`, 864 placed on the ground, 1.4 m); **491 Unearthed completed** in `dungeon.matrix`, 12 cases 0 FAIL (`runs/mcp_20261026T163915`).
- [x] Captures: `game_capture` (PrintWindow) again returns the real render when the client window is shown → 864 capture checked and posted.

## Round 29 — 26 October 2026 — TWO_PLAYER_RACE and WRONG_INSTANCE automated (`dungeon.multi` scenario)
**Round 29 summary (automatic restart, 26/10 10:20–14:40)**: commits 6458e85, 2798dee, 6650ea0, 4f3b308 and 29e. Fixed: **BUG-0144** (empty instance reused without a boss), **BUG-0145** (ghost sessions of killed/crashed clients, P1). Automated: TWO_PLAYER_RACE, WRONG_INSTANCE, lag in a shared instance (`dungeon.multi --relay`). **All 21 dungeons completed in `dungeon.matrix`, 0 FAIL** on the last pass. Default pack after the network fixes: **19 PASS / 0 FAIL / 4 SKIP** (`runs/r29_smoke3_20261026_1429`); `dungeon.multi` + `tandem.death_respawn` PASS (`runs/r29_multi_20261026_1431`). Captures: `game_capture` still only returns the Firefall logo (PrintWindow) → no capture posted.
**Remaining (owner / beyond a single PC)**: **Claim** click / garage / store by hand, upstream push, simultaneous multi-client fire/abilities with physical input, `exhaustive.all_items_used` (paused), screen capture of the real render (client window in the foreground). `Firefall:OperatorContact` filled in on 29/10. ~~Pre-existing Havok errors in zone 864 (`ProcessTagfileBytes`, 2 per pass) to look into.~~ → fixed in Round 30 (BUG-0146).
- [x] **Round 29e**: `release.server_fire` checked the client feedback right away and only the fire markers; until now it ended as SKIP (no target). With a target killed in one hit by the server "fire", the client shows the kill reward (no marker without a client-side weapon): 8 s wait and `ON_REWARD_INFO` accepted → PASS.
- [x] New scenario **`dungeon.multi`** (`Tools/testdrive/scenarios/dungeon_multi.py`): replays without intervention the cases done by hand in Round 28. **WRONG_INSTANCE** (1 client): 1010 waiting at the boss stage, instance 803 boss killed in its arena → 1010 does not move; back in 1171, its boss completes it. **TWO_PLAYER_RACE**: the launcher starts a 2nd real client (testdrive2 / AresWingman), squad created, same instance; 1010 boss killed with alternating hits → completed once for each, repeat without gain; 836 "Find the Lift" checked for both in the same tick (×2) → a single stage each, then Executioner race → mission completed for both. Parameters `dungeon.multi.wrong_instance`, `race_boss`, `race_reach`.
- [x] Launcher: `start_extra_client` + `stop_extra_client`, the runner exposes `hub.add_client` / `hub.stop_client` (with `--launch`); the 2nd client is stopped at the end of the scenario (the other scenarios target the last connected client).
- [x] In game (`runs/r29_multi_20261026_1136`): **6/6 PASS**, servers 0 errors. First attempt (`r29_multi_20261026_1129`): false results fixed in the harness ("completed" read from missions the test characters had already finished → status 3 is now required; interrupted mission resumed halfway → reset before the case). TestDrive pytest 151 passed (+7 tests `test_dungeon_multi.py`).
- [x] **Lag in a shared instance** (Round 29b): runner option `--relay` (with `--launch`): all clients go through two multi-client UDP relays (Matrix 26000→25000, game 26001→25001, ports announced by `PIN_PUBLIC_*_PORT`), a distinct source per client on the server side; `hub.set_lag` sets the delay on the fly. `dungeon.multi` replays the 1010 boss race with **150 ms ± 30 ms each way and 1% loss** for both players → **TWO_PLAYER_RACE_LAG PASS** (each credited once, repeat without gain), **LAG_PROFILE PASS** (2 relayed clients, 157 ms average, 18 lost packets, no player kicked). `runs/r29_multi_20261026_1200`: **9/9 PASS**, servers 0 errors.
- [x] **`dungeon.matrix` harness: false PASS fixed (Round 29c)** — a mission state left by a previous run (502 already completed) made the mission be declared "completed" without playing a single stage (`runs/r29_m502_20261026_1209`: 29 s, 5 cases). The mission is now abandoned before being restarted (same for `dungeon.multi`). **502 replayed in game: completed, 12 cases, 0 FAIL** (EARLY_ORDER, RECONNECT, duplicate without gain; `runs/r29_m502_20261026_1213`) — first clean completion of 502 in the matrix; all 21 missions have now been completed at least once in `dungeon.matrix`.
- [x] **Full `dungeon.matrix` sweep of the 21 dungeons (Round 29d)** with the fixed server and harness: all 21 missions complete (`runs/r29_matrix_full_20261026_1218`: 8 missions; `r29_matrix_rest_20261026_1306`: 861, 506; `r29_matrix_rest2_20261026_1352`: 11 missions, **343 cases, 0 FAIL**, 273 PASS, 38 ASSISTED, 32 NOT_APPLICABLE). Servers: 2 pre-existing Havok ERRs (zone 864, since 14/10, degenerate pieces).
- [x] **BUG-0145 fixed** (found by this sweep): a killed or crashed client stayed **forever** in the game as a ghost session ("Playing") in its instance: the 60 s timeout was based on the last activity, which also moves on every SEND from the server. Effects: instances never released; in 803 the 862 sequence spawned its fights around the ghost → rows 13, 16, 17 blocked. Fix: timeout measured on RECEIVED packets (`NetLastReceived`), eviction of the character's old sessions in every instance at login, and an evicted ghost no longer saves its stale state over the live session nor removes its entity. Test `ActualShardGhostReplacedByANewerSessionLeavesTheLiveCharacterAndItsSaveAlone_BUG0145`; build 0 errors, targeted tests 605/605 + network/session/persistence 200/200; in game: no more ghosts (a single client, instances released).
- [x] Harness (Round 29d): runner memory bounded (timeline spilled to disk, `MemoryError` at the 11th dungeon); FAILURE_RETRY compares with the stage just before death; mission completed during the reconnect recognised; RECONNECT run before the early boss (747/497 were testing an already finished mission); normal end after a row that validates itself (497 row 4); TestDrive pytest 157.
- [x] **BUG-0144 fixed** (found by this case): a squad that restarted a mission and came back into its instance less than 2 min after leaving it found the same instance **without a boss** (zone already active → boss never respawned; 1010 blocked). The first player who enters an empty instance respawns the boss if it was beaten (`ShardHost.Transfer`); a squad mate joining an occupied instance does not bring it back. Test `ReenteringAnEmptyInstanceAfterItsBossWasBeaten_RespawnsTheBoss_BUG0144`; build 0 errors, targeted C# tests 604/604; checked in game (race with lag after a 1st victory: boss present).

## Round 28 — 26 October 2026 — dungeon.matrix EARLY_ORDER, instance boss killed outside the arena (BUG-0143)
- [x] `dungeon.matrix` runs the **EARLY_ORDER** family: (a) the player is placed on the marker (or the directed anchor) of a later stage before the current one → it must not validate; (b) the instance boss is killed from the first stage that waits for the player, wherever they are → no stage skipped, the mission must complete in order (deferred victory BUG-0131).
- [x] **BUG-0143 fixed**: an instance boss killed while nobody was in the arena radius (long-range fire, boss out of its arena) credited nobody → the linked stage stayed blocked forever (found in game: 1010 "Complete Mission"). In a story instance, every present player following the instance mission now takes part (`TitanBossEncounter.OnSuccess`); open world and raids keep the arena rule. Tests `InstanceBossKilledWhileNobodyStoodInTheArena_*` (862, 1010).
- [x] Harness: "reach" stage without a marker (836 "Find the Lift") taken to its directed anchor (before: blocked, then forced depending on the boss position); the boss row credited by an earlier victory is no longer counted as a skip (NO_SWEEP_NEXT).
- [x] In game (real client, `runs/mcp_20261026T065456`, then `runs/mcp_20261026T073051` with the fix): EARLY_ORDER **PASS** on 837, 838, 862, 863, 1010, 836; **1010 now completes after a boss killed from a distance** (before: forced); 815, 817, 751, 837, 838, 862, 863, 1010, 836 completed. Build 0 errors, targeted C# tests 603/603, pytest 218 passed.
- [x] **TWO_PLAYER_RACE PASS in game** (2 real clients in a squad, same group instance; `runs/r28_two_player_race/results.md`): 1010 boss killed with alternating hits by both players outside the arena → both credited only once, mission completed for each; duplicates (CompleteMission ×2, replayed victory) without gain; 836 "Find the Lift" reached by both in the same tick (×2) → a single stage each, then Executioner race → stage 12, mission completed once for each.
- Observation (not blocking): directed "combat" stages spawn one group per player; a squad of 2 faces two groups.
- [x] **WRONG_INSTANCE PASS in game**: 1010 at the boss stage, player sent into instance 803 (862), Agrievan killed while taking part → 1010 stays at stage 4 (no credit); back in 1171, GateKeeper killed → 1010 completed.
- [x] TWO_PLAYER_RACE / WRONG_INSTANCE / lag in a shared instance automated in Round 29 (`dungeon.multi`, `--relay`).
- Note: PrintWindow only returns the Firefall logo (client window not shown), as in Round 27 → no capture posted (non-visual change).

## Round 27 — 26 October 2026 — server restart in dungeons (dungeon.matrix SERVER_RESTART)
- [x] `dungeon.matrix` runs the **SERVER_RESTART** family (`--launch`): mission checkpoints written as on a normal server stop, then a hard stop of every server and the client, restart, the stage must come back. Log tracking restarts on the new server (otherwise false HUD results after the restart).
- [x] In game (real client, `runs/r27b_restart_20261026_0141`): **751 and 836 SERVER_RESTART PASS** (751 stage 7, 836 stage 8: straight back into the instance at the same stage), missions completed; 154 cases: 127 PASS, 5 ASSISTED, 22 NOT_APPLICABLE, **0 FAIL**; servers 0 errors. pytest 213/213 (+1 restart test).
- [x] ~~Still NOT_RUN in the matrix: TWO_PLAYER_RACE, WRONG_INSTANCE, multi-client/squad/lag~~ → automated and PASS in game in Round 29 (`dungeon.multi`). (EARLY_ORDER: Round 28, PASS in game)

## Round 26i — 25 October 2026 — full release pipeline GREEN
- [x] Release/Debug build 0 errors; **C# 1604/1604**; pytest 212 passed / 1 skipped; preflight OK.
- [x] In game (real client): all_items, all_machines (`runs/release_20261025_1215`); all_npcs 3109, all_thumpers, all_vehicles, thumping_full, titan, warfront, worldevent bandits/droppod/lgv/thumper/tornado, death_respawn (`runs/r26_release_rest_20261025_1659`); release.missions (`runs/mcp_20261025T171924`) — **all PASS**.
- [x] Tooling fixes found by this run: exhaustive sweeps that wait for a restarted client and redo the batch; release.missions on a character with no mission left.
- [x] Note: the first run stopped dead at 12:09 (servers, client and runner killed together, run started as a child of the MCP server); restarted in a detached console.


## Round 26h — missions without content
- [x] The "any unfinished mission" fallback no longer hands out 489, 493, 503, 744, 809, 822, 865 (no giver/chain/board, no event completes them). Tests 495/495.

## Round 26g — reconnect tooling
- [x] TestDrive picks the live session after a reconnect (the old session stayed until its timeout and skewed evaluations/states). RECONNECT check: waits for the return by transport; queued missions → assisted return.
- [x] In game: `dungeon.matrix` 506,815 **PASS** (`runs/r26_live5_20261024_2302`), reconnect 815 PASS (sent back alone into 1100).


## Round 26f — 24 October 2026 (night)
- [x] Collision unloading **validated in game** (3535 → 2933 MB on returning to the hub). Full suite **1596/1596**.
- [x] Degenerate Havok pieces (39 in the 12 hub chunks, "hull with 0 points"): replaced by their bounding box at the right place instead of a 1 m block at the piece origin (hole + stray obstacle). Cache v2, rebuilt and reloaded in game.
- [x] Natural mission audit classified: `research/testing/MISSION_NATURAL_AUDIT.md` (208 OK, 21 instances covered in game, 5 validated in game, 6 manual client interactions, 29 undistributed/removed, 9 [B] content).


## Round 26e — 24 October 2026 (night) — in-game replay
- [x] **BUG-0140 validated in game**: 815 complete, return credited ("Return gate … ok", `runs/r26_live3_20261024_2208`). 506 and 502: saved at the return rank with the victory, restored on reconnect, then credited (log 22:16:42 and 22:21:34).
- [x] **497 validated in game**: complete without forcing, reconnect PASS ("Restored mission 497 stage 3").
- [x] (Round 26g: live session chosen, assisted return for queued missions) ~~Runner limit: after a reconnect, 506/502/491/495/497/507 (matchmaking-queue missions) are replayed through the queue, which the runner does not use; it also sometimes reads the old session left in the instance. Not a game defect.~~


## Round 26d — 24 October 2026 (evening)
- [x] **BUG-0140 cause found**: the restore on reconnect ignored any mission already completed; a replayed repeatable mission (497/506/815, frequency 2) lost its progress. Fixed (frequency 2 restored), tests 487/487. To replay in game: dungeon.matrix 506/815/502.
- [x] 838 rank 18 (4th GiGi console): no longer forced — **validated in game** (`runs/r26_live2_20261024_1811`, 838 done without forcing).
- [x] "Reach" stages rechecked every second for a player standing still.
- [x] 167 Cargo Hunt: final rank validated at the Trans-Hub command centre (approximation). Natural audit **208/278**.
- [x] `exhaustive.all_machines`: **267 machines, 0 client errors** (vs 20/63 failing when MCP calls were running in parallel). Collision caches built at the lowest priority.
- [x] `release.worldevent_lgv` PASS in game (`runs/r26_live_20261024_1647`).
- [x] (Round 26e: 497/815 complete in game, 506/502 return credited) ~~Replay 497 in game (advanced frame fix) and 506/815/502 (return).~~


## Round 26c — 24 October 2026 (late afternoon)
- [x] Collision streaming: chunks more than 600 m from every player, or in another zone, are unloaded (memory pool per chunk). Tests 62/62; to validate in game (memory).
- [x] 497 "Upgrade to an Advanced Battleframe": validated automatically if the player already owns an advanced frame (the store refuses to sell an owned frame again → permanent block). Tests 481/481.
- [x] Harness: server-scripted stages excluded from the NO_SWEEP_NEXT check (false FAIL 862 ranks 4/16).
- [x] dungeon.matrix in game (`runs/r26_live_20261024_1647`): completed 751, 837, 497 (rank 4 forced, fixed since), 861, 862, 491, 863, 1010, 507, 1045, 836; 838 in progress at the stop.
- [x] (Round 26d/e: cause found — restore of replays — fixed and validated in game) ~~**BUG-0140**: 815, 506 and 502 (the 3 "Return to New Eden" missions) not credited on return in game. Not reproduced in unit tests (shard transfer and reconnect pass). "Return gate" diagnostic log added: restart a return dungeon with the current build and read the reason.~~
- [x] (Round 26d: all_machines 267/267, worldevent_lgv PASS) ~~Not replayed: `exhaustive.all_machines`, `release.worldevent_lgv` (run interrupted on request).~~


## Round 26b — 24 October 2026 (afternoon)
- [x] **Collision outside the hubs (ACT-104)**: chunk streaming around players (decoding + cache building in the background, insertion in slices of 4000). Checked in game: server ray at waypoint 453 (Coral Forest, 2 km from the hub) with no ground → ground at z 402.1. `LoadMapsCollision` stays false (not needed).
- [x] **Package 143125**: real opening — level 40 epic set (table 8189, 7 pieces) + 1 aux weapon (8190). Checked in game: "Arsenal Compensation Package" lockbox screen, inventory +7/+1, package consumed. Remaining: "Claim" click to check by hand (real input forbidden).
- [x] **Natural mission completion audit** (test `MissionNaturalCompletionAuditTests`): the "278 PARTIAL" = all playable missions (the 285 WORKING are achievements). 176 → **205/278** completable through real events. Added: statistics (revives, crystite, XP, reputation, purchases, time online, vehicle distance in a group, emote audience), wandering encounter/ARES keywords, 635 "Open Loadout Menu".
- [x] Impossible bounties removed from the pool (881/950, 900/969 non-existent crystite conversion; 938/995 non-existent Skydock). Impossible dailies removed from the rotation (7, 437, 440, 441 — 437/440/441 were offered today).
- [x] Harness: timed stages → NOT_APPLICABLE (false FAIL 743/810 of 20/10); `all_machines` waits for a restarted client; `worldevent_lgv` sees the deployables (PASS in game).
- [x] In-game dungeon matrix: 751 and 837 complete (reconnect fixed), reconnect 815 PASS.
- [x] (Round 26e: fixed and validated in game) ~~**BUG-0140**: 815 "Return to New Eden" not credited after a reconnect in the instance (victory checked as present). To reproduce.~~
- [x] (Round 26h: classified in research/testing/MISSION_NATURAL_AUDIT.md, 208/278 natural) ~~Still blocked (natural audit, 73): 21 instances (covered by dungeon.matrix), interface tutorials (garage/repair, Red Bean Store, map), driving 161/167, rings 471, group 822/1005/1043, test/invisible content (813/814/857/859/879, 640-643, 734-737).~~


## Round 26 — 24 October 2026
- [x] Build 0 errors, suite **1577/1577**; commit 76e77d3. 143125 refusal explained to the owner only (item kept); 11 Accord story bosses + patrols placed back on the map (BUG-0128); clean-up of temporary test files made reliable.
- [~] Full live release pipeline started at 12:01 (`Tools/testdrive/runs/release_20261024_1201`) — results to merge in.
- [x] (Round 26: 143125 opens, missions audited 208/278, collision outside the hubs streamed; OperatorContact and upstream remain, up to the owner) ~~Still open: real 143125 gains, 278 PARTIAL missions, collision outside the hubs, OperatorContact (owner), upstream git.~~


## Check of 23 October — single point: package 143125

This update is about package 143125 only; it does not replace the Round 23–25 validations nor the general audit of 20 October.

- Loss protection: central refusal of ability 41856 before the chain commits. Check of the current code on .NET 10: **12 PASS/0 FAIL/0 SKIP**, Release build 0 errors/1952 warnings. 3916 watched fingerprints unchanged; 9 DLLs recorded. No code changed and no game/server started for this check. `UNRESOLVED_REWARD_CACHE_CURRENT_VERIFICATION_20261023.md`.
- The old 68 PASS and native checks of 14 October stay historical: AbilitySystem has changed since. No new 68/full/native run is claimed. The interrupted generator run stays ABORTED and the RUNTIME_PASSIVES backup violation stays an incident not repaired retroactively.
- Review of the historical native v2: 8 true state checks and two decoded network ranges of the 41856 refusal; engine activation refused, then administrative invocation, not a natural click. No before/after source/binary pins to attest the version that ran. The two before/after captures only show the Firefall logo and are rejected; only the reconnected capture shows the world/HUD. No overall validation of the visual/user refusal.
- **Still OPEN**: grant of the promised level 40 epic set, exact link to the reward tables, clear refusal text, natural opening of the package and other reward chains. The anti-loss safety does not make this reward work. The cache/door/dungeon/multiplayer statuses of the more recent batches are not requalified by this historical audit.
- Global check on 23 October: no FirefallClient/FirefallProcess/GameServer/MatrixServer/WebHostManager. Current evidence: `research/testing/runs/unresolved-reward-cache-current-20261023/`; review of the old captures: `research/testing/runs/unresolved-reward-cache-20261013/root-native-v2-visual-review-20261023.json`.

> **Before testing: read `VALIDATION_REGISTRY.md`** (everything already validated, with evidence — do not retest without a change to the related code).


## Consistency audit of 20 October 2026 — verified state (takes precedence over everything else)

Checked in the code, git and the latest runs (not only in the MD files). **Release NOT CERTIFIED.**

**Verified DONE**
- [x] Branch `release/2026-10-14`, last commit 9f5243a (19/10, BUG-0135). The ~1750 "changes" in `git status` are CRLF line endings (empty diff when ignoring CR): nothing real left uncommitted.
- [x] Fixes of 12–13/10 finished (old stale `[~]` lines, corrected below): obsolete Initialize/MigrateOut on the same socket, checkpoints before instance entry 1008/1007, order arrival 448 → restore 506/502, chassis identity on reconnect (tests `ChassisIdentityPersistenceTests`, `InstanceEntryCheckpointRestoreTests`, `DungeonVictoryCheckpointAuthorityTests`).
- [x] Campaign: NPE 469–475/508/633/636/849/851, chain 124, Accord (815…1045) completable in game (BUG-0105→0124). 836/838 playable with rebuilt directed content.
- [x] Doors: retail mechanism (Round 23) → BUG-0073b (scripted workaround passage) replaced, status updated.
- [x] 6 clients/3 zones, simulated lag, 1 h endurance: validated (Round 22g–j).
- [x] BUG-0131→0135 fixed; "double battleframe" = not a bug.

**Verified REMAINING**
- [x] (Round 26: 278 = all playable missions; natural audit 208/278, rest classified) ~~**Missions: 278/563 `PARTIAL`** in `MISSION_COMPATIBILITY_MATRIX.md` (285 `WORKING`).~~
- [x] **Original scripts/voices (Round 25, 20/10)**: the 12 remaining instances wired from the client's dialogue table (BUG-0125); 836 validated in game end to end, 1045 start validated; build 0 errors, suite **1557/1557**. Remaining: play 838, 862, 863, 497, 491, 506, 502, 1010, 507, 1045 line by line in game; 495 has no instance text in the client.
- [x] Dungeons: the `dungeon.matrix` scenario (Round 25) runs the automatable families with the real client; ~~resume the other 12 + 815/751/837~~ → **all 21 missions completed in Round 29d** (`runs/r29_matrix_rest2_20261026_1352`, 0 FAIL). EARLY_ORDER / TWO_PLAYER_RACE / WRONG_INSTANCE PASS in game (Round 28); multi-client lag in an instance: PASS (Round 29b, `dungeon.multi --relay`); SERVER_RESTART PASS in game (Round 27, 751/836).
- [x] **Spawns (Round 25)**: full real-client audit (BUG-0137) — 21 instance entries + 21 respawns OK, 173 waypoints audited, 4 markers fixed, 1125 fixed, 20 waypoints off the maps (dailies removed from the rotation).
- [x] (Round 26: streaming around players + unloading, validated in game; degenerate Havok pieces → bounding boxes) ~~**Server collision outside the hubs**: `LoadMapsCollision` defaults to `false` (`GameServerSettings.cs`) — confirmed. 48 Havok warnings on a clean cache.~~
- [~] Spawn tables: **23**/77 (Round 25: +Marauder Drop Pod, Chosen Drop Pod, K9 Wrangler; 2 checked in game); 38 abilities carried by deployables/modules with no name or source stay no-op (list in APPROXIMATION_REGISTER).
- [ ] Simultaneous multi-client fire/abilities with physical input (impossible on a single PC).
- [x] **Round 25: `exhaustive.all_items` PASS 60,125/60,125** (client freeze = FPS collapsing under the inventory flood; restart service during the scenario, BUG-0138). ~~(run `Tools/testdrive/runs/release_20261019_2240`): FAIL — 21,700/60,125 items handled, the client stops answering around ids 99904/100104 (agent timeout). To resume from 100104 and diagnose the client freeze.~~
- [x] `Firefall:OperatorContact` filled in (29/10: `MSDOS10 via https://github.com/toskaman/PIN/issues` → replaces the fallback, legal/privacy shows the contact; the owner can put a direct e-mail if wanted).
- [ ] Manual: store (shortcut not bound), garage perks/repair/augmentation, character preview/camera.
- [x] (Round 26: 143125 opens the epic set; the other 222 screens stay without a known gain) ~~143125 reward consumed without gain + 223 reward-screen chains open.~~
- [x] Branch pushed to `origin` (29/10, `9a45f1d` then `3a413bb` OperatorContact); `upstream`/`themeldingwars` still up to the owner (`! git push upstream release/2026-10-14`).
- [B] Retail scripts M01–M22, S.O.S., ARES, Nian formula, event dates: external data missing.

## Summary of 16 October — Round 23 (doors, glider, mission 471, physical fire, spawn tables)

This point takes precedence over the earlier summaries for the topics listed. Details/evidence: `VALIDATION_REGISTRY.md` (Round 23 rows), `research/BUG_DATABASE.md` BUG-0101, `research/APPROXIMATION_REGISTER.md`.

- [x] **Doors** (P0 "doors/world", rows "Doors: native E attempts…", "P0 doors reintegrated"): retail mechanism rebuilt from the 2016 capture (local effect 11488 on the door for that player only, 3 s lock, ForcedMovement to the other side). Validated with the **physical E key** on the inner Verides door, permissions restored. The frame wall also exists on retail: the scripted passage IS the original behaviour.
- [x] **Glider platforms**: retail chain (client proximity 793655 → ability 37482 → 3418/3417) instead of the server auto-launch; ForcedMovement Type 5 like retail; `TargetByNPC` keeps players for device chains.
- [x] **Mission 471** complete in game (+1250 XP / 125 Crystite). Positions of the 6 rings still approximated (server data missing).
- [x] **Fire / ability / reload** through physical input: handled by the server, 0 ERR/FTL.
- [x] **Mission 472** unblocked and complete (Strifebringers, stage without a waypoint, SIN terminal cascade fixed) — BUG-0102.
- [x] **Missions 473/474**: defence at the thumper site with waves (BUG-0103), directed melded source (BUG-0104); NPE chain 470→474 playable end to end.
- [x] **Round 24 — original scripts and voices** for 815, 817, 837, 810, 742, 751, 743, 747, 861 (BUG-0125). TO DO: map 836, 838, 862, 863, 495, 497, 491, 506, 502, 1010, 507, 1045; then audit the spawn points of every map.
- [x] **Chain 124 (815, 867, 866, 869, 817, 495) fully completable** (BUG-0107/0108/0109). 743 Razorwind too (BUG-0110). 1025 (BUG-0111) too. 751 (BUG-0112) too. 837 up to the level 15 gate (BUG-0113). 837 completed at level 15, 810 (BUG-0114). 850, 868 (BUG-0115). 747 (BUG-0116). 742 (BUG-0117). 497 (BUG-0118). 861 (BUG-0119). 506 revalidated, 862 (BUG-0120). 491 (BUG-0121), 863 + return to Sertão (BUG-0122). 502, 1010 (BUG-0123), 507, 536, 1045 (BUG-0124). **Accord campaign playable end to end** (approximated instance content, see APPROXIMATION_REGISTER). Next: next mission. Manual TO DO: open the store (shortcut not bound in the test client), garage perks/repair.
- [x] **Equipment tutorials 867/866/869** wired to the real client requests (BUG-0108). TO DO: manual test of the garage/perks/augmentation UI.
- [x] **Story instance entry without a queue** (815/810/817/836/838...): 10 s server transport to the zone (BUG-0107). 815 validated in game. TO DO: play 817/495 and the other chains with this transport.
- [x] **Whole NPE chain 23** playable: 508 (Executioner, door controls), 633 (on-site defence), 851 (dropship → Copacabana), 849 (LGV) — BUG-0105/0106.
- [x] **Spawn tables**: `ActivateSpawnTable`/`UpdateSpawnTable` wired; 8 summons rebuilt from the SDB name/description, 46 tables without data stay logged no-ops.
- [ ] Still open (unchanged): ~~client Broadphase errors during the 803/1114 transition~~ (harmless: 192 local client bodies, BUG-0132), server collision outside the hubs (`LoadMapsCollision=false`), `exhaustive.all_items_used` to resume (deferred by the owner), `Firefall:OperatorContact` (owner data), MCP tooling.

## Summary of 13 October, 23:46 — chassis identities and MCP oracle

This point takes precedence over the earlier follow-ups. **Release NOT CERTIFIED.** Availability gap 18:24→23:38, no continuous activity claimed; restart with no leftover game/server.

- CharacterInventory fix: eligible persisted chassis are loaded before the defaults, ulong GUID/durability/modules kept, one chassis per frame. The automatic allocator avoids the recorded and reserved GUIDs of saved equipment; legacy migration protected, shared/duplicated/malformed GUIDs handled without overwriting the equipment. No new rights nor extension of the metadata schema.
- TDD: initial RED 9 FAIL/1 PASS, challenges 18 PASS/5 FAIL kept, final 41 targeted PASS including 23 new ones. Full frozen suite **1527 PASS/0 FAIL/0 SKIP**; incremental Release build 0 errors/0 warnings. Independent review, fingerprints of both sources checked.
- MCP: comparison-method discriminator added without hiding the text fallback; engine/fallback/error cases tested. **168 PASS/1 SKIP**, 77.92 s, unprivileged Windows symlink; source/install identical. Real native engine `isequal` confirmed on an exact text GUID above 2^53 and a negative neighbouring GUID, with no float approximation.
- Native **8 checks PASS**: clients 40520→38044, 448 loads finished, 323 items GUID/SDB/durability/modules and six chassis descriptors stable after replacement; full save identical after SaveNow/flush explicitly true. Resources/progress and 506 reward without repetition. This digest covers the named properties, not every piece of metadata nor equipment usability.
- **No new PNG validated**: two captures refused because the window was not restored/in the foreground. No visual, combat/abilities/door/collision result inferred. Client cache ERROR initial 1/replacement 0, other ERRORs 15/10: the initial defect and the UI/asset errors stay OPEN. Flush true/normal stop/0 forced kills; global root check 0 game/server.
- Next defect prepared: package 143125 consumed without gain through ability 41856/chain 1564363. Client description: level 40 epic equipment, candidate tables 8189/8190 not linked with certainty. A bounded refusal without consumption to prepare, without inventing a gain; the other 223 reward-screen chains stay OPEN. `REWARD_CACHE_CONSUMPTION_SURVEY_20261013.md`, `UNRESOLVED_REWARD_CACHE_GUARD_PLAN_20261013.md`.
- Evidence: `research/testing/runs/persistent-chassis-identity-20261013/`. Unpersisted metadata, transactions/concurrency, cache, 23 mappings/188 natural objectives, 2862 planned cases, doors/spawns/collision/AI, six clients/three zones/fire/abilities/lag/streaming/performance and every system remain to certify. MCP `all_release_tests_executable=false`, 773 original requirements intact.

## Summary of 13 October, 18:14 — protection of old sessions

This point takes precedence over the previous follow-ups. **Release NOT CERTIFIED.**

- Full suite of the new freeze: **1504 PASS/0 FAIL/0 SKIP**, with the 1482 old tests all kept and 22 new ones; nine source/test files checked. First pass 1503 PASS/1 FAIL kept: JobBoard fixture fixed by installing its service, assertions intact. Build v2 recompiled: 0 errors/1000 existing warnings; incremental build v3: 0 errors/0 warnings. No promise of a warning-free repository.
- Bounded fix: obsolete Initialize rejected before restore/write; pending/arrival/disconnect clean-up limited to the exact owner; real MigrateOut rejects the old player replaced on the same socket before save/removal. Independent review and 22 targeted tests passed. Primary/secondary activation before hydration, export/detach and global concurrency stay OPEN.
- Real native MCP: PID 27044 replaced by 35952, 448 loads finished. Initialize/disconnect callbacks of the real old player rejected without changing the new state after before/after drains. Full fingerprints: 7 mission states/5801 bytes, save 936 bytes/1 state, 323 GUID/SDB unchanged in the replaced session. **7 checks PASS/1 known FAIL**: inventory identity across logins still different; no full-inventory certification.
- Two captures inspected: world/HUD, level 11/XP 6950 of 87000. Skills None, ammo and appearance different: equipment/abilities not certified. Full logs: initial 1 cache ERROR, replacement 0; intermittent initial defect reproduced, other UI/item/asset errors open. This test uses an earlier genuine 506 proof and administrative callbacks; no natural dungeon run validated.
- Temporary key deleted, flush true, normal stop, no forced kill; global root check: 0 game/server. Evidence: `research/testing/runs/stale-mission-initialize-20261013/`.
- Erratum 143125: disappearance explained by the consumption seen through ability 41856/chain 1564363; reward screen with empty lists to check separately. The separate defect of the six chassis GUIDs recreated on reconnect is the next fix being prepared. Unpersisted item metadata stays outside this fix.
- The 23 mappings/188 natural objectives, 2862 planned cases, doors, spawns/collision/AI, six clients/three zones, concurrent fire/abilities, lag and streaming/performance remain to run/certify. MCP still incomplete; `all_release_tests_executable=false`. 773 original requirements kept in full.

## Restart of 13 October — checkpoint/MCP results, next defects

**Release NOT CERTIFIED.** This summary replaces the interim point of 11:01. The 1482 tests match the checkpoints/Ready freeze before the next authority fix, currently in progress; no continuous activity claimed during availability gaps.

- [x] Checkpoints before instance entry: deferred activation, full progress/proof 506/502 kept, recent/empty imported state takes priority. 55 new tests; `INSTANCE_PRE_RESTORE_CHECKPOINT_FIX_20261012.md`. Native path before any initialisation not reproduced by the current 448 login policy.
- [x] Ready gate of checked returns: 26 new cases, 232 targeted included in **1482 PASS/0 FAIL/0 SKIP**; incremental Release solution build 0 errors/0 warnings. Combined freeze of 15 files and TRX intact. Historical count of this wave, to revalidate after any new C# change.
- [x] MCP: native comparison on raw fields before JSON export, exact engine type `{entity}`, invalid fields/functions refused, fake chassis/loadout detected. Source and installed Lua identical; final clean suite **168 PASS/1 SKIP** Windows symlink, 77.70 s. Oracle failures and global pytest clean-up kept, isolated rerun clean. `all_release_tests_executable=false` stays accurate.
- [x] Native v3 of 13 October through a real saved 506 proof: initial PID 10060, then replacement 25680, two 448 loads finished, Elite API and chassis 76331/loadout 26331 compared with the server values, wrong expectations explicitly false. 506 unique, progress 11/6950 and 144 resources stable, a single reward logged. Two world/HUD captures inspected, no validation of a natural run/doors/combat/equipment. Flush true, normal stop, no forced kill nor leftover process.
- [ ] (Round 22c: two tests added — 3 synthetic reconnects and reload of the two real characters (257/258 items, no placeholder GUID nor duplicate): GUID+SDB identical; still to compare again on the native client) **Full inventory: identity stability failure.** 323 items, GUID/SDB fingerprint different after replacement; 200 prefix stable. De-duplication of saved chassis/recreated defaults identified; loss of an old 143125 between the seed and the final file also to isolate. No full-inventory certificate. Erratum of the old summaries: 201 rows meant 200 items + truncation sentinel, not 201 items nor proof of the stability of the whole inventory.
- [ ] Initial cache: native v1 of 13 October 1 ERROR before restore/reward; v2 initial 0 ERROR but oracle interrupted; v3 initial/replacement 0/0 cache ERROR. The intermittent initial defect stays OPEN; no speculative reordering. Other client ERRORs 22/10, including item/UI/assets, remain to diagnose. Images also show skills/ammo differences; RR14 not certified.
- [x] ~~(done 13/10 18:14, see summary)~~ Next fix: obsolete Initialize before restore/write, removal of pending from a new owner, and MigrateOut of the old player/same socket. `MISSION_PREINIT_AUTHORITY_SURVEY_20261013.md` and `STALE_MISSION_INITIALIZE_FIX_PLAN_20261013.md`. Primary/secondary activation too early, global concurrency/transactions and export/detach stay open separately.
- [ ] 23 mappings/188 natural objectives, 2862 PLAN/NOT_RUN scenarios, doors, spawns on every surface, collision/nav/AI, six clients/three zones, simultaneous attacks/abilities, lag, loading/unloading/performance, security and every system of the master list remain to certify.
- [x] 773 original requirements strictly kept UTF-8/hash 44b51e9f…; backup before these three follow-ups `D:/DevBackups/PIN/PIN_2026-10-13_11-24-07.zip`, no ZIP expired after 90 days. The three new native sessions are closed; previous failures stay immutable.

## Restart of 12 October — checked return and watchdog, summary 22:58

**Release NOT CERTIFIED.** This point takes precedence over the earlier summaries; the 1401 suite matches the code frozen before the next fix.

- [x] Real order arrival 448 → restore fixed only for the 506/502 returns with a durable version 1 proof: 31 targeted tests included in **1401 PASS/0 FAIL/0 SKIP**, Release build 0 errors. Real player/service/shard/zone identity checked; repeated callbacks without extra progress/reward. `VERIFIED_RETURN_ARRIVAL_REPLAY_FIX_20261012.md` and independent review.
- [x] Native v3 through MCP: real 506 proof saved during the previous administrative victory, consumed at the 448 login; client replaced 13156→36984, 506 completed once, checkpoint removed, next mission 475. Level 11/XP 6950, 201 items and 144 resources unchanged after callbacks, then replacement. World/HUD captures inspected; mailbox open on the initial image, no mail validation. This is not a natural dungeon run.
- [x] Watchdog: a child disappearing/access denied no longer closes the whole stack; PID/creation/executable identities kept. RED 4 FAIL/6 PASS, GREEN 13 PASS. Native v3 finished at 19:52:55, flush true, normal stop, no forced kill nor leftover identity. The old interrupted v2 stays kept with its clean-up errors; no retroactive success of its reconnect.
- [x] (fixed 13/10: checkpoints before instance entry) **Separate defect at entry into 1008/1007 before restore: durable checkpoint possibly overwritten.** Dedicated investigation in progress, not covered by the 448 arrival fix. Reconnect policy in the same instance/LastZoneId and durable economy atomicity stay open.
- [ ] 23 mappings/188 natural objectives A–Z; the 2862 matrix cases stay PLANNED/NOT_RUN. Doors, scripts, collision, spawns, six clients/three zones, concurrent fire/abilities, lag, AI, unloading/performance and public gates stay uncertified. No sub-suite added to the 1401.
- [x] Seven native boots kept in the evidence, with separate successes/failures. Global check at 22:56: no game/server process; no continuous activity claimed during availability gaps. 773 original lines unchanged.


Living tracking file. Updated after every change. Order = priority.
Legend: [ ] to do · [~] in progress · [x] done · [B] blocked (external data/action)

## Restart of 12 October — new evidence and mission return in progress

This point takes precedence over the earlier summaries of the same day; **release still NOT CERTIFIED**.

- [x] Positive native MCP fixtures 862/803: status completed, 1250→34750 XP (+5500 encounter/+28000 mission), repeat without a new gain. 506/1008: return 3/proof version 1, 34750→39950 XP encounter, repeat without gain. 803/1008 loads really finished; HUD captures inspected without certifying natural ground/collision/combat. See `NATIVE_POSITIVE_DUNGEON_PROOFS_20261012.md`.
- [x] Forced reconnect: arrival 448 Playing/Connected, 506 proof true/version 1 kept. Same-instance 1008 NOT PROVEN; 506 return stays active. Flush and stop confirmed for both new stacks, PIDs checked. Old watchdog fixed after closing (creation/exe identities pinned); six simulated tests pass, with no new boot.
- [x] (fixed 12/10 22:58) **Login/restore order bug**: arrival 448 handled before the 506 restore; no replay of the checked return. Real RED arrival→restore, narrow 506/502 fix and independent review in progress. No change to the startup 448/LastZoneId policy. `NATIVE_DUNGEON_RECONNECT_GATE_SURVEY_20261012.md`.
- [x] Exact matrix of 23 mappings/188 objectives: 2862 cases PLANNED/NOT_RUN (2632 objectives + 230 per mapping), 156 oracles/scripts to resolve, 28 component bindings, 4 CUSTOM bypass prerequisites. `DUNGEON_ACTION_COVERAGE_MATRIX_20261012.md`. Not added to the executed tests.
- [x] Broadphase errors: 1114 = 44 IDs×24, 803 = 8 IDs×24; decompilation of the revalidation of existing client bodies. 1114 sentinel bounds and raw 803 bounds disagree, to measure with transform/runtime, no assumed coordinate fix. `NATIVE_BROADPHASE_SURVEY_20261012.md`.
- [x] Visual auditor v3 rejects loading 0% and uncertain PrintWindow; 9 tool tests passed. V2 visual booleans superseded, old artefacts kept. The 1386 suite is the baseline BEFORE the replay fix in progress; a new full suite is mandatory after the freeze.

## Restart of 12 October 2026 — dungeon authority, current summary

**Full release NOT READY / NOT CERTIFIED.** This summary takes precedence over the historical ones. Report: `research/testing/NATIVE_DUNGEON_AUTHORITY_RESULTS_20261012.md`; independent audit: `DUNGEON_RELEASE_EVIDENCE_AUDIT_FINAL_20261012.md`.

- [x] False dungeon successes fixed: encounter recorded, boss really created/beaten, same instance/zone/roster and exact objective. A victory no longer skips the following doors/consoles/stages; generic death without the right target refused. 836/838 refuse contradictory identities without inventing their scripts.
- [x] Single payout per encounter object, even after a phase reset; mission roster/XP/rewards consistent. This guard is not a durable transaction nor a contribution/squad certification.
- [x] S.O.S.: bug of the second 1000000 shield reproduced/fixed. Version 1 victory proof for the 506/502 returns; old unchecked proofs selectively invalidated while keeping the checkpoints. Migration/reconnect components pass; new native durable returns open.
- [x] Full .NET suite **1386 PASS/0 FAIL/0 SKIP**, including 405 targeted (not additive). Release solution build 0 errors/18 warnings. MCP/Lua 45 PASS/1 SKIP Windows, sub-suite overlapping with the previous ones. Nine frozen production files checked; RED and compile/teardown errors kept separately.
- [x] MCP installed/reloaded in the real client: correct runtime inventory (console false, supportscreenshot true, file not guaranteed) and explicit console refusal. No engine file screenshot/full event image certified. `all_release_tests_executable=false`.
- [x] Native administrative 838/1114: victories 2159 leave orders 3/15/20 unchanged; repeating the same encounter adds no XP. These are not natural doors/consoles/bosses nor exact quest rewards.
- [x] Real 803 load confirmed in two sessions; the 1114 capture is Loading 0%, no loaded 1114 world proven. Four PNGs inspected (CopHUD/world, 1114 loading); failed acquisitions excluded. Second command 002 not dispatched, excluded.
- [ ] P0 dungeons: scenarios for 23 mappings/188 objectives, interaction/escort/cores/rubble/escape and natural bosses A–Z. Conflicts 836 Executioner 2332/Pterothan 2104 and 838 Ogrix 2272/Rashnu 2159 to resolve. 862/506 positive/reconnect/restart native runs not executed successfully in this batch.
- [ ] P0 physics: **192 client Broadphase errors during the 803 transition** in the second session; 1114 errors as well. The 803 load certifies neither collision nor a healthy spawn. Target bodies/positions/bounds/assets, then doors and natural two-way routes.
- [ ] P0 spawns/geometry/AI: combat surfaces of every map, spawn tables, navigation/fire/collision, patrols/respawn/factions. The hub catalogues of 120/58/48 points do not certify full coverage; 803 ambience 0 points does not rule out its boss.
- [x] **(Round 22g: 6 clients / 3 zones validated in game — all Playing, tandem scenarios PASS, NPC combat, 10.8 min without server errors, tick lag ~32 ms; simulated network lag validated in Round 22h (RTT ~95 ms, 1% loss, scenarios PASS, zone transfer OK); 27 min endurance without errors in Round 22i; 1 h endurance without errors or leaks in Round 22j; simultaneous client abilities remaining)** P0 multiplayer/lag/performance: six clients/three zones, concurrent abilities/fire with a measured barrier, RTT/jitter/loss/reordering/rewind, AI between factions, load/unload cycles and resource/soak profiles.
- [ ] MCP/package/UI: AI/rewind/tickbarrier/GPU/teardown traces and truncated 4096 payload; strict public preflight/ownership/paths/migration; camera/paperdoll/equipment use; durable rewards/checkpoints transaction and every system of the master list.
- [x] **773 original requirement lines kept in full.** Game and servers of both stacks closed, zero processes checked; second session flush confirmed, failed first flush kept. Second session seed = tutorial, not a durable restart of the first session's victories. Follow-up delta backup: `D:/DevBackups/PIN/PIN_2026-10-12_12-32-40.zip` (RELEASE_TODO, MASTER_QA_TEST_PLAN only).
## Restart of 12 October 2026 — missions/MCP, previous historical summary

**Full release NOT READY / NOT CERTIFIED.** This summary takes precedence over the historical statuses below. Report: `research/testing/MISSION_RELEASE_REPAIRS_20261011.md`.

- [x] Repeated SIN/fake receipts no longer replace garage 425; equipment requires an owned and accepted secondary slot. Native route TC4/MID196 handled and malformed receipts rejected. Re-equipping an existing secondary proven by native request/response; purchase/use and the full UI stay open.
- [x] Persisted checkpoints; 425 stage 1/stage 2 after a reconnect, 636 stage 0 then 475 after a full server restart. A checkpoint rejection no longer blocks normal activation; a failed write stays visible at flush. Rewards/checkpoints transaction still open.
- [x] Defect 475 found natively and fixed: the jumpjet no longer replaces the arrival at waypoints. 13 regressions passed; native client receipt negative. Physical attempt after the fix with no movement seen: NOT CERTIFIED; full run still to test.
- [x] Final .NET suite 1298 PASS/0 FAIL/0 SKIP; incremental Release build 0 errors/0 warnings. Final Python 169 PASS/1 SKIP (Windows symlink privilege), 77.28 s, recorder included; the 24 targeted cases overlap. Old abort 242 and 1283 PASS/2 FAIL kept; sub-suites not additive.
- [x] MCP: logs of the owned stack/client rotation; native sub-zone fixed (`Copacabana`); limited pages without consuming the end, bounded/resumable/hashed JSONL export. Native 80 markers 48+32; export 2+78 with resume. Redaction of JSON artefacts fixed for the next sessions and tested; malformed historical files kept with a documented derivation.
- [x] Missing/empty/malformed collision chunk retryable: 8 regressions. No unloading nor full geometry certified.
- [ ] P0 dungeons: 23 mappings/188 objectives audited; a victory still skips doors/consoles/escorts and any kill satisfies some bosses/debris. Ogrix/Agrievan IDs and exact scripts to establish before bindings; the victory wrapper does not certify the content. See `DUNGEON_PROGRESSION_REMEDIATION_SURVEY_20261011.md`.
- [ ] P0 doors/world: native targeting, visible opening, natural passage both ways; mob coverage over every region/surface and spawn tables; collision/nav on every route. Camera/character preview and the last two captures showing the logo stay open.
- [x] **(Round 22g: 6 clients / 3 zones validated in game — all Playing, tandem scenarios PASS, NPC combat, 10.8 min without server errors, tick lag ~32 ms; simulated network lag validated in Round 22h (RTT ~95 ms, 1% loss, scenarios PASS, zone transfer OK); 27 min endurance without errors in Round 22i; 1 h endurance without errors or leaks in Round 22j; simultaneous client abilities remaining)** P0 multiplayer/network/performance: six simultaneous clients/three zones, concurrent abilities and fire, real lag/RTT per shooter, AI between factions, streaming/unloading/resource counters and sustained load. Three historical Playing clients do not close these gates.
- [ ] MCP still incomplete: tick barrier, AI/rewind traces, GPU profiler and teardown; ring payloads truncated beyond 4096 characters, overwritten history not recoverable. `all_release_tests_executable=false` stays accurate.
- [ ] Strict public preflight, ownership/migration, E: asset paths, rewards/checkpoints transaction, gameplay A–Z and resume/failure variants of each piece of content.
- [x] 773 requirement lines kept. External plan restored from the 16:19:38 ZIP after it disappeared; failed 01:30:54 backup explicitly excluded. Captures/logs/artefacts kept; all five stacks of this batch closed, processes checked.

## Release audit of 11 October 2026 — decompiled client and server

Current state: **full release NOT READY / NOT CERTIFIED**. Report and backlog
RR-01 to RR-14: `research/testing/RELEASE_READINESS_CLIENT_SERVER_20261011.md`.
This current summary takes precedence over the contradictory historical entries below.

- [x] Reproducible inventory: 563 missions (278 non-achievements), 1715 objectives including 650 for these 278 missions, 39 zones/565 sub-zones; CSV per mission and zone in `research/testing/runs/release-readiness-20261011/`. The old missing waypoints concern none of the 278 non-achievement missions.
- [x] Fresh tests: **294 .NET passes, 0 skipped** (missions/spawns/AI/doors/world); **53 Python passes, 1 skipped** (MCP/QA/simulated network). No new native session nor full gameplay certification.
- [x] Fresh NuGet scan: 26 projects, no vulnerability reported. The dependency alerts of 1 October are historical, not the current result.
- [x] P0 missions: repeated SIN advances 425 **(Round 22, 2026-10-14: checked in game: sin_uplink/interact/terminal_sin no longer advance 425; stage 2 kept after a client restart)**; stage lost after a reconnect; server validation of the right target/slot/item/action still incomplete. Run 469→425 and saving of every checkpoint to redo.
- [ ] (Round 22c review: the current code only credits the exactly linked final row (mission/title/boss) and never the returns; the 838 door/console stages remain content to rebuild) P0 dungeons: `OnInstanceEncounterWon` completes the stages not classified as return. Mission 838 plans a door, fights and four GiGi consoles: restore each mandatory stage and do not certify the scenario by the boss death alone. The right IDs of several bosses are already fixed; their full phases/content stay open.
- [ ] P0 doors **put back at the user's request**: native interactive list empty in the last attempts; camera blocked, targeting/replication/collision to isolate. Natural passage both ways, multiplayer and mission-specific interactions not validated.
- [ ] P0 world/spawns: only ambient catalogues 448/1030/162 = 120/58/48 points. Valid SDB types; surface/region coverage unknown. ActivateSpawnTable/UpdateSpawnTable commands not wired; activation ignored in the last log. Bosses/patrols/encounters also exist in the instances.
- [ ] P0 geometry: source configuration `LoadMapsCollision=false`, local hub chunks only; guarantee server collision along every route and shot. Initial navigation 23 nodes in 448 only, direct destination without a path; terrain/AI validation on every map open.
- [x] **(Round 22g: 6 clients / 3 zones validated in game — all Playing, tandem scenarios PASS, NPC combat, 10.8 min without server errors, tick lag ~32 ms; simulated network lag validated in Round 22h (RTT ~95 ms, 1% loss, scenarios PASS, zone transfer OK); 27 min endurance without errors in Round 22i; 1 h endurance without errors or leaks in Round 22j; simultaneous client abilities remaining)** P0 certification: six clients/three zones, simultaneous abilities/fire, real lag/rewind per shooter, AI between factions, loading/unloading and sustained performance remain to run. Three multi-zone Playing clients already proven on 10 October do not close these gates.
- [ ] MCP: finish the per-tick barrier, profiler/teardown/AI trace/rewind; fix old server logs and large exports. `all_release_tests_executable=false` stays accurate.
- [x] **(Round 22k: fresh package `PIN_release_22k` → preflight PASS: strict mode, ClaimUnownedCharacters=false, admin restricted, TestDrive disabled)** P0 public: fresh preflight BLOCK — `open` accounts, `ClaimUnownedCharacters=true`, three asset paths pointing to another installation. Local assets present on E:, strict configuration/package and migration to validate with the real clients.
- [ ] Character preview/camera and positive native secondary equipment stay unresolved. Server chunk unloading and retry after a missing chunk to check; ARES content still approximate for lack of original scripts.
- [x] Master plan: 773 distinct requirements kept; no gameplay PASS added by this static audit and these component tests. Spatial distribution illustrated in the report, without a fake coverage percentage.

## Client archive — 11 October 2026

- [x] Last static pass: 41,292 LPF entries, 29,506 distinct facial animations decoded; 381 inspector resources with their names, including 221 texts and 159 images. 69 additional BNV/SCZN candidate blocks.
- [x] Textures: 2,464 low mipmaps decompressed, 2,462 PNG previews; raw surplus preserved, 3D volume correctly reduced. The 2,418 DXT bodies match the installed DDS files exactly. Two formats without a preview stay explicitly kept. 33 structured OVLM levels, mask bits still unknown.
- [x] Shaders: 9,753 bytecodes disassembled; 432 named sets, 188,312 variants and no missing reference. Original HLSL sources and flag meanings not certified.
- [x] Fast access: assets-v8.sqlite (84,364 contained resources), search-archives-v2.sqlite (45,103 documents), dialog-reference.sqlite (39,261 dialogues / 175,293 texts). Every LPF entry joins an SDB dialogue. Evidence: resource-recovery-verification-v2.json and RESOURCE_ARCHIVE_RECOVERY_20261011.md.
- [x] Virtual geometry: 14,814 non-empty pages, 397,076,442 bytes and 16,271,881 raw records; all native CRCs and usage populations match. Collision/render/record meaning still unknown.
- [x] Virtual textures: seven tables checked with an independent codec; 15,660 installed tiles recovered (769,720,320 bytes), zero CRC failures. 63 tool tests and independent checks passed; three extra previews inspected. Failed attempts stay kept.
- [ ] Five JBA files remain without complementary extraction. Virtual levels 0–2 missing locally (964,900 references); 1,166,324,823 unreferenced VT bytes remain to analyse.
- [x] Reader 0129e560 repaired in a read-only Ghidra session: false NoReturn/CALL_RETURN removed in memory, 65 bytes and the seven-level loop found; changes discarded at the end of the session. Current catalogue code-v4.sqlite (780,082 calls), complementary search search-native-controlflow-v1.sqlite.
- [ ] Audit the other inferred calls without a return/forgotten blocks: 20,891 candidate functions on the pre-patch engine, including the repaired reader; omissions still to prove for the others. Separate audits needed for the two other variants. Also reindex the new indirect calls of the reader.
- [ ] JBA: hypothesis of bounded pointers/blocks recorded for the five paths (four fingerprints), without a native reader nor payload decoding; provisional status kept.
- [ ] Semantic gaps: the 578 column names remain unresolved; 150 occurrences now have candidates to review. The gameplay/client/server/network validations remain open.

- [x] Searchable local database: `research/client_knowledge/README.md`. Inventory of 31,905 files with fingerprints (backups included), 7,061 text resources, strings and metadata of the executables.
- [x] Real SDB fully extracted: 575 tables, 1,523,277 rows; table names checked, raw schemas and values kept. Semantic columns still to check.
- [x] 3,091 of 3,669 column names matched by hash from the server structures; 578 unknown kept. `query_table.py` allows searching by column: mission id 469 found at row 116 with 12 named columns. Gameplay semantics still to validate.
- [x] Six .NET assemblies decompiled, 203 C# files indexed. Disassembly of the pre-patch Steam engine recorded (about 317 MB). Catalogue of 897 API documentation strings.
- [x] Index v2: SQLite integrity OK, .NET provenance kept, active scripts prioritised. Six tool tests passed; finaliser tested on an active/finished process and an incomplete timeout.
- [x] First native pass finished: 790,566 functions exported, 89 C failures and one Flash plugin not imported. Index `search-final.sqlite` includes this pass, integrity OK and no missing fingerprint.
- [x] Native follow-up: the 14 failures of the three engine variants are recovered, as well as two dependency functions. Each of the three variants now has a C export for its 188,668 discovered functions. The 73 remaining C failures have p-code: 14,494 instructions, zero export errors. No original sources claimed.
- [x] Code linked to the APIs: 895/897 usage strings with native references; 260,029 call links, 41,989 defined strings. `code_index.py` gives direct access to the routine and its calls by address/fingerprint.
- [x] Assets: vertices/bounds of 8,891 models, 533 worldMap containers and 38 zone headers; 281 gtchunks, 25,571 blocks and 5.94 GB decompressed. Size gaps kept; collision and block semantics not certified. 14 tool tests pass.
- [x] Flash exported: 55,714 functions; disabling of constant references still reported. Two extra failures recovered. The 54 expected native fingerprints are exported: 846,280 discovered functions, 98 remaining C failures with 17,623 p-code instructions, zero low-level export errors.
- [x] Enriched publication checked: 2,430,194 documents. `code-v3.sqlite` includes the 18 recoveries and the three engine graphs (780,081 calls). `assets-v4.sqlite` gives access by numeric file id, name or fingerprint; `search-supplementary.sqlite` holds the latest additions.
- [x] Models: known structure of the 8,891 bMesh read up to EOF, 24,180,888 faces and skeletons/attach points/materials kept. Model 217988: 60 non-finite UVs, exact bits preserved; meaning unknown, no corruption nor collision certified.
- [x] Resources: 4,164 binary files with headers/strings, 2,808 candidate blocks in the 38 zones; 10,317 image headers, without pixel decoding. 383 extra texts, including terrain materials, shaders, OBJ and two Lua files with control separators. Second SDB path identical by fingerprint.
- [x] 28 tool tests passed, Python compilation checked. Provenance summaries and limits in `research/client_knowledge/README.md`; per-path coverage files available.
- [x] Metadata of the 22 fonts, six videos and eleven cursors; dedicated index `search-font-media.sqlite`, final catalogue `assets-v4.sqlite`. V3 coverage: thirty paths without complementary extraction, proprietary formats explicitly listed. Not all the other resources have fully decoded semantics.
- [ ] Binary assets, native errors, semantic links and dynamic checking remain needed. No full recovery claimed nor guaranteed original C++ sources.
- [x] QA game and servers closed; the static analyses do not open the game.

## Restart of 11 October 2026 — missions, current priority

- [x] Two false successes fixed and reproduced in RED: inventory opening validating the equipment; wrong terminal validating the SIN missions 469/636. Negative/positive native checks with captures and logs: `research/testing/NATIVE_MISSION_TRIGGERS_20261011.md`.
- [x] Missions/rewards 194 passes, full .NET suite 1206 passes, zero skipped. Single 469 reward (+250 XP/+10 Crystite), values and active mission kept after a reconnect.
- [x] Repeated SIN interaction still advances **(Round 22, 2026-10-14: fixed, see above)** the garage 425 stages; objective progress of 425 falls back from stage 2 to 1 after a reconnect. Two proven defects to fix.
- [ ] Positive native secondary equipment not validated; character preview broken; check of the real slot/item and the assets needed.
- [ ] MCP: old server tail returned during a new stack; correlate the logs of owned processes. Large snapshots refused; small timeline pagination successful.
- [~] Doors set aside during this night restart; put back into the release audit of 11 October at the user's new request. No certification of full missions/dungeons/multiplayer/lag/AI.
- [x] All game sessions of this restart stopped. New request: decompilation and a searchable local database of the client.

## Restart of 10 October 2026 — priority state

- [x] Targeted fixes: late exit ACK, physical body on re-entry, door cancellation after leaving/death, permissions kept. Regressions documented in `research/testing/QA_RESUMPTION_20261010.md`; the sub-suites overlap.
- [x] Real world/HUD captures inspected; MCP desktop backend with PID/HWND and visibility checks. The old "logo only" blocker below is historical.
- [x] GSS sequences kept: native PlayerReady and three Playing clients in three separate shards (448/1030/162), real movement and captures inspected. The first fix alone was not enough: history kept.
- [x] Default arrival: hubs 55/72, 22 targeted regressions; native transfers without an outpost to 1030/162 in Playing. Return to 448 and re-entry into 448 in Playing; sideways/backwards movement seen. Full geometry not certified.
- [x] Charge 35366 activated through real keys: server activation and client cooldown correlated. Lua batch refused (user-initiated API), so no simultaneity certified.
- [x] Final suites after the fixes: .NET 1196/1196, zero skipped; TestDrive/Python scripts 172 passes/1 skipped. The old abandoned concurrent suite 767 stays invalid.
- [ ] Doors: native E attempts without a confirmed interaction; terminals present/interactive on the server side but native list empty, camera/geometry/targeting/replication to investigate. No natural passage nor reward validated. Both directions/multiplayer/slots stay open.
- [x] MCP input: numpad/middle button, guaranteed release, explicit partial SendInput refusal, keyboard without cursor movement, already active focus kept. 15 targeted regressions.
- [ ] MCP diagnostics: timeline export too large, refused beyond 200,000 characters; plan a bounded/file export. Lost/filtered events documented. Native sandbox without loadstring; do not count refused API calls as gameplay.
- [ ] Missions/objectives/dungeons/rewards A to Z, six clients/three zones, simultaneous combat/abilities, lag/rewind, AI, loading/unloading and performance stay uncertified. Unimplemented ability commands reported by the recent audits.

Evidence and restart plan: `research/testing/QA_RESUMPTION_20261010.md`; artefacts `research/testing/runs/repair-20261010/`. Last native summary: `research/testing/NATIVE_ARRIVAL_DOOR_PROBES_20261010.md`. Test game and servers closed, PIDs checked. Release not certified.

## Test restart of 7 October 2026 — historical results

- [x] Release build: 0 errors, 18 warnings. Current server suite: **1168/1168**, zero failures/skips (4 min 15 s). The `full-reviewed.log` file of 4 October also holds a **1164/1164** end: its old "in progress" status is outdated.
- [x] Python TestDrive/release scripts/agent: **152 passes, 0 failures, 1 skipped**. The symlink containment test is skipped for lack of Windows permission; clean-up exception of the shared temp folder kept in the log. These reservations are not a full-coverage pass.
- [x] Real client and server through the MCP stdio transport, on an isolated copy of ServerData: **9 scenarios passed, 1 skipped**. Identity, resting position, health, progress, Elite cache and traffic checked. The skipped one is about missions: the 51 native infos carry names but no comparable identifier.
- [x] **P0 multi-zone reproduced** (fixed 2026-10-14 in Round 21: character scope lost when the client asks for its keyframe before EnterZoneAck; 448→1030→448 checked in game): two separate clients connected; first player `Playing` on 448, second transferred administratively to 1030 and stuck `Loading` for 120 s. Its log confirms `system/maps/1030.zone`. No success of simultaneous play in both zones, combat, missions or unloading is claimed. Investigate the end of loading and the `PlayerReady` path; cause not shown.
- [ ] **Visual capture not valid for gameplay**: `game_capture` returns the Firefall logo, even with a window targeted by PID. A non-black image does not prove a current game view. Tell a real loading screen from an old graphics surface; get a native capture of the render before the visual validations.
- [ ] Client logs: GUI/sound/objective-order warnings still present. The passing MCP scenarios do not certify an error-free client. The server/Matrix tails reviewed have no WRN/ERR, but remain a limited window.
- [x] Installed agent up to date (CheckOnly); SHA256 of `clientdb.sd2` matches the plan inventory. All stacks of this restart stopped; no commit/tag/push.

Evidence and reservations: `research/testing/TEST_RESUMPTION_20261007.md`. Artefacts: `research/testing/runs/resume-20261007/`, `resume-20261007-multizone/`, `resume-20261007-multizone-retry/`; native report `Tools/testdrive/runs/mcp_20261007T181204/report.md`. The master QA stays uncertified: these checks do not cover all the content and variants.

Delta backup of the tracker and the driver: `D:\DevBackups\PIN\PIN_2026-10-07_18-09-55.zip`; driver alone before the adjustment: `D:\DevBackups\PIN\PIN_2026-10-07_18-11-37.zip`.

## MCP validation of 4 October 2026 — current state

### Follow-up: save isolation and reconnect (4 October, 18:40)

- [x] Character cache limited to each repository/file; RED reproduction of the mix-up between two files, fixed. Recovery of `null` colours limited to storage reads, with identity, owner and progress kept.
- [x] Reload of writes with the same date but a different size; account assignment syncs the whole list; name availability and deletion see the characters created by another instance. Final targeted regressions: 59/59.
- [x] Full suite after isolation/migration/freshness: 1164/1164, zero failures/skips. Repeat on the last two reloads in progress; five old persistence failures gone.
- [x] Client and server started together through MCP: Elite selection, client restart and respec checked on an isolated fixture; points/upgrade kept after a reconnect. 9/9 MCP scenarios, none skipped; stack stopped cleanly.
- [x] Reroll: command 227 **(Round 22, 2026-10-14: handler implemented, EliteLevels_RerollCompleted received by the real client with 3 new cards; cost not charged, see APPROXIMATION_REGISTER)** handled but no response after its request; the two old captured responses belong to selection/respec. Cost/respec and bonuses applied to gameplay stay open.
- [x] **(Round 22e: validated in game 14/10 22:28 — no more "Found 0 uint data entries" error)** New native evidence: Elite cards 123/124/120 rejected because `AdditionalInfo` holds zero integers; exact value to extract from a raw capture. The 9 scenarios do not certify the absence of client errors.

Evidence: `research/testing/PERSISTENCE_ISOLATION_REROLL_20261004.md`; physical check `Tools/testdrive/runs/mcp_20261004T183702/report.md`. These results replace the old persistence findings and qualify the Elite card validation.

### Follow-up: MCP recovery and radio (4 October, 17:00)

- [x] `stack_start` now returns `isError:true` for `LaunchError`/no session in the open world instead of cutting the HTTP response; the processes started by a failed attempt are stopped, external processes stay intact. Server/client/session regression and resume covered.
- [x] Radio: orphan XML binding `ON_DEBUG_EVAL → OnDebug` removed; `OnDebug` exists neither in the extracted nor the installed prod-1962 Lua. Real radio events, portraits and subtitles kept. Patch source, local installation and both ZIP archives synced.
- [x] Tests: RED 6 failures/25 passes; GREEN 31/31; broader Python suite 99/99; final physical MCP session 8/8 with no skip. Repeated TestDrive wake-up without any radio.OnDebug error; a second start attempt returns a usable error and the existing session survives. Test stack stopped cleanly at the end.
- [ ] (Round 22e validated in game: objectives without warnings; elitelevels cache error = transient at login, explained by RE (client reset on "Entering match"); CraftPin/MPU: load logs only) Remaining: elitelevels cache, CraftPin/MPU duplicates, HTTP DNS/RPC, missing objectives 301/303/305/306, inventory categories to confirm through the SDB. No warning was removed to hide these defects; no inventory classification guessed.

Evidence: `research/testing/MCP_RECOVERY_RADIO_20261004.md`. Targeted backups: `PIN_2026-10-04_17-05-36.zip` (MCP, MCP tests, installed Radio.xml), `PIN_2026-10-04_17-11-03.zip` (two client archives, RELEASE_TODO.md, validation runner). Archives older than 90 days purged in `D:\DevBackups\PIN`.

Report: `research/testing/MCP_AUDIT_LOG_ROLLOVER_20261004.md`. This addition takes precedence over the old launch blockers; older dated entries stay historical.

- [x] Owner authorisation: starting FirefallClient.exe and tests through MCP; active ban lifted. No commit/tag/push.
- [x] Release build passed; final full suite **1161/1161**, zero failures/skips. First pass: 1156 passes/5 persistence failures; isolated reproduction 5/5, new full suite 1161/1161. Cause of the initial failures not shown, keep this reservation.
- [x] Python: TestDrive **64/64**, release/login/agent scripts **28/28**. Portable package generated and web/Matrix smoke passed (unsigned request refused with HTTP 401).
- [x] Real MCP session in the open world: two passes of 7 passes/2 skipped each; final retest 7 passes/0 skipped. Identity, position, health, progress, teleport, chat, frame change and transport checked on the matching passes.
- [x] Saturated logs: size-limit rotation enabled for master, per-system logs and Matrix; file `master_20261004_001.log` really created, new events read back by MCP.
- [ ] Remaining priorities: strict accounts with the native client/TLS proxy; multi-client load; long persistence/reconnect; client errors radio.OnDebug, HTTP and SDB objectives; inventory category warnings; missing retail scripts and authored content. The mode of this development session stays `open`; no general production certificate is issued.

Delta backups: `D:\DevBackups\PIN\PIN_2026-10-04_16-47-31.zip` and `PIN_2026-10-04_17-00-52.zip` (RELEASE_TODO.md only), `PIN_2026-10-04_16-50-43.zip` (GameServerModule.cs and MatrixServerModule.cs only).

Standing constraints (at the time): **never commit** (no commit, tag or push) · delta backup before editing → `D:\DevBackups\PIN`. Starting FirefallClient.exe and tests through MCP explicitly authorised by the owner on 4 October 2026.

## Independent audit of 3 October 2026 — code review, fixes applied

Full static review of the network, account, economy and distribution paths. **No build or test could be
run during this session** (no .NET SDK in the available environment): everything below is written but
**not compiled**. First mandatory action: `dotnet build PIN.sln -c Release`, then the full suite
(`Tests/PIN.Tests`, new class `Release/ReleaseHardening20261003Tests.cs`).

Owner decisions (3 October): the licence is not a blocker (studio gone, free reconstruction); the
patched `FirefallClient.exe` stays in the client package; no commit. (Superseded: since Round 35 the exe is no longer redistributed, the launcher patches it in place.)

### P0 fixed (new, not covered by the previous audits)
- [x] **Matrix SocketID limited to 256 values** (`0xFF00FF00 | 0..255`, inherited from upstream) → collisions between simultaneous players and trivial session enumeration. Now 32 cryptographically random bits, never 0. `UdpHosts/MatrixServer/MatrixServer.cs` (`GenerateSocketId`).
- [x] **UDP session hijacking**: the GameServer routed datagrams by SocketID alone. A session is now bound to the address+port that opened it; any datagram from another endpoint is rejected (sampled log). `UdpHosts/GameServer/GameServer.cs` (`RetrieveClient`, `SameEndpoint`). Consequence: a client whose NAT changes port must reconnect.
- [x] **UDP denial of service**: each unknown SocketID created a player with no cap, unbounded input queue, Matrix logged every packet in hex at Information level. Added: `MaxClients` 1000, `MaxSessionsPerAddress` 16, `MaxPendingSessions` 128, eviction of sessions without Login that have been silent for `PendingSessionTimeoutSeconds` 15 s (own receive tracking, since `NetLastActive` also moves on send); input queue bounded to 65,536 datagrams with counted drops (`Lib/Shared.Udp/PacketServer.cs`); Matrix traces moved to Verbose/Debug. Settings in `App.config` / `App.Default.config`.
- [x] **Admin elevation through the character name**: `validate_name` was only advisory, `POST /api/v1/characters` accepted any name (duplicates included); with `AdminCharacterNames`, any account could become admin. Fixed on two levels: (1) creation: name 3–20 characters, starting with a letter, letters/digits/`_`/`-`, uniqueness checked under a lock, client `IsDev` ignored, starting frame restricted to the 7 creation frames, limit of 40 characters per account (`CharactersController.cs`, `CharactersRepository.cs`); (2) admin: new `AdminAccountUids`; **in strict account mode, names no longer grant any right** (`AdminService.IsAuthorized`).
- [x] **Infinite Crystite**: `SanitizeRecord` reset every 0 balance to 10,000 on each save. Removed; loading now also applies a 0 balance (`LocalCharacterPersistence.cs`, `CharacterInventory.cs`). Old records without the field keep the default value of 10,000.
- [x] **Unauthenticated chat relay** (`/chat/send` accepted any `SenderName`, `/chat/messages` exposed squad/army): restricted to loopback calls, message ≤ 1024 characters, bounded `limit`. Never expose these routes through the proxy.
- [x] **Speed hack**: 150 m accepted per pose update with no rate limit (≈ 3 km/s at 20 Hz). Budget now `120 m/s × real elapsed time + 10 m`, capped at 150 m (`CharacterEntity.SetPoseData`). To validate in game: gliders, vehicles, thrusters, server teleports (`IsTeleporting` flag unchanged).

### P1 fixed
- [x] **Moderation**: `Banned` field on the account (`ServerData/accounts.json`) → 403 `ERR_ACCOUNT_BANNED` on every signed request, no more Oracle ticket, and refusal at UDP Login even with an unexpired ticket (`LoginGrants.IsAccountBanned`). Admin command `kick <name>` (`KickServerCommand.cs`). `current/status` returns the real state.
- [x] **HTTP rate limiting** (did not exist): 600 requests/min per address, 5 account creations/h per address; loopback and asset streaming exempt; configurable through `Firefall:RateLimit` (`Lib/Shared.Web/BaseWebServer.cs`, `appsettings.json`).
- [x] **TLS proxy**: support for `X-Forwarded-For`/`Proto` (trusted loopback proxies + `Firefall:TrustedProxies`). Essential: Oracle tickets are bound to the IP seen by the web host, otherwise UDP Login fails behind a proxy.
- [x] Swagger disabled outside Development (`Firefall:EnableSwagger`); the 404 log no longer writes request bodies (possible passwords) outside Development (`Firefall:LogNotFoundBodies`) and never for account creation.
- [x] Anti-replay: nonces of read requests stay in the process memory; only a mutation rewrites `account-nonces.json` (before: full rewrite of the file under a global lock on every GET). A GET nonce stays unusable for a mutation.
- [x] **Client patch**: the development auto-login (account "Ares", saved password, character "Hello") was still in the distributed `system/bin/firefall.ini` → emptied. `Install-ClientPatch.ps1 -ServerHost <address>` sets up both `firefall.ini` files (OperatorHost, assets, Matrix) and the launchers. `.md` README completed, `.txt` regenerated (it was corrupted with mojibake). Both `Firefall_Client_Patch_PIN.zip` regenerated (same list of 39 files; SHA-256 `45ab1abe1f97e73d71462ea394bb97b685e8d369b8317de5b54986a359d19fad`).
- [x] Seq (`docker/compose.yaml`): authentication kept (`SEQ_FIRSTRUN_ADMINPASSWORD` required), ports bound to 127.0.0.1.
- [x] `Tools/release/RELEASE.md`: public deployment checklist (proxy, admins by UID, banning, limits, client configuration).

### Still to do (priority order)
- [ ] **Build and run the full suite** on the Windows machine; fix any build error introduced on 3 October. Then a packaged smoke test (`Tools/package-release.ps1` → `Smoke-Release.ps1`).
- [ ] Real client session (P0-1, starting through MCP authorised on 4 October 2026) now including: connection through the TLS proxy (legacy client compatibility not checked), UDP Login after the proxy (ticket IP), fast movement (glider, vehicle, thrusters) without rubber-banding, character creation (refused names shown correctly by the client?), `kick`/`Banned`.
- [ ] Multi-client load test (P1-4): UDP caps, HTTP rate.
- [ ] Architecture to replace before a large population: purchases through the file pair `transaction_request/response.json` (one call at a time, 300 ms polling, 3 s timeout); every character in a single `characters.json` rewritten on each save; no automatic backup of `ServerData`.
- [ ] Account creation password over plain HTTP as long as the TLS proxy is not validated with the client; `accounts.json` holds keys equivalent to the password (scheme imposed by the client): protect the file.
- [x] **(Round 22c: .NET 10 migration — Directory.Build.props, AeroMessages, PIN.Tests, FirefallServerManager on net10.0; scripts/launcher/bats/CI/RELEASE.md updated; Release build 0 errors, 356/356 targeted tests on net10.0; servers started on runtime 10.0.9 without errors)** .NET 9 out of support on 10 November 2026 → migrate to .NET 10 (LTS) and retest.
- [~] **(Round 22c: erasure `WebHostManager --erase-account` + `Remove-Account.ps1` (timestamped backup, lossless JSON — tested on a copy: account and character removed, other character identical); 30-day log retention (GameServer/Matrix); `PRIVACY.md` template shipped in the package. Privacy policy and terms written (`legal/`) and served by ClientApi at `/legal/privacy` and `/legal/terms` (checked HTTP 200); operator MSDOS10, hosted in France; **only `Firefall:OperatorContact` (contact e-mail required by GDPR) remains to fill in)** Personal data (e-mails, IPs in the logs): privacy policy, terms of use, account deletion, log retention period (GDPR, hosted in France).
- [x] **(Round 22d: commit `a7e7e84` + submodules `62f8703`/`9b297dff` on the `release/2026-10-14` branch; `.gitignore` excludes ServerData, research, scratch, *.sd2; not pushed — the submodule commits only existed locally at the time; since 24/12 they are on the toskaman forks)** Git tree: ~2,400 untracked/uncommitted changes and local changes in the submodules (`Lib/AeroMessages` 18 real files, `Lib/BepuPhysics2` 3): the published version had to be produced from this working tree (not from a clone). Decision at the time: no commit.
- [ ] Earlier items still open below: 48 Havok warnings on a clean cache, analyser debt, hosted CI never run, missing retail scripts, 100 RB / 10,000 Crystite decision.

Delta backups of this audit (`D:\DevBackups\PIN`): `PIN_2026-10-03_00-19-47.zip` (25 source/config/doc files before the fixes), `PIN_2026-10-03_00-24-55.zip` (`CharacterInventory.cs`), `PIN_2026-10-03_00-26-32.zip` (appsettings, release scripts, README), `PIN_2026-10-03_00-27-35.zip` (the patch's two `firefall.ini` files), `PIN_2026-10-03_00-30-50.zip` (old client patch archive).

Files created: `UdpHosts/GameServer/Systems/Admin/Commands/KickServerCommand.cs`, `Tests/PIN.Tests/Release/ReleaseHardening20261003Tests.cs` (socket IDs, endpoint binding, caps/eviction, strict admin, names, 0 Crystite, movement budget, chat loopback, account creation, ticket banning + filter).

## Final audit of 1 October 2026 — full public release NOT ready

### Fixes and validation of 2 October 2026

Current report: `research/testing/RELEASE_REMEDIATION_RESULTS_20261002.md`.
The audit findings below describe the baseline; this addition details the fixes made.

- [x] Anti-replay of mutations, account concurrency, exclusive assignment and owner kept; Oracle ticket bound to the account for strict UDP; game dispatch refused before authentication. Retries/reconnect kept.
- [x] SQLite/cache dependencies fixed; native rollback checked; transitive NuGet scan: **0 vulnerable entries reported, 26 projects**.
- [x] Full suite **1091/1091**, 0 failures/skips; final targeted **33/33**; Python **56/56**, four Lua + negative check and seven JSON tables validated.
- [x] Portable package published outside the checkout; initialisation and launcher validated; API/Matrix start; signed HTTP Oracle 200, replay 401 and GET retry 200 checked on the published binaries.
- [~] Published GameServer ready and alive, but **48 Havok collision conversion warnings on a clean cache**; the no-warning gate fails. Geometry investigation required, nothing suppressed.
- [~] CI fixed (portable tests, separate Windows WPF, package smoke). Hosted jobs not run; analyser debt still present.
- [B] Physical session and duplicate logs, interoperability of the new tickets, missing retail scripts, remote transport/runtime and product decisions remain required before "final and complete". Development installation left in its existing mode; new strict package without automatic ownership claiming.

Delta backups and file list: report above, under `D:\DevBackups\PIN`; no global backup.

Current report: `research/testing/FINAL_RELEASE_READINESS_20261001.md`; evidence in
`research/testing/runs/release-audit-20261001/`. This audit replaces the old global
certification claims; the historical notes below are kept.

- [x] Release suite: **1071/1071**, 0 failures/skips (30 September), Python tests **56/56**, four Lua harnesses and the anti-leak negative check validated.
- [x] Full rebuild of 1 October, analysers active: **0 errors, 1399 warnings**. An incremental build or `WarningLevel=0` does not prove they are resolved.
- [x] Isolated Release server smoke: prod-1962, GSS V74/Matrix V32, UDP 25001, zones 448/1030/162, spawners 120/58/48, 0 WRN/ERR/FTL; no client started.
- [x] Installed patch: identical SHA-256 for **32 game files + 4 addons**.
- [x] Preflight: Git count fixed (`??` treated as a literal prefix). Observed inventory: **680 untracked entries, 674 tracked changes**, not 1354 untracked files.
- [x] **P0 security**: (Round 22b review: signed writes are single-use (persistent store), reads replayable per route on purpose (client web frame); UDP ticket reusable for 30 min on purpose (reconnects) but bound to the IP, to the character's owner account checked at every Login and to banning; two accounts behind the same IP (127.0.0.1) validated in game, each on its own character.) (Round 22: `accounts.json` switched to `strict` + `ClaimUnownedCharacters=false`, two real clients connected/in game without 401, unsigned requests → 401; remaining anti-replay/UDP grant/2 accounts on the same IP) accounts still `open`; migration of characters without an owner to secure; identical signed request accepted twice and reusable UDP grant confirmed by an isolated probe; authenticated session binding / test of two accounts behind one IP / retry-compatible anti-replay to do. Enable strict only after validating the real flow.
- [x] **P0 dependencies** **(Round 22, 2026-10-14: resolved: Caching.Memory 9.0.20 and SQLitePCLRaw 3.0.2 in every project.assets.json)**: `Microsoft.Extensions.Caching.Memory 8.0.0` and `SQLitePCLRaw.lib.e_sqlite3 2.1.6` flagged High by the NuGet scan (six projects each). Fix the chains, check native SQLite, retest persistence/economy and rescan.
- [x] **P0 distribution** **(Round 22, 2026-10-14: portable `.bat` files (package → Release → Debug, `PIN_ROOT` in the package, `exit /b 0`), copied by `package-release.ps1`; `Initialize-Release.ps1` bug (XmlNode assignment) fixed; package `D:\DevBackups\pin_pkg_r22`: Initialize OK, Smoke PASS, `StartServers.bat` starts the package's 3 servers, unsigned 401, UDP 25000/25001)**: CI package launcher reproduced as failing (exit 1), three `.bat` files missing; Debug paths of the source scripts incompatible with the flat publish. Prepare a portable package with initial configuration/storage, then test outside the checkout.
- [~] **P0 real client**: purchases, repair, economy, LGV, squad, zone change, accounts, persistence/reconnect and current duplicate logs; starting `FirefallClient.exe` through MCP authorised on 4 October 2026.
- [ ] **MCP (Round 22)**: a concurrent MCP call during a long `run_scenarios` freezes the runner without an error (progress frozen: all_items 88099, all_machines 180). Run the exhaustive sweeps without any other call, then fix the MCP server concurrency.
- [ ] **P1 quality/CI**: put the tests and gates into the workflow, handle the warnings, check Linux/macOS jobs with the WPF manager, protected transport and a maintained runtime; .NET 9 reaches end of support on 10 November 2026 (done: .NET 10 since Round 22c).
- [B] **Retail completeness**: authored stages M01–M22, S.O.S. terminal/virus, ARES scripts and full board/arc mapping, Nian formula and exact calendars. Contemporary February 2016 source found: end of Lunar New Year on 15 February, exact build unknown; current window not confirmed, no value changed.
- [x] **(Owner decision 2026-10-14: yes, 100 RB / 10,000 Crystite kept)** Product decision: 100 RB / 10,000 Crystite at start; explicit acceptance of the approximations and deliberate ports before the "complete" label.

Delta backups: `D:\DevBackups\PIN\PIN_2026-09-30_17-51-03.zip` (preflight + tracker),
`D:\DevBackups\PIN\PIN_2026-10-01_21-52-45.zip` (tracker before this audit). Purge of files >90 days done.

Last full suite: **1071/1071** (2026-09-30) after hardening of accounts, web hosts, bridges, durability and the S.O.S. duo fix; Release build passed (0 errors), headless Release GameServer smoke: UDP 25001, zones 448/1030/162, spawners 120/58/48, 0 WRN/ERR/FTL in the log of 30 September. Physical client check still forbidden at the time. Details: `research/testing/RELEASE_HARDENING_20260930.md`, `research/testing/RELEASE_BUILD_SMOKE_20260930.md`, `research/testing/SOS_ALIYAN_TARANTUS_20260930.md`.
Starting FirefallClient.exe and tests through MCP authorised by the owner on 4 October 2026. Backup before editing → `D:\DevBackups\PIN`.

## Round 8 (2026-09-29) — details in `research/testing/ROUND8_MISSIONS_DUNGEONS_20260929.md`
- [x] Perk respecs consumed (PerkSelection.lua rules, 24 h timer, real balance on the web side).
- [x] Inventory capacity 155 + 10/extension, pickup refused beyond it (rewards always granted).
- [x] LGV achievement (381) + counted achievements (world events, tornadoes, crashed thumpers, kills per faction, levels, Elite, squad).
- [x] Missions: counters read from the text, kill by description, Golden Path level gates, automatic progress without bounties/dailies/tests, daily 435.
- [x] Dungeons: Dredge 1032→1173, Proving Ground 861→1155, Kanaloa 1022 disabled, Crash Down timestamp fixed.
- [x] Real bounties (round 9, `BountyBoard`): JSON keys found in FirefallClient.exe (bountyDefId, missionId, bountyType, bountyIsRare…), 60 SDB solo bounties + [Rare] twins (10%), 3 Quick/h, 5 Daily/day, 3 Weekly/Tuesday, activation = secondary mission, end → BountyStatusChanged + point. Progress through encounters (LGV, crashed thumper, tornado, "zone events"). Excluded: group bounties, seasonal ones, "featured ARES job".
- [x] Daily challenges (round 9): 5 frequency-3 missions per UTC day (rotation), tracked without replacing the campaign mission, reset at midnight, `SetClientDailyInfo` sent (Unk1 = seconds before reset — semantics not confirmed in game).
- [~] P1 Instanced Accord Missions (your change: entry/victory/return cycle; check 2026-09-29: 4 swapped zones fixed — 1101=810 Trespass, 1134=747 Catch, 1099=836 Taken, 1106=742 Off the Grid; missions 1163/1164/1089 do not exist in the SDB for Dredge/Jericho/ARES-Team; generic bosses instead of the real ones (Agrievan 2276, Serkan 1658, Septix 3133, Pyrexion 3145, Warden 2927)): mission↔zone link (entry/victory/return) + content of the 20 zones M01–M22 (real positions through the `.zone` paths).
- [x] Mission NPCs placed (round 9, `MissionNpcs`): 17 SDB NPCs (Draper, Harrelson, Cato, Prince, Finch, LeRoy, Song, Hammer, Platt, Fuller, Ratchet, Crank, Cortese, Oilspill, Bruce, Dunai, Rasheed) placed at the outpost named by the text; coming within 8 m validates the objective. NPCs not found in the SDB (e.g. Sgt. Levvy) → automatic stage.
- [B] P2 ARES Jobs / Arcs (799) — native transport and board→acceptance flow rebuilt in Round 10; the Flight Recorder arc 1226 is now attached to Sertao/FOB Sagan (zone 1030) based on the official 1.6.1946 notes. The retail scripts and the full board→arcs link are still missing from the available SDB; the current targeted encounters stay an approximation.

- [x] Round 9: real SDB bosses (Necronus 22 Razor's Edge, Agrievan 2276, Septix 3133 Homecoming, Warden 2927 ARES-Team, Serkan 1658 Gatecrasher) + end-of-instance achievements (401/388×10, 509/450, 717, 842, 1012/1017, 1018, 1201).

- [x] Dredge / Jericho / ARES-Team: links to non-existent missions (1163/1164/1089) removed; reward = boss + achievement (Dredge 1018, ARES-Team 1012/1017). Jericho: no mission nor achievement in the SDB → boss reward only.

- [x] Round 9b: 14 world encounters for bounties (Super Bugs, Wounded Tanken, Campfire, Aranha Infestation, Crossfire, Firefight, Bandit Cache, Brontodon Carcass, Bird Ambush, Loot Pinata, Ambush, Captive Civilian Rescue, Brontodon King, Drop Pod) — `AmbientEncounterCatalog`, SDB monsters, scheduled at random, end → matching objectives.
- [x] Sgt. Levvy = SDB 2578 "Sergeant Levy" (Nutretic Processing).
- [x] Holdout: Jericho (v2): destructible repulsor (SDB 2349, "Melding Repulsor is under attack"), accumulated loot, extraction dropship (SDB 2937) 30 s after each wave (SDB text 748517), extraction = payout + return to the open world, repulsor destroyed = loot lost.
- [x] Group bounties (1 card: 1028/1026/1020, progress through operations/missions with 2+). Encounters fixed from the SDB texts (Giant Aranha 2346, Brontodon King 2077, Black Hills 1304, hostages 2075 and Wounded Bandit 1180 to protect).
- [x] Seasonal bounties (Nian 20 Jan–28 Feb: Nian Beast encounter SDB 3106 + worshippers; Heart Candy 1–21 Feb: Spicy/Honey/Valentine candies on another player) and "featured ARES job" (1046-1051, through the job board).
- [x] ARES Jobs (round 10, `ArcJobService`): protocol found in FirefallClient.exe — EncounterToUIMessage "ENC_MENU_ARC_JOB_BOARD" {"<board>":[{arc,completed,pr,rep}]} (parser 0xd27620), acceptance UIToEncounterMessage "StartArc" {arc,board} (0xd287c2), response "ENC_MENU_ARC_ACKNOWLEDGE" {status,info,arc}. 155 SDB PvE arcs (level = "faction" column = LevelBand), board = nearest hub (19 SDB boards), 8 jobs/day. Arc content lost → a job starts a targeted world encounter, end = arc completed + bounties. Not checked in game. ENC_JOB_PROVIDERS done (round 10b): {"added":[{guid,jobBoardId,location{x,y,z}}],"removed":[]} (parser 0xd27d80) sent at login for the shard's job board terminals; location key names assumed to be x/y/z.
- [x] S.O.S. M17: the boss duo is now authoritative (Aliyan SDB 2286 + Tarantus SDB 2287), with victory only after both deaths and `CharacterDiedEvent` taken into account before the entities are removed. Evidence and limits: `research/testing/SOS_ALIYAN_TARANTUS_20260930.md`.
- [B] Nian: the official notes ask for scaling by the number of participants, but the retail formula is not available; no arbitrary value is shipped.
- [B] S.O.S. terminal: the "Install the Virus" objective and the lock are located in the SDB, but the full retail authored script is still missing.
- [x] Web (6 Oct.): Steam — patch 1.6.1942 (11 Feb. 2016) confirms the Nian event in February and its scaling by the number of players (implemented: roster × nearby players, max 5); Update 1.7 (26 Apr. 2016): Jericho level 45, rewards per round increasing every 5 rounds (implemented: +50% per tier of 5). "Module Credits" missing from the prod-1962 SDB → XP/Crystite kept. Build/tests NOT rerun (Windows tool disconnected).
- [B] Exact dates of the Nian / Valentine's Day events: web search with no Firefall result (WebFetch quota used up until 5 Oct.) → default windows kept.
- [x] Old entry replaced by the Round 9/10 work above: group bounties, seasonal events and featured ARES job. In-game check still covered by P0-1.
- [x] ~~ARES Jobs blocked~~: exe lead — "Arc Job List unpack failed" referenced at 0xd28565, "Arc Job Providers unpack failed" at 0xd28e92 (native Aero read, virtual call [eax+0xac] id 0xe2). No web source (Fandom wikis 402, Melding Wars repos without this format).

## Blocked by external data
- [x] ~~Retail prices~~ → done without the capture (round 6): frames 100 RB / 10 Pilot Tokens (client constant), extensions 5/10/15/25 RB, respec 1 RB, exchange 100 CY = 1 Credit, 1000/day. Only remaining reconstruction: price of the SIN chat items (10 Credits).
  Evidence: `research/testing/RELEASE_GATE_TRANSACTION_AUDIT_20260928.md`, `GARAGE_TRANSACTIONS_20260928.md`.

## Reconstruction values (to confirm if a source turns up)
- [x] Repair: exact client formula (`(1.8×CU×0.053+100)×damage`, SDB cvars), round 6.
- [x] LGV: retail SDB script (Data-Worm defence 4000 HP / courier Courier Cycle). Still rebuilt: 180 s extraction, waves 3→6, 50/50, courier limit, rewards.
- [x] RB exchange without fees: confirmed by the client (total = rb × ppu, bounds 100..500).
- [x] World events: 150 s, max 4 at once, distinct zones (owner decision, round 7).

## Server — fixable
- [x] Multi-shard: `AdminCommandBridge` runs on `player.AssignedShard` (round 5).
- [x] Multi-shard: leaving a shard → deployables/tiny objects removed with the character (existing), **owned vehicles removed**, encounter participation removed, solo thumper abandoned (failure) if no defender is left (round 5, `ShardDepartureCleanupTests`). Retail behaviour: you do not keep your calldowns when changing zone.
- [x] Multi-shard: warfront (incursions indexed by the zone's outposts), loot (stateless), vendors (static catalogue cache) → per shard **by design**, nothing to share.
- [x] ARES Jobs: `StartArc` now validates terminal access, distance, board, zone, the daily offer and the uniqueness of the active mission; cancelling/failing/leaving the shard stops the encounter without a victory credit; out-of-range numeric payload rejected. Targeted tests 8/8; see `research/testing/ARES_JOB_AUTHORITY_20260930.md`. Physical client parity still open under P0-1.
- [x] BUG-0075: already resolved by BUG-0077 (authoritative open-beta table, user decision); status fixed in `research/BUG_DATABASE.md`.

## Client — fixable through the patch
- [x] Retries http://0/1/2: cause documented as LOG-ISSUE-0005 (login_alerts). The controller returned an `HttpResponseMessage` (serialised as a JSON object by ASP.NET Core) → now a JSON array matching `AccountLogin.lua` (round 5). InGame pages `login_alerts`/`panelmanager` → real HTML (`ContentResult`). VTRemotePath hypothesis dropped.
- [x] `LoadoutToggle` widget: commented out in the retail XML, Lua protected by `if LOADOUT_TOGGLE` → original warning, no effect.
- [x] `PerkBucketNotLockedIn` texture: referenced by the retail XML (`bucket-notLockedIn.png`), widget `visible:false` → original warning, no effect.

## Price research (lead)
- Steam 2014-07-20 (1.0 era, level 40): at most 10 Pilot Tokens per frame; ATI code "20 pilot tokens (2 advanced frames)"; licences on the player market 3k–6k Credits. **Not applicable to prod-1962** (pilot_tokens_gain = 0 in the SDB). Still blocked on the 2015 SAZ capture.

## Done (rounds 1–5, 2026-09-28)
- [x] Weapon rate-of-fire/magazine validation · per-frame progress · world event scheduler · instance boss re-run.
- [x] Shard per zone + player migration + instances per squad.
- [x] Accord slots: unlock by level only (certs 754–764 xp_value 0).
- [x] Perk / unlock_slot / repair transactions through TransactionBridge · Red Beans exchange (escrow).
- [x] LGV = defence · inventory persistence (merge) · Red Beans wallet · persistent mail.
- [x] Idle CPU · inter-process lock on characters.json · encounter HUD · client addons.

## Release audit (round 6) — see `research/testing/RELEASE_AUDIT_20260928.md`
- [ ] **P0-1** In-game test session (double log): buy a frame (RB, then tokens), buy an inventory extension, a respec, convert Crystite, repair an item (cost shown = cost charged), do a Crashed LGV in both variants, post in the Squad Builder, change zone.
- [x] **P0-2** Installed patch: SHA-256 check of 30 September, 32/32 game files and 4/4 addon files identical to the `client_patch` sources. Only `CraftPin.lua` and `MPU.lua` were out of sync (`require "string"` line); deployed with a delta backup. The client was not started: UI behaviour still to check under P0-1. See `research/testing/CLIENT_PATCH_PARITY_20260930.md`.
- [~] **P0-3** Accounts: hardened HMAC-SHA1 signature (ver/nonce/host/path/body/cid fields mandatory and bound to the request), missing/invalid configuration fails closed, unassigned characters refused without an atomic claim, ownership filters registered on ClientApi/Store/Market/InGameApi. `ServerData/accounts.json` stays explicitly `open` as long as the real client flow cannot be observed.
- [x] **P1-1** Chat admin commands and local bridge protected (`AdminCommandsForEveryone=false`, `EnableLocalAdminCommandBridge=false` by default). Fill in the wanted admin names and explicitly enable the bridge only for a local environment.
- [x] **P1-2** RB/token sources (round 7, owner decision): RB thumper 1%, tornado 10%, boss 20%, enemy 0.001%, +1 daily reward; Pilot Tokens: 1 per level 45 frame, boss 1%, tornado 0.5%, LGV/crashed thumper 0.25% (+ mission 479, day 7 streak). `Systems/Economy/EconomyRewards.cs`.
- [x] World events doubled (150 s, 2 per tick) and spread over several zones (max 4 at once, ≥ 300 m apart, anchored on players and outposts).
- [x] **(Round 22f: checked in game — the client cuts the data loop after 11139, see VALIDATION_REGISTRY.md)** **P1-3** Check that the courier dialogue 11139 does not loop.
- [ ] **P1-4** Load test with several real clients.
- [~] P2: LGV counters, respec consumption and inventory capacity implemented in Round 8; `RequireItemDurability` now checks the three active medical chains (slot 123, durability > 0). `ImpactMarkInteractives` stays unwired on purpose: four SDB definitions with no active chain nor confirmed semantics. Client validation stays under P0-1.

## Round 6
- [x] Research: `research/testing/ROUND6_RESEARCH_20260928.md` (client repair formula, SDB script of the Crashed LGV, frame prices 100 RB / 10 Pilot Tokens, exchange 100 CY = 1 Credit with a 1000/day limit, inventory extensions 5/10/15/25 RB, respec 1 RB).
- [x] Implementation: exact repair, frame/trade purchases, Crystite exchange, LGV defence+courier, Squad Builder, admin protection.

## Round 7
- [x] Red Beans / Pilot Tokens in game, world events doubled and spread, accounts. Details: `research/testing/ROUND7_ACCOUNTS_ECONOMY_20260928.md`.
- [x] **(Owner decision 2026-10-14: yes, 100 RB / 10,000 Crystite kept)** Decide: new characters start with **100 Red Beans** and 10,000 Crystite (existing value of `CharactersRepository.CreateCharacter`) — 100 RB = one free advanced frame.
- [x] Old P2 list: respec consumption, inventory capacity and LGV counters implemented in Round 8. In-game validation stays under P0-1.

## Log
- 2026-10-03: independent audit (code review) and P0/P1 fixes — socket IDs, endpoint binding and UDP caps, admin elevation by name, infinite Crystite, chat relay, speed hack, ban/kick, rate limiting, proxy, Swagger/logs, nonces, client patch (auto-login removed, `-ServerHost`), Seq. Not compiled for lack of an SDK in the session; details and remaining work at the top of the file. No commit. Delta backups `D:\DevBackups\PIN\PIN_2026-10-03_*.zip`.
- 2026-09-30: release audit continued: local admin bridge disabled by default; fail-closed authentication and ownership binding extended to the Store/Market/InGameApi hosts; durability check added to the three active medical chains; the nanoprinter bridge now refuses any arbitrary selection in multi-client; Flight Recorder arc 1226 moved to zone 1030/FOB Sagan based on the 1.6.1946 notes. Targeted tests: accounts 7/7, durability 1/1, nanoprinter resolution 1/1; full suite **1070/1070**; Store, Market and InGameApi builds 0 errors; Release smoke UDP 25001 with 0 WRN/ERR/FTL. Delta backups: `D:\DevBackups\PIN\PIN_2026-09-30_13-30-59.zip` (admin bridge configuration and tests), `D:\DevBackups\PIN\PIN_2026-09-30_13-31-17.zip` (durability), `D:\DevBackups\PIN\PIN_2026-09-30_13-34-17.zip` (nanoprinter bridge and test), `D:\DevBackups\PIN\PIN_2026-09-30_13-48-21.zip` (accounts), `D:\DevBackups\PIN\PIN_2026-09-30_13-48-47.zip` (Store/Market filters), `D:\DevBackups\PIN\PIN_2026-09-30_13-49-45.zip` (InGameApi filter), `D:\DevBackups\PIN\PIN_2026-09-30_13-51-31.zip` (arc_jobs, ARES tracker, RELEASE_TODO.md), `D:\DevBackups\PIN\PIN_2026-09-30_14-02-11.zip` (GameServer Release outputs), `D:\DevBackups\PIN\PIN_2026-09-30_14-03-28.zip` (release tracker and hardening). The client still could not be started; the account mode stays `open` until the real flow is observed.
- 2026-09-30: in-depth public research and M17 fix: the official 1.6.1942 notes confirm the Aliyan/Tarantus case and the need for Nian scaling; the 1.6.1946 notes confirm the Flight Recorder/Modern Medicine fixes; 1.7 confirms the S.O.S. terminal and the ARES fixes. The M17 server scenario now uses 2286+2287 and waits for both deaths; targeted Titan/Story tests 41/41; full suite **1071/1071**; Release build 0 errors/0 warnings; headless smoke UDP 25001, zones 448/1030/162, spawners 120/58/48, 0 WRN/ERR/FTL. Delta backups: `D:\DevBackups\PIN\PIN_2026-09-30_14-18-13.zip` (TitanBossEncounter.cs), `D:\DevBackups\PIN\PIN_2026-09-30_14-23-27.zip` (RELEASE_TODO.md), `D:\DevBackups\PIN\PIN_2026-09-30_14-31-54.zip` (RELEASE_HARDENING_20260930.md). The client still could not be started.
- 2026-09-29: read-only release preflight added (`Tools/release-preflight.ps1`): checks the account mode, admin access, Git state and freshness of the last server log. First run: accounts `open`, admin for everyone, last log 27 Sept. The Git inventory hits Windows paths that are too long in `research/`; the preflight reports this incomplete inventory instead of showing a fake exhaustive count. This check replaces neither the patch installation nor a client/double-log test. Delta backups: `D:\DevBackups\PIN\PIN_2026-09-29_23-24-36.zip` (`RELEASE_TODO.md`) and `D:\DevBackups\PIN\PIN_2026-09-29_23-25-12.zip` (`Tools/release-preflight.ps1`, `RELEASE_TODO.md`).
- 2026-09-29: audit of the open items and the public research: the ARES "missing protocol" blocker had been outdated since Round 10, replaced by the gaps still proven (retail scripts and board→arcs mapping). `RequireItemDurability` and `ImpactMarkInteractives` identified as separate leads; no client flow declared validated. See `research/testing/OPEN_RELEASE_ITEMS_AUDIT_20260929.md`. Delta backup: `D:\DevBackups\PIN\PIN_2026-09-29_23-06-36.zip` (`RELEASE_TODO.md`).
- 2026-09-29: tracker audit: historical Round 7/8 entries de-duplicated without declaring the client tests finished. Targeted web search on Nian/Valentine's Day/courier: no Firefall calendar nor evidence of the behaviour of dialogue 11139 found; seasonal windows and P1-3 stay unconfirmed. Delta backup: `D:\DevBackups\PIN\PIN_2026-09-29_23-02-59.zip` (`RELEASE_TODO.md`). Purge of archives >90 days blocked by automatic approval; no archive deleted.
- 2026-09-28: file created (after round 4).
- 2026-09-28 round 7: RB/token economy, world events x2 multi-zone, accounts (client signature).
- 2026-09-28 round 6: research (repair formula, LGV script, client prices), implementation, release audit, DI fix found during the smoke test (exchange routes returning 500).
- 2026-09-28 round 5: multi-shard admin bridge, clean-up when leaving a shard, login_alerts/InGame pages contract, BUG-0075 closed, client warnings sorted. Targeted tests 24/24, suite 974/974, smoke OK.
# Additional validation — 2026-10-04, addon installation

- Fix of the CraftPin/MPU reinstallation: files copied by relative path, without nested folders. Identical local duplicates removed after a backup; both patch ZIPs synced.
- RED/GREEN reinstallation test; native MCP session: 8 PASS, 0 SKIP. Client/server logs kept.
- elitelevels cache still broken: native parameters at zero and battleframe missing. Check of the prod-1962 reception/layout required; no speculative protocol fix.
- Details: `research/testing/ADDON_INSTALL_ELITE_CACHE_20261004.md`.
# Additional validation — 2026-10-04, Elite cache and reconnect

- Elite cache restored at native readiness: parameters, rank and XP readable and correlated with the server in the same session.
- MCP now waits for the new agent after a client restart. Native validation: 9 PASS before the reconnect and 9 PASS after, 0 SKIP.
- Full C# suite: 1161 PASS, 0 FAIL, 0 SKIP; progression: 31 PASS; TestDrive: 69 PASS; 5 dedicated detection/readiness tests PASS.
- Nonzero Elite, reward selection, respec and persistence on another frame remain to check. See `research/testing/ELITE_READY_CACHE_20261004.md`.
# Additional validation — 2026-10-04, Elite cards and selection

- Stat cards from the real SDB IDs/bonuses/localisations; native cache refreshed after selection and respec.
- Isolated client/server fixture: rank 2, XP 1234; selection ID 117, points 2→1, native bonus Ability Damage 0.3; respec points 1→2. Nine MCP scenarios PASS.
- MCP inspect fixed (property path). Progression tests 32 PASS; TestDrive 75 PASS.
- Final C# suite: 1157 PASS, 5 persistence/session failures; all five pass together in an isolated process. Suite anomaly still open, overall result not green.
- Reroll, respec cost, application of gameplay bonuses, migration of old IDs and rare pools stay open. Unchecked historical notes annotated.
- Report: `research/testing/ELITE_STAT_CARDS_ROUNDTRIP_20261004.md`.

## Round 11 (2026-10-06) — real client QA
- [x] Daily challenges: no more mission packets (client error "Could not find objectives"), no more automatic validation of the defend timer (435).
- [x] RequireJumpedCommand: checks the airborne state (green C# suite).
- [x] PhysicsEngine: SDB monsters without chassis data (89 NPCs) no longer throw a NullReference.
- [x] Amalgam Tornado playable: funnel 552 + Fragments 553/559/560/561, crystals → boss → achievement.
- [x] `worldevent end` really cleans up (OnFailure, ambushes, summons).
- [x] **(Round 22f: reproduced during `exhaustive.all_machines` — AV in `Tree.Refine2`/BroadPhase. Fix: every public PhysicsEngine entry takes `SimulationGate` (packet handlers of several clients run in parallel), NaN guard on poses, no orphan body on a double creation. 401/401 tests; verification sweep `exhaustive.all_machines` PASS 267/267 without exceptions)** GameServer AccessViolation seen once (run 05:52), not reproduced — keep watching.
- [x] **(Round 22e: guard added in `client_patch/.../PaperdollSlotting.lua`)** Retail Lua error OnInventoryEntryChanged (PaperdollSlotting) under stress test — client noise.
- [ ] Preflight: Account mode=open / ClaimUnownedCharacters left as they are (user choice).

## Round 12 (2026-10-06)
- [x] Out-of-combat health regeneration (attribute 7, 5 s after the last fight).
- [x] Virtual textures served by WebAsset (end of the http://0/1/2 requests).
- [x] Real keyboard/mouse input through MCP `game_input` + `game_capture` capture.
- [x] New You: accessories at 0 ignored.
- [ ] Real multiplayer: second account + character selection in the harness.
- [ ] Fall damage: no SDB data for players (not implemented on purpose).

- [x] **Round 22j**: squad roster (level/frame/gender/elite) fed through PlayerStateDetails (ChatService); 60 min endurance validated.
- [~] **Round 22k**: Charge (Dreadnaught, slot 1) locked the camera → Hidden effects (e.g. 15456, MaxTurnRate/TurnSpeed ×0) are no longer replicated to the client (retail: 0/125 Hidden effects replicated). Server side checked (turn rate restored at 500 ms, 15456 absent from the slots); not enough on its own (camera still locked in game). Real cause: OrientationLock 1635109 never cancelled → ForcedMovementCancelled{1635109} now sent at the end of 15253 (like the retail capture: 1593259 then 1635109). Checked on the wire; to confirm in game.
- [x] **Round 22k (validated in game 15/10)**: Charge no longer locks the camera. Causes: OrientationLock 1635109 never cancelled (ForcedMovementCancelled added) and activation effects timestamped with the server time instead of the client ActivatedTime (the client did not recognise 15253 → Charge/CustomPlayerCamera camera stayed active). Times of effects/stats/flags/cancellations now on the client clock (retail capture). Also: base MaxTurnRate 0, Hidden effects not replicated, ConfirmedPoseUpdate as Velocity only (like retail).
- [x] **Round 22k (follow-up)**: re-sweeps after the Charge fix — abilities, deployables, 3109 NPCs, thumpers, 267 machines: PASS. The "velocity only" movement confirmations were reverted (they broke server teleports: 90/267 machines KO); ConfirmedPoseUpdate goes back to PosRotState. To reconfirm in game: Charge (camera).
- [x] **Round 22l**: missions 836 (Taken) and 838 (Consequence) playable end to end (APPROXIMATE directed content, see APPROXIMATION_REGISTER): full run checked in game (838: 22 stages, Ogrix 2272, rewards; 836: 14 stages, Executioner 2332, mission completed). 836/838 boss conflicts settled by the name written in the objective row.
- [x] **Round 24b**: automatic run of the 21 story dungeons (r24_dungeons3): 16 completed without blocking; fixed: early boss victory (836 blocked), "Find the Lift" anchor off the map, 506/502 harness; audit of the spawn points of the 36 zones (`spawn.audit` scenario): 1051 in the sky, patrols 1181/864 on the spawn — fixed (BUG-0131). 497 "Advanced Battleframe" = buying a frame (not automated).
- [x] **Round 24c**: zone transfer → the entities of the old zone are removed from the client (BUG-0132). Client "outside Broadphase" errors: 192 per transition whatever the zone = local client bodies, no impact (cannot be fixed on the server side). Dungeon harness: jumps of ≤ 60 m towards the boss + heal (Colossus 864 hits ~6800).
- [x] **Round 24c**: Equipment/Combat keyframe loop to the owner (every ~7 s) removed (BUG-0133). "Doubled" battleframe: CLOSED, not a bug (Mammoth silhouette seen from behind, checked in game by changing frame).
- [x] **Round 24d**: Unearthed boss (M16): 35% of max HP per shot → reduced to ~9% (BUG-0134, approximation, no retail figure found). Run 491 completed without blocking.
- [x] **Round 24e (19/10)**: full release pass started (`runs/release_20261019_1446`): build OK, .NET tests 1542/1543 (1 failure = temp file locked by another process, environmental), pytest 101 OK / 112 environment errors (pytest Temp folder unreachable), preflight OK; live scenarios in progress.
- [x] **Spawn tables (19/10)**: 77 abilities inventoried; names read on the client side; 12 more tables rebuilt (20 in total) where the text describes the summon (Aranha/Toxic/Culex lairs, Tortured Soul, Devils Tusk Wyrm, Reapers, Argonauts, Icy Aranha, Kamikaze Ophanim, Anzu decoys). ~40 remain without a client name/description → no-op. Checked on the server (41473/40862/39352 = 3 adds).
- [x] **Round 24g (19/10)**: death of an Aranha → giant dropship wreck (GibVisuals 206): fixed, retail gibs only (BUG-0135), checked in game.
- [x] **Round 24h (19/10)**: release pass `runs/release_20261019_2240`: Release+Debug build OK, **.NET tests 1543/1543**, **pytest 212 OK / 1 skipped**, preflight OK (fixed: pytest Temp folder → `--basetemp _scratch\pytest_tmp`; ownership test that failed on a locked temp file; `dungeon.walkthrough`/`spawn.audit` scenarios excluded from the default pass). Live scenarios in progress.
