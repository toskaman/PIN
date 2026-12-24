# Technical TODO and Technical Debt Register

This register lists the gaps found during the full audit of the Firefall server (PIN/RIN).

## 1. Priority P0 (blockers and foundations)
- [x] **Automated tests**: `PIN.Tests` test project created with unit, protocol, persistence and Aptitude coverage (45 tests, 100% passing).
- [x] **Unified persistence**:
  - [x] Replace the hardcoded list with dynamic, thread-safe persistence (`CharactersRepository.cs`).
  - [x] Implement real character creation and deletion in `CharactersController.CreateCharacter`.
  - [x] Persistent inventory and currencies (`GetBag`, `GetGearItems`, `UpdateCurrencies`, `AddBagItem`, `UpdateGear`).
  - [x] Provide a SQL provider (SQLite / PostgreSQL) with a complete schema (`Database/schema/webapi_schema.sql`, seed data and scripts).
  - [x] Save the real position, experience, health and play time on disconnect (`SaveCharacterSession`, gRPC `SaveGameSessionData`, REST API).

## 2. Priority P1 (core gameplay and parity)
- [x] **AI engine (`AIEngine.cs`)**:
  - [x] Integrate the 4 Hz AI engine with orders, ballistic aiming and pack separation.
  - [x] Integrate the arachnid-specific behaviours (`AIEngine.Aranha.cs`).
  - [x] NPC admin commands (`pacify`, `npcfx`, `hive`).
  - [x] NavMesh waypoint graph and A* pathfinding (`NavNode`, `NavMeshService`, `PatrolPathOrder`, `FollowPathOrder`).
  - [x] Combat tactics per Chosen archetype (`AIEngine.Chosen.cs`: sniper tactical retreat, suppression, juggernaut charge).
- [x] **Aptitude and abilities**:
  - [x] Implement the essential commands (`InflictDamageCommand`, `InflictCooldownCommand`, `BombardmentCommand`, `DeployableUpgradeCommand`, `ApplyClientStatusEffectCommand`, `RemoveClientStatusEffectCommand`).
  - [x] Implement faction-hostility targeting (`TargetHostilesCommand`, `TargetFriendliesCommand`, `TargetByHostilityCommand` with a hostility resolver, exclusion modes and CompareFromInitiator).
  - [x] Implement the TinyObject life cycle and targeting commands (`TinyObjectCreateCommand`, `TinyObjectDestroyCommand`, `TinyObjectUpdateCommand`, `TargetTinyObjectCommand`, `TargetMyTinyObjectsCommand`, support in `TargetByObjectTypeCommand`, tracking in `CharacterEntity.OwnedTinyObjects` and clean-up in `EntityManager.Remove`).
  - [x] Implement the cooldown commands (`InflictCooldownCommand`, `ResetCooldownsCommand`, `ReduceCooldownsCommand`, manipulating the ability cooldown properties in `Character_CombatView`).
  - [x] Implement deployable upgrade, vehicle passenger and squad targeting commands (`DeployableUpgradeCommand`, `TargetOwnedDeployablesCommand`, `TargetPassengersCommand`, `TargetSquadmatesCommand`, `RequireSquadLeaderCommand`).
  - [x] Implement the ability activation and duration commands (`ActivationDurationCommand`, `TimedActivationCommand`, `BattleFrameDurationCommand`, `ShootingDurationCommand`, `ForcedMovementDurationCommand`).
  - [x] Clean up the CS0618 obsolescence warnings on `ICommand.OnApply` and `ICommand.OnRemove` (0 warnings across all 25 projects).
- [x] **Inventory and equipment**:
  - [x] Replace the hardcoded JSON string of `BagInventorySettings` with dynamic serialisation of the real items.
  - [x] Loadout changes and weapon/module equipment.
- [x] **Combat and damage simulation**:
  - [x] Full player death and respawn cycle, with return to the outpost.
  - [x] Complete the TODOs in `CombatSim.cs` (target vulnerability check, faction hostility check, SDB armour mitigation).
