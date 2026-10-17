# PIN Patch Notes — October 8 to October 17, 2026

## Story Campaign (Accord)
- The full Accord story campaign is now **playable from start to finish**: 815, 867, 866, 869, 817, 495, 743, 1025, 751, 837, 810, 850, 868, 747, 742, 497, 861, 506, 862, 491, 863, 502, 1010, 507, 536 and 1045.
- Missions 836 (Taken) and 838 (Consequence) are playable end to end.
- Instance content whose original scripts were never published has been rebuilt (enemy waves, timed steps, the zone's real boss on the final objective).
- Story NPCs (Ratchet, Crank, Cato, Harrelson, Prince, Finch, LeRoy, Bruce, Oilspill, Dunai, Rasheed, Cortese, Song…) are placed in their outposts: walk up to them to progress.
- Dialogue steps whose NPC has no known location now advance on their own instead of blocking the mission.

## Story Instances
- Story instances without a matchmaking queue are now reachable: a **10-second transport** takes you into the instance when the mission asks you to enter it.
- After a disconnect in the middle of an instance mission, you are sent back into the instance.
- You are never pulled into an instance while you still need to reach the required level.
- Missions with two entry steps (Catch of the Day, 1010) no longer get stuck after entering.
- Open-world waypoints no longer skip the "Enter Instance" step.
- Instance victories only count for the correct boss and objective; generic deaths no longer complete dungeon steps.
- Mission checkpoints are kept correctly before, during and after instances, including after a reconnect or a server restart.

## New Player Experience (Copacabana)
- Missions 469, 470, 471, 472, 473, 474, 475, 508, 633, 636, 849 and 851 are fully playable.
- Shutter doors now open **exactly like the original game**: opening animation, short movement lock, then you are moved through the door.
- Glider pads now launch you like the original game, with the glider HUD.
- Thumper defence objectives now spawn waves on site, scaled to the player's level.
- Strifebringer explosives, door controls and the Executioner fight work.
- The dropship of 851 takes you back to Copacabana; 849 grants the Cobra XLR LGV.
- One player action now advances a mission by at most one step (no more terminals completing five steps at once).
- Repeated SIN uplink interactions no longer skip the garage tutorial (425).
- Jumpjets no longer complete "reach the waypoint" steps.

## Garage, Gear & Store
- Repairing gear, locking in perks, salvaging, augmenting weapons, slotting modules and buying a battleframe now complete the matching tutorial objectives.
- The Red Bean Store reports when it is opened and now sells the **Cherub Glider Pad**.
- Equipment objectives require a real equipment change; simply opening the inventory no longer counts.

## Combat & Abilities
- Summoning abilities (Hisser Guardians, Brontodon Herd, Hyena Pack, King Skiver, Melding Acolyte, Melding Wyrm…) now spawn their adds.
- Fixed the camera staying locked after the Dreadnaught **Charge** ability.
- Hidden server-side status effects are no longer sent to the client.
- Fire, abilities and reload validated with physical keyboard/mouse input.

## World & Zones
- Fixed being sent back to New Eden when arriving in Sertão from an instance.
- Fixed a multi-zone bug where a character lost its state when travelling 448 → 1030 → 448.
- Fixed a server physics crash under heavy load.
- Missing or broken collision chunks are now retried instead of failing permanently.

## Squads
- Squad roster now shows the correct level, battleframe, gender and elite rank of each member.

## Elite Levels
- Elite level cards load correctly (no more "Found 0 uint data entries" error).
- Rerolling elite level cards now works.

## Stability & Testing
- Validated with 6 clients across 3 zones, a 60-minute endurance run and simulated network lag (~95 ms, 1% packet loss).
- Automated test suite grew to **1542 tests**, all passing.

## Release & Security
- Migrated the whole server to **.NET 10**.
- Strict public mode: account claiming disabled, admin restricted, test tooling disabled in release packages.
- Signed write requests can only be used once.
- Dependency security updates (Caching.Memory, SQLitePCLRaw).
- Configurable public ports, portable start scripts.
- Legal pages, account erasure and data retention added.