- [x] **Dynamic zone transitions and streaming**: border trigger detection (`ZoneBorderTransition`), automatic routing in `MovementRelay`, anti ping-pong (5 s debounce cooldown) and the GM command `zone` (`ZoneServerCommand`).
- [x] **Vehicles and multi-passenger sync**: passenger sync in `MovementRelay.VehicleMovementInput`, collision damage `ReceiveCollisionDamage`, shield/health absorption in `DamageSystem.cs`, and emergency ejection of occupants (`EjectAllOccupants`).
- [x] **Calldowns and deployables**: consumable deduction from the inventory, owner faction inheritance, two-way ownership registration (`OwnedDeployables`), cascading clean-up on disconnect, deployable destruction and damage rules, and automatic consumption of single-use deployables (glider pads, beacons, shields in `DeployableCalldownCommand`, `EntityManager`, `EndInteractionCommand`, `CombatSim`).

## 3. Priority P2 (advanced gameplay)
- [x] **Encounters and thumpers**:
  - [x] Progressive assault waves around thumpers and hive eruption sites (`HiveIndex.cs`).
  - [x] Ore extraction rewards when drilling completes, shown with `DisplayRewards`.
- [x] **Missions and quests**:
  - [x] Implement `MissionAndMarkerController.cs` (`RequestAllAchievements` with 250-item chunking, `RequestAchievementStatus`, `TryResumeTutorialChain`).
  - [x] Load the SDB `clientmissions` tables (`Mission`, `MissionChain`, `MissionChains`, `GoldenPath`, `MissionObjective`) in `StaticDBLoader` and `SDBInterface`.
  - [x] Personal/encounter marker sync (`CharacterEntity`) with proper slot recycling and view notification.
  - [x] Dynamic in-game objective progress (`SendMissionObjectiveUpdated`, `SendMissionStatusChanged`, `SendMissionsAvailable`).
- [x] **Loot**:
  - [x] `LootObjectView` objects generated when monsters die.
  - [x] `CollectLoot` command handled, items moved into the player's bag.
  - [x] Recursive sub-table rolling, Crystite fallback, aptitude `SpawnLootCommand`/`AddLootTableCommand`.

## 4. Priority P3 (social and economy)
- [x] **Market, store and workbenches**:
  - [x] Implement the `WebHost.Market` endpoints (SDB search, order books per token, sell listings, buy orders, cancellation) and the crafting endpoints in `WebHost.InGameApi` / `WebHost.ClientApi` (workbenches, certificates, recipe preview, start crafting, claim).
  - [x] Implement the Red Beans store catalogue in `WebHost.Store` (`StoreController`, `StoreProduct`, `GET /products.json` with at least 5 featured items to prevent client UI crashes).
- [x] **Armies and social**:
  - [x] Full persistence of army members, applications and invitations (`IArmyRepository`, `ArmyRepository`, `WebHost.ClientApi.ArmiesController`).
  - [x] Friends lists and online presence (`FriendService`, `FriendsListRequest`, `UpdateFriendStatus`, `FriendsListChanged`).
  - [x] Targeted chat channel routing (/whisper, /army, /officer, /squad) and HTTP relay (`ChatRelayService` in `WebHost.Chat`).

## 5. Priority P4 (resilience and optimisation)
- [x] **Network fuzzing and protocol resilience**: check that truncated packets, corrupted resends or split packets with duplicate keys on the 4 channels cause neither unhandled exceptions nor crashes (`PacketFuzzingAndRobustnessTests`, `Channel.cs`, `NetworkClient.cs`, `MatrixServer.cs`).
- [x] **Idle connection clean-up**: network timeout detection (60 s) and automatic release of entities and `_clientMap` entries through `PlayerDisconnected`.
- [x] **Concurrent load benchmarks and EventBus concurrency**: thread-safe event bus (`EventBus.cs`) with lock-free draining, parallel simulation of 50 players and concurrent transition of 30 players (`ConcurrentLoadAndStressTests.cs`).
- [x] **Profiling and contention reduction**: event queue blocking removed and null-safe physics engine use in the movement relay.
